using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Trellis2.Parameters;

namespace Trellis2
{
    /// <summary>
    /// Turns a <see cref="ParameterSet"/> into the node graph the backend executes.
    /// One generation feeds several LOD branches. The backend caches unchanged nodes, so changing only the LOD table
    /// does not run the neural network again.
    /// </summary>
    public static class WorkflowBuilder
    {
        // Template nodes that exist once per LOD.
        private static readonly string[] LodNodes = { "186", "238", "196", "147", "224", "233", "210", "260", "900" };
        private const string DenseMesh = "241", RawMesh = "92";

        public static JsonObject LoadTemplate()
        {
            using var s = typeof(WorkflowBuilder).Assembly.GetManifestResourceStream("workflow.json")!;
            using var r = new StreamReader(s);
            return JsonNode.Parse(r.ReadToEnd())!.AsObject();
        }

        /// <param name="p">All settings.</param>
        /// <param name="image">Uploaded image name.</param>
        /// <param name="mask">Uploaded mask name (white = object); only for own mask or SAM.</param>
        /// <param name="outputPrefix">Unique per run, so output files never collide.</param>
        public static JsonObject Build(ParameterSet p, string image, string? mask, string outputPrefix)
        {
            if (p.Lods.Count == 0) throw new TrellisException("Die LOD-Tabelle ist leer. Lege mindestens eine Stufe an.");
            var g = LoadTemplate();
            ApplyBindings(g, p);
            ApplySeeds(g, p);
            ApplyMask(g, p, image, mask);
            ApplyResolution(g, p);
            for (int i = 0; i < p.Lods.Count; i++) AddLod(g, p, p.Lods[i], i, outputPrefix);
            foreach (var id in LodNodes) g.Remove(id);
            return g;
        }

        /// <summary>Only cuts out the object and returns the picture the network will see.</summary>
        public static JsonObject BuildCutoutPreview(ParameterSet p, string image, string? mask)
        {
            var g = LoadTemplate();
            ApplyBindings(g, p);
            ApplyMask(g, p, image, mask);
            var keep = new HashSet<string> { "122", "192", "193", "312", "mask_file", "mask_invert" };
            foreach (var id in g.Select(kv => kv.Key).Where(k => !keep.Contains(k)).ToList()) g.Remove(id);
            g["preview"] = Node("PreviewImage", ("images", Link("312", 0)));
            return g;
        }

        public static string StageOf(string node)
        {
            if (node.StartsWith("lod") || node == DenseMesh || node == "202") return Stages.Lod;
            switch (node)
            {
                case "40": case "117": case "199": case "125": case "108": case "87": case "3": case "119": return Stages.Structure;
                case "279": case "126": case "91": case "18": case "94": case "23": case "92": return Stages.Shape;
                case "98": case "12": case "93": case "118": return Stages.Texture;
                default: return Stages.Prepare;
            }
        }

        private static void ApplyBindings(JsonObject g, ParameterSet p)
        {
            // Mode-dependent inputs belong to one mode only; the backend rejects or ignores the others.
            foreach (var id in new[] { "241", "186" })
                foreach (var name in Inputs(g, id).Select(kv => kv.Key).Where(k => k.StartsWith("sign_mode.") || k.StartsWith("placement_mode.")).ToList())
                    Inputs(g, id).Remove(name);

            foreach (var def in ParameterCatalog.All)
            {
                if (def.Key == "bake.reference" || (def.Key != "uv.resolution" && !def.Key.StartsWith("seed.") && !p.IsVisible(def))) continue;
                foreach (var b in def.Bindings)
                {
                    int dot = b.IndexOf('.');
                    Inputs(g, b.Substring(0, dot))[b.Substring(dot + 1)] = ParameterSet.ToNode(p[def.Key]);
                }
            }
        }

        private static void ApplySeeds(JsonObject g, ParameterSet p)
        {
            if (p.Flag("seed.separate")) return;
            foreach (var id in new[] { "3", "18", "23", "12" }) Inputs(g, id)["seed"] = p.Long("seed.main");
        }

        private static void ApplyMask(JsonObject g, ParameterSet p, string image, string? mask)
        {
            Inputs(g, "122")["image"] = image;
            string method = p.Text("seg.method");
            if (method == ParameterCatalog.SegBiRefNet) return;
            g.Remove("192");
            g.Remove("193");
            if (method == ParameterCatalog.SegAlpha)
            {
                // LoadImage returns 1 - alpha, so the object would be the masked-out part without this inversion.
                g["mask_invert"] = Node("InvertMask", ("mask", Link("122", 1)));
                Inputs(g, "312")["masks"] = Link("mask_invert", 0);
            }
            else
            {
                if (mask == null) throw new TrellisException("Für diesen Freisteller fehlt die Maske.");
                g["mask_file"] = Node("LoadImageMask", ("image", mask), ("channel", "red"));
                Inputs(g, "312")["masks"] = Link("mask_file", 0);
            }
        }

        private static void ApplyResolution(JsonObject g, ParameterSet p)
        {
            int res = int.Parse(p.Text("shape.resolution"));
            if (res > 512) { Inputs(g, "94")["target_resolution"] = res; return; }
            // 512: no upsampling, decoder and texture use the first shape result directly.
            Inputs(g, "98")["positive"] = Link("91", 0);
            Inputs(g, "98")["negative"] = Link("91", 1);
            Inputs(g, "98")["shape_latent"] = Link("18", 0);
            Inputs(g, "92")["samples"] = Link("18", 0);
            g.Remove("94");
            g.Remove("23");
        }

        public static string SaveNodeId(int lod) => $"lod{lod}_900";

        private static void AddLod(JsonObject g, ParameterSet p, LodSpec lod, int index, string prefix)
        {
            string Id(string n) => $"lod{index}_{n}";
            foreach (var n in LodNodes)
            {
                var copy = JsonNode.Parse(g[n]!.ToJsonString())!.AsObject();
                foreach (var kv in copy["inputs"]!.AsObject().ToList())
                    if (kv.Value is JsonArray a && LodNodes.Contains(a[0]!.GetValue<string>()))
                        a[0] = Id(a[0]!.GetValue<string>());
                g[Id(n)] = copy;
            }
            Inputs(g, Id("186"))["target_face_count"] = lod.Triangles;
            if (p.Flag("uv.matchTexture")) Inputs(g, Id("196"))["resolution"] = Math.Min(8192, (lod.TextureSize + 255) / 256 * 256);
            Inputs(g, Id("147"))["texture_size"] = lod.TextureSize;
            if (!p.Flag("bake.reference")) Inputs(g, Id("147")).Remove("reference_mesh");
            Inputs(g, Id("224"))["resolution"] = lod.NormalMapSize;
            Inputs(g, Id("233"))["resolution"] = lod.AmbientOcclusionSize;
            if (!lod.NormalMap) { g.Remove(Id("224")); Inputs(g, Id("210")).Remove("normal_map"); }
            if (!lod.AmbientOcclusion) { g.Remove(Id("233")); Inputs(g, Id("210")).Remove("occlusion"); }
            Inputs(g, Id("900"))["filename_prefix"] = $"{prefix}/lod{index}";
        }

        private static JsonObject Inputs(JsonObject g, string id) => g[id]!["inputs"]!.AsObject();
        private static JsonArray Link(string node, int output) => new JsonArray(node, output);
        private static JsonObject Node(string cls, params (string, JsonNode)[] inputs)
        {
            var o = new JsonObject();
            foreach (var (k, v) in inputs) o[k] = v;
            return new JsonObject { ["class_type"] = cls, ["inputs"] = o };
        }
    }

    public static class Stages
    {
        public const string Prepare = "Bild vorbereiten", Structure = "Grundform", Shape = "Form", Texture = "Material", Lod = "LOD-Stufen";
        public static readonly string[] All = { Prepare, Structure, Shape, Texture, Lod };
    }

    /// <summary>An error whose message is written for the person in front of the UI.</summary>
    public class TrellisException : Exception
    {
        public TrellisException(string message, Exception? inner = null) : base(message, inner) { }
    }
}
