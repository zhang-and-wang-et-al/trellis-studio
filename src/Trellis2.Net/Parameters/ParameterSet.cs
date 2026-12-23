using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Trellis2.Parameters
{
    /// <summary>The values of all parameters plus the LOD table. Saved as readable JSON (preset or run record).</summary>
    public sealed class ParameterSet
    {
        internal static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private readonly Dictionary<string, object> _values = new Dictionary<string, object>();
        public List<LodSpec> Lods { get; set; } = LodSpec.Defaults();

        public object this[string key]
        {
            get => _values.TryGetValue(key, out var v) ? v : ParameterCatalog.Get(key).Default;
            set => _values[key] = Coerce(ParameterCatalog.Get(key), value);
        }

        public int Int(string key) => (int)Convert.ToInt64(this[key], CultureInfo.InvariantCulture);
        public long Long(string key) => Convert.ToInt64(this[key], CultureInfo.InvariantCulture);
        public double Number(string key) => Convert.ToDouble(this[key], CultureInfo.InvariantCulture);
        public bool Flag(string key) => (bool)this[key];
        public string Text(string key) => (string)this[key];

        public bool IsVisible(ParameterDefinition p) =>
            p.VisibleWhenKey == null ||
            p.VisibleWhenValues.Contains(Convert.ToString(this[p.VisibleWhenKey], CultureInfo.InvariantCulture));

        /// <summary>Converts to the parameter's type and keeps numbers inside the allowed range.</summary>
        public static object Coerce(ParameterDefinition p, object value)
        {
            var inv = CultureInfo.InvariantCulture;
            switch (p.Kind)
            {
                case ParameterKind.Integer:
                    return Convert.ToInt64(Math.Clamp(Math.Round(Convert.ToDouble(value, inv)), p.Min, p.Max));
                case ParameterKind.Number:
                    return Math.Clamp(Convert.ToDouble(value, inv), p.Min, p.Max);
                case ParameterKind.Switch:
                    return Convert.ToBoolean(value, inv);
                default:
                    return Convert.ToString(value, inv) ?? "";
            }
        }

        public ParameterSet Clone() => FromJson(ToJson());

        public JsonObject ToJson()
        {
            var values = new JsonObject();
            foreach (var p in ParameterCatalog.All)
                values[p.Key] = ToNode(this[p.Key]);
            return new JsonObject
            {
                ["parameter"] = values,
                ["lods"] = JsonSerializer.SerializeToNode(Lods)
            };
        }

        /// <summary>Unknown keys are ignored and missing ones keep their default, so old presets stay loadable.</summary>
        public static ParameterSet FromJson(JsonNode node)
        {
            var set = new ParameterSet();
            if (node["parameter"] is JsonObject values)
                foreach (var kv in values)
                {
                    var p = ParameterCatalog.Find(kv.Key);
                    if (p == null || kv.Value == null) continue;
                    var e = kv.Value.Deserialize<JsonElement>();
                    object raw = e.ValueKind switch
                    {
                        JsonValueKind.Number => e.GetDouble(),
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => e.ToString()
                    };
                    set[kv.Key] = raw;
                }
            if (node["lods"] is JsonArray lods)
                set.Lods = lods.Deserialize<List<LodSpec>>() ?? LodSpec.Defaults();
            return set;
        }

        public void Save(string path) => File.WriteAllText(path, ToJson().ToJsonString(Json));
        public static ParameterSet Load(string path) => FromJson(JsonNode.Parse(File.ReadAllText(path))!);

        internal static JsonNode ToNode(object v) => v switch
        {
            long l => JsonValue.Create(l)!,
            int i => JsonValue.Create(i)!,
            double d => JsonValue.Create(d)!,
            bool b => JsonValue.Create(b)!,
            _ => JsonValue.Create(v.ToString())!
        };
    }

    /// <summary>One level of detail: how many triangles and which textures it gets.</summary>
    public sealed class LodSpec
    {
        public string Name { get; set; } = "LOD0";
        public int Triangles { get; set; } = 20000;
        public int TextureSize { get; set; } = 2048;
        public bool NormalMap { get; set; } = true;
        public int NormalMapSize { get; set; } = 2048;
        public bool AmbientOcclusion { get; set; } = true;
        public int AmbientOcclusionSize { get; set; } = 1024;
        /// <summary>Metres from which this level is shown in the simulation (LOD0 = 0).</summary>
        public double SwitchDistance { get; set; }

        public LodSpec Clone() => (LodSpec)MemberwiseClone();

        /// <summary>Starting values only.</summary>
        public static List<LodSpec> Defaults() => new List<LodSpec>
        {
            new LodSpec { Name = "LOD0", Triangles = 20000, TextureSize = 2048, NormalMapSize = 2048, SwitchDistance = 0 },
            new LodSpec { Name = "LOD1", Triangles = 5000, TextureSize = 1024, NormalMapSize = 1024, SwitchDistance = 50 },
            new LodSpec { Name = "LOD2", Triangles = 1000, TextureSize = 512, NormalMapSize = 512, AmbientOcclusionSize = 512, SwitchDistance = 200 },
            new LodSpec { Name = "LOD3", Triangles = 200, TextureSize = 256, NormalMap = false, NormalMapSize = 256, AmbientOcclusion = false, AmbientOcclusionSize = 256, SwitchDistance = 600 },
        };
    }
}
