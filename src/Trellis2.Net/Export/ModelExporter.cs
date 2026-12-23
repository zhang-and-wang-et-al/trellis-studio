using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using StbImageSharp;
using StbImageWriteSharp;
using Trellis2.Backend;
using Trellis2.Geometry;

namespace Trellis2.Export
{
    public sealed class ExportSettings
    {
        /// <summary>obj, fbx (one file per LOD), fbx-unity (one file with all LODs) or glb.</summary>
        public string Format { get; set; } = "obj";
        /// <summary>hoehe, laenge (longer horizontal side) or keine.</summary>
        public string SizeMeans { get; set; } = "hoehe";
        public double SizeMeters { get; set; } = 1;
        public bool ZUp { get; set; } = true;
        /// <summary>Origin at the bottom centre, so the object stands on the terrain.</summary>
        public bool PivotAtGround { get; set; } = true;
        public double RotateDegrees { get; set; }
    }

    /// <summary>Writes the LODs in formats that Trian3DBuilder (obj, fbx) and Unity (fbx, glb) read.</summary>
    public static class ModelExporter
    {
        public static async Task<List<string>> ExportAsync(IReadOnlyList<(string Lod, string GlbFile)> lods, string objectName, string folder, ExportSettings s, TrellisOptions o)
        {
            if (lods.Count == 0) throw new TrellisException("Es ist keine LOD-Stufe zum Exportieren ausgewählt.");
            Directory.CreateDirectory(folder);
            var written = new List<string>();
            var transform = ComputeTransform(MeshData.Load(lods[0].GlbFile), s);
            if (s.Format == "obj")
                foreach (var (lod, file) in lods) written.Add(await Task.Run(() => WriteObj(MeshData.Load(file), transform, s.ZUp, Path.Combine(folder, $"{objectName}_{lod}"))).ConfigureAwait(false));
            else
                written.AddRange(await RunBlenderAsync(lods, objectName, folder, s, transform, o).ConfigureAwait(false));
            return written;
        }

        /// <summary>All LODs share the transform of the first one. Otherwise the object would jump when switching.</summary>
        internal static Matrix4x4 ComputeTransform(MeshData first, ExportSettings s)
        {
            var rot = Matrix4x4.CreateRotationY((float)(s.RotateDegrees * Math.PI / 180));
            var (lo, hi) = MeshDistance.Transformed(first, rot).Bounds();
            var size = hi - lo;
            float measured = s.SizeMeans == "laenge" ? Math.Max(size.X, size.Z) : size.Y;
            float scale = s.SizeMeans == "keine" || measured <= 0 ? 1 : (float)s.SizeMeters / measured;
            var origin = s.PivotAtGround ? new Vector3((lo.X + hi.X) / 2, lo.Y, (lo.Z + hi.Z) / 2) : Vector3.Zero;
            return rot * Matrix4x4.CreateTranslation(-origin) * Matrix4x4.CreateScale(scale);
        }

        private static string WriteObj(MeshData m, Matrix4x4 t, bool zUp, string basePath)
        {
            string name = Path.GetFileName(basePath), dir = Path.GetDirectoryName(basePath)!;
            var inv = CultureInfo.InvariantCulture;
            Vector3 Up(Vector3 v) => zUp ? new Vector3(v.X, -v.Z, v.Y) : v;
            using (var w = new StreamWriter(basePath + ".obj", false, new UTF8Encoding(false)))
            {
                w.WriteLine($"# Trellis Studio, Einheit Meter, {(zUp ? "Z" : "Y")} oben\nmtllib {name}.mtl\no {name}");
                foreach (var p in m.Positions) { var v = Up(Vector3.Transform(p, t)); w.WriteLine(string.Format(inv, "v {0:0.######} {1:0.######} {2:0.######}", v.X, v.Y, v.Z)); }
                if (m.Uvs != null) foreach (var u in m.Uvs) w.WriteLine(string.Format(inv, "vt {0:0.######} {1:0.######}", u.X, 1 - u.Y));
                if (m.Normals != null) foreach (var n in m.Normals) { var v = Up(Vector3.Normalize(Vector3.TransformNormal(n, t))); w.WriteLine(string.Format(inv, "vn {0:0.####} {1:0.####} {2:0.####}", v.X, v.Y, v.Z)); }
                w.WriteLine($"usemtl {name}");
                string C(int i) => m.Uvs != null ? (m.Normals != null ? $"{i}/{i}/{i}" : $"{i}/{i}") : (m.Normals != null ? $"{i}//{i}" : $"{i}");
                for (int i = 0; i < m.Indices.Length; i += 3) w.WriteLine($"f {C(m.Indices[i] + 1)} {C(m.Indices[i + 1] + 1)} {C(m.Indices[i + 2] + 1)}");
            }
            var maps = WriteTextures(m, basePath);
            var mtl = new StringBuilder($"newmtl {name}\nKa 1 1 1\nKd 1 1 1\nKs 0 0 0\nd 1\nillum 1\n");
            foreach (var (key, statement) in new[] { ("farbe", "map_Kd"), ("normal", "map_Bump"), ("rauheit", "map_Pr"), ("metall", "map_Pm") })
                if (maps.TryGetValue(key, out var f)) mtl.Append($"{statement} {f}\n");
            File.WriteAllText(Path.Combine(dir, name + ".mtl"), mtl.ToString());
            return basePath + ".obj";
        }

        /// <summary>Writes separate PNG maps. glTF packs roughness in green and metallic in blue.</summary>
        internal static Dictionary<string, string> WriteTextures(MeshData m, string basePath)
        {
            var result = new Dictionary<string, string>();
            string Save(string suffix, ImageResult img, int channel)
            {
                string file = $"{basePath}_{suffix}.png";
                using var f = File.Create(file);
                if (channel < 0) new ImageWriter().WritePng(img.Data, img.Width, img.Height, StbImageWriteSharp.ColorComponents.RedGreenBlue, f);
                else
                {
                    var g = new byte[img.Width * img.Height];
                    for (int i = 0; i < g.Length; i++) g[i] = img.Data[3 * i + channel];
                    new ImageWriter().WritePng(g, img.Width, img.Height, StbImageWriteSharp.ColorComponents.Grey, f);
                }
                return Path.GetFileName(file);
            }
            ImageResult? Read(string key) => m.Textures.TryGetValue(key, out var b) ? ImageResult.FromMemory(b, StbImageSharp.ColorComponents.RedGreenBlue) : null;
            if (Read("BaseColor") is { } color) result["farbe"] = Save("farbe", color, -1);
            if (Read("Normal") is { } normal) result["normal"] = Save("normal", normal, -1);
            if (Read("MetallicRoughness") is { } mr) { result["rauheit"] = Save("rauheit", mr, 1); result["metall"] = Save("metall", mr, 2); }
            if (Read("Occlusion") is { } ao) result["ao"] = Save("ao", ao, 0);
            return result;
        }

        /// <summary>Turns a hand-made model of any format Blender reads into GLB, so it can be shown and measured.</summary>
        public static async Task<string> ConvertToGlbAsync(string file, string targetGlb, TrellisOptions o)
        {
            await BlenderAsync(o, new { mode = "convert", input = file, output = targetGlb }).ConfigureAwait(false);
            if (!File.Exists(targetGlb)) throw new TrellisException($"{Path.GetFileName(file)} konnte nicht umgewandelt werden.");
            return targetGlb;
        }

        private static async Task<List<string>> RunBlenderAsync(IReadOnlyList<(string Lod, string GlbFile)> lods, string name, string folder, ExportSettings s, Matrix4x4 t, TrellisOptions o)
        {
            var items = new List<object>(); var files = new List<string>();
            string ext = s.Format == "glb" ? "glb" : "fbx";
            foreach (var (lod, file) in lods)
            {
                items.Add(new { lod, file });
                if (s.Format != "fbx-unity") files.Add(Path.Combine(folder, $"{name}_{lod}.{ext}"));
            }
            if (s.Format == "fbx-unity") files.Add(Path.Combine(folder, $"{name}.fbx"));
            foreach (var f in files) File.Delete(f); // a stale file must not look like a success
            // System.Numerics uses row vectors, Blender column vectors: the script transposes.
            var matrix = new[] { t.M11, t.M12, t.M13, t.M14, t.M21, t.M22, t.M23, t.M24, t.M31, t.M32, t.M33, t.M34, t.M41, t.M42, t.M43, t.M44 };
            await BlenderAsync(o, new { mode = "export", format = s.Format, name, folder, zUp = s.ZUp, matrix, lods = items }).ConfigureAwait(false);
            foreach (var f in files) if (!File.Exists(f)) throw new TrellisException($"Blender hat {Path.GetFileName(f)} nicht geschrieben.");
            if (ext == "fbx")
                foreach (var (lod, file) in lods) WriteTextures(MeshData.Load(file), Path.Combine(folder, $"{name}_{lod}"));
            return files;
        }

        private static async Task BlenderAsync(TrellisOptions o, object job)
        {
            if (!File.Exists(o.Blender)) throw new TrellisException("Dafür wird Blender gebraucht (kostenlos, blender.org). Installiere es oder trage den Pfad in den Einstellungen ein. OBJ funktioniert auch ohne Blender.");
            string script = Path.Combine(TrellisOptions.RepoRoot, "tools", "blender_bridge.py"), jobFile = Path.GetTempFileName();
            try
            {
                File.WriteAllText(jobFile, JsonSerializer.Serialize(job));
                using var p = Process.Start(new ProcessStartInfo(o.Blender, $"-b --factory-startup --python-exit-code 3 -P \"{script}\" -- \"{jobFile}\"")
                    { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })!;
                var err = p.StandardError.ReadToEndAsync(); var std = p.StandardOutput.ReadToEndAsync();
                await Task.WhenAll(err, std).ConfigureAwait(false);
                p.WaitForExit();
                if (p.ExitCode != 0) throw new TrellisException("Blender meldet einen Fehler:\n" + err.Result.Trim());
            }
            finally { File.Delete(jobFile); }
        }
    }
}
