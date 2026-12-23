using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using SharpGLTF.Schema2;
using SharpGLTF.Validation;

namespace Trellis2.Geometry
{
    /// <summary>A triangle mesh with its textures. glTF convention: Y up.</summary>
    public sealed class MeshData
    {
        public Vector3[] Positions = Array.Empty<Vector3>();
        public Vector3[]? Normals;
        public Vector2[]? Uvs;
        public int[] Indices = Array.Empty<int>();
        /// <summary>Texture files as stored in the GLB: BaseColor, MetallicRoughness, Normal, Occlusion.</summary>
        public Dictionary<string, byte[]> Textures = new Dictionary<string, byte[]>();
        public int TriangleCount => Indices.Length / 3;

        public (Vector3 Min, Vector3 Max) Bounds()
        {
            if (Positions.Length == 0) return (Vector3.Zero, Vector3.Zero);
            var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
            foreach (var p in Positions) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            return (lo, hi);
        }

        public static MeshData Load(string file)
        {
            MeshData m = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".glb" or ".gltf" => LoadGltf(file),
                ".obj" => LoadObj(file),
                var e => throw new TrellisException($"Das Format {e} kann nicht direkt gelesen werden.")
            };
            if (m.TriangleCount == 0) throw new TrellisException($"In {Path.GetFileName(file)} sind keine Dreiecke enthalten.");
            return m;
        }

        private static MeshData LoadGltf(string file)
        {
            var model = ModelRoot.Load(file, new ReadSettings { Validation = ValidationMode.Skip });
            var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var idx = new List<int>();
            bool allNormals = true, allUvs = true;
            var m = new MeshData();
            foreach (var node in SharpGLTF.Schema2.Node.Flatten(model.DefaultScene).Where(n => n.Mesh != null))
                foreach (var prim in node.Mesh.Primitives)
                {
                    var p = prim.GetVertexAccessor("POSITION")?.AsVector3Array();
                    if (p == null) continue;
                    int start = pos.Count;
                    var world = node.WorldMatrix;
                    Matrix4x4.Invert(world, out var inverse);
                    var normalMatrix = Matrix4x4.Transpose(inverse);
                    pos.AddRange(p.Select(v => Vector3.Transform(v, world)));
                    var n = prim.GetVertexAccessor("NORMAL")?.AsVector3Array();
                    if (n != null) nrm.AddRange(n.Select(v => Vector3.Normalize(Vector3.TransformNormal(v, normalMatrix)))); else allNormals = false;
                    var t = prim.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
                    if (t != null) uv.AddRange(t); else allUvs = false;
                    foreach (var (a, b, c) in prim.GetTriangleIndices()) { idx.Add(start + a); idx.Add(start + b); idx.Add(start + c); }
                    foreach (var ch in new[] { "BaseColor", "MetallicRoughness", "Normal", "Occlusion" })
                    {
                        var img = prim.Material?.FindChannel(ch)?.Texture?.PrimaryImage;
                        if (img != null && !m.Textures.ContainsKey(ch)) m.Textures[ch] = img.Content.Content.ToArray();
                    }
                }
            m.Positions = pos.ToArray(); m.Indices = idx.ToArray();
            m.Normals = allNormals ? nrm.ToArray() : null; m.Uvs = allUvs ? uv.ToArray() : null;
            return m;
        }

        private static MeshData LoadObj(string file)
        {
            var pos = new List<Vector3>(); var idx = new List<int>();
            var inv = CultureInfo.InvariantCulture;
            foreach (var line in File.ReadLines(file))
            {
                var t = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length < 4) continue;
                if (t[0] == "v") pos.Add(new Vector3(float.Parse(t[1], inv), float.Parse(t[2], inv), float.Parse(t[3], inv)));
                else if (t[0] == "f")
                {
                    int V(string s) { int i = int.Parse(s.Split('/')[0], inv); return i < 0 ? pos.Count + i : i - 1; }
                    for (int i = 2; i < t.Length - 1; i++) { idx.Add(V(t[1])); idx.Add(V(t[i])); idx.Add(V(t[i + 1])); }
                }
            }
            return new MeshData { Positions = pos.ToArray(), Indices = idx.ToArray() };
        }
    }

    /// <summary>Technical numbers of a mesh, measured on the surface (vertices split at UV seams are welded first).</summary>
    public sealed class MeshStats
    {
        public int Triangles { get; set; }
        public int VerticesStored { get; set; }
        public int VerticesWelded { get; set; }
        public int Components { get; set; }
        public int OpenEdges { get; set; }
        public int NonManifoldEdges { get; set; }
        public bool Watertight => OpenEdges == 0 && NonManifoldEdges == 0;
        public float SizeX { get; set; }
        public float SizeY { get; set; }
        public float SizeZ { get; set; }
        public double SurfaceArea { get; set; }
        public int TextureSize { get; set; }
        public string Maps { get; set; } = "";
        public long FileBytes { get; set; }

        public static MeshStats Measure(MeshData m, long fileBytes = 0)
        {
            var (lo, hi) = m.Bounds();
            float cell = Math.Max((hi - lo).Length() * 1e-5f, 1e-12f);
            var ids = new Dictionary<(long, long, long), int>(m.Positions.Length);
            var weld = new int[m.Positions.Length];
            for (int i = 0; i < weld.Length; i++)
            {
                var p = (m.Positions[i] - lo) / cell;
                var key = ((long)MathF.Round(p.X), (long)MathF.Round(p.Y), (long)MathF.Round(p.Z));
                if (!ids.TryGetValue(key, out int id)) ids[key] = id = ids.Count;
                weld[i] = id;
            }
            var parent = Enumerable.Range(0, ids.Count).ToArray();
            int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            var edges = new Dictionary<long, int>(m.Indices.Length);
            var used = new bool[ids.Count];
            double area = 0;
            for (int t = 0; t < m.Indices.Length; t += 3)
            {
                int a = weld[m.Indices[t]], b = weld[m.Indices[t + 1]], c = weld[m.Indices[t + 2]];
                area += Vector3.Cross(m.Positions[m.Indices[t + 1]] - m.Positions[m.Indices[t]], m.Positions[m.Indices[t + 2]] - m.Positions[m.Indices[t]]).Length() / 2;
                if (a == b || b == c || a == c) continue; // collapsed by welding
                used[a] = used[b] = used[c] = true;
                parent[Find(a)] = Find(b); parent[Find(b)] = Find(c);
                foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
                {
                    long k = u < v ? ((long)u << 32) | (uint)v : ((long)v << 32) | (uint)u;
                    edges.TryGetValue(k, out int n); edges[k] = n + 1;
                }
            }
            var size = hi - lo;
            int tex = 0;
            foreach (var img in m.Textures.Values)
            {
                using var s = new MemoryStream(img);
                var info = StbImageSharp.ImageInfo.FromStream(s);
                if (info.HasValue) tex = Math.Max(tex, info.Value.Width);
            }
            return new MeshStats
            {
                Triangles = m.TriangleCount, VerticesStored = m.Positions.Length, VerticesWelded = used.Count(u => u),
                Components = Enumerable.Range(0, parent.Length).Count(i => used[i] && Find(i) == i),
                OpenEdges = edges.Values.Count(n => n == 1), NonManifoldEdges = edges.Values.Count(n => n > 2),
                SizeX = size.X, SizeY = size.Y, SizeZ = size.Z, SurfaceArea = area,
                TextureSize = tex, Maps = string.Join(", ", m.Textures.Keys), FileBytes = fileBytes
            };
        }

        public static MeshStats Measure(string file) => Measure(MeshData.Load(file), new FileInfo(file).Length);
    }
}
