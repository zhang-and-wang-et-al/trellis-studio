using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Trellis2.Geometry;
using Trellis2.Parameters;

namespace Trellis2.Study
{
    public sealed class LodResult
    {
        public string Name { get; set; } = "";
        public string File { get; set; } = "";
        public int RequestedTriangles { get; set; }
        public double SwitchDistance { get; set; }
        public MeshStats Stats { get; set; } = new MeshStats();
        /// <summary>Distance to the first LOD of the same run (null for the first one itself).</summary>
        public DistanceResult? ToFirstLod { get; set; }
    }

    /// <summary>Everything about one generation. Saved as lauf.json next to the models.</summary>
    public sealed class RunRecord
    {
        public string Id { get; set; } = "";
        public string ObjectName { get; set; } = "";
        public DateTime Date { get; set; }
        public string InputImage { get; set; } = "";
        public long Seed { get; set; }
        public string Resolution { get; set; } = "";
        public string Weights { get; set; } = "";
        public bool ColdStart { get; set; }
        public double SecondsTotal { get; set; }
        public Dictionary<string, double> SecondsPerStage { get; set; } = new Dictionary<string, double>();
        public int VramStartMiB { get; set; }
        public int VramPeakMiB { get; set; }
        public List<LodResult> Lods { get; set; } = new List<LodResult>();
        public JsonNode? Settings { get; set; }

        [System.Text.Json.Serialization.JsonIgnore] public string Folder { get; set; } = "";
        [System.Text.Json.Serialization.JsonIgnore] public string LodSummary => string.Join(" / ", Lods.Select(l => l.Stats.Triangles.ToString("N0", CultureInfo.GetCultureInfo("de-DE"))));
        public string PathOf(LodResult l) => Path.Combine(Folder, l.File);
    }

    public static class RunStore
    {
        public static void Save(RunRecord r) => File.WriteAllText(Path.Combine(r.Folder, "lauf.json"), JsonSerializer.Serialize(r, ParameterSet.Json));

        public static RunRecord? Load(string folder)
        {
            string f = Path.Combine(folder, "lauf.json");
            if (!File.Exists(f)) return null;
            try
            {
                var r = JsonSerializer.Deserialize<RunRecord>(File.ReadAllText(f));
                if (r != null) r.Folder = folder;
                return r;
            }
            catch (JsonException) { return null; }
        }

        public static List<RunRecord> LoadAll(string runsFolder) =>
            Directory.Exists(runsFolder)
                ? Directory.GetDirectories(runsFolder).Select(Load).Where(r => r != null).Select(r => r!).OrderByDescending(r => r.Date).ToList()
                : new List<RunRecord>();

        /// <summary>One row per LOD. Semicolon and decimal comma, so a German Excel opens it directly.</summary>
        public static void ExportCsv(IEnumerable<RunRecord> runs, string file)
        {
            var header = new[] { "Lauf", "Objekt", "Datum", "Seed", "Detailstufe", "Gewichte", "Kaltstart", "Sekunden gesamt" }
                .Concat(Stages.All.Select(s => "s " + s)).Concat(new[] { "VRAM Start MiB", "VRAM Spitze MiB", "LOD", "Dreiecke Ziel", "Dreiecke", "Punkte gespeichert", "Punkte", "Teile", "offene Kanten",
                    "unsaubere Kanten", "wasserdicht", "Textur px", "Karten", "Datei MB", "Umschaltabstand m", "Abweichung Mittel %", "Abweichung P95 %", "Abweichung Max %", "F-Score 1 %" });
            var rows = new List<IEnumerable<object?>> { header };
            foreach (var r in runs)
                foreach (var l in r.Lods)
                    rows.Add(new object?[] { r.Id, r.ObjectName, r.Date.ToString("yyyy-MM-dd HH:mm:ss"), r.Seed, r.Resolution, r.Weights, r.ColdStart, r.SecondsTotal }
                        .Concat(Stages.All.Select(s => (object?)(r.SecondsPerStage.TryGetValue(s, out var v) ? v : 0)))
                        .Concat(new object?[] { r.VramStartMiB, r.VramPeakMiB, l.Name, l.RequestedTriangles, l.Stats.Triangles, l.Stats.VerticesStored, l.Stats.VerticesWelded, l.Stats.Components, l.Stats.OpenEdges,
                            l.Stats.NonManifoldEdges, l.Stats.Watertight, l.Stats.TextureSize, l.Stats.Maps, l.Stats.FileBytes / 1e6, l.SwitchDistance,
                            l.ToFirstLod?.MeanPercent, l.ToFirstLod?.P95Percent, l.ToFirstLod?.MaxPercent, l.ToFirstLod?.FScore1Percent }));
            Csv.Write(file, rows);
        }
    }

    public static class Csv
    {
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

        public static string Line(IEnumerable<object?> cells) => string.Join(";", cells.Select(c =>
        {
            string s = c switch { null => "", double d => d.ToString("0.####", De), bool b => b ? "ja" : "nein", IFormattable f => f.ToString(null, De), _ => c.ToString() ?? "" };
            return s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }));

        public static void Write(string file, IEnumerable<IEnumerable<object?>> rows) =>
            File.WriteAllLines(file, rows.Select(Line), new UTF8Encoding(true));

        /// <summary>Appends one row and writes the header first if the file is new.</summary>
        public static void Append(string file, string[] header, params object?[] cells)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (!File.Exists(file)) Write(file, new[] { header });
            File.AppendAllText(file, Line(cells) + Environment.NewLine, new UTF8Encoding(false));
        }
    }
}
