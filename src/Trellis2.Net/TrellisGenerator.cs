using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Trellis2.Backend;
using Trellis2.Geometry;
using Trellis2.Parameters;
using Trellis2.Segmentation;
using Trellis2.Study;

namespace Trellis2
{
    public sealed class GenerationRequest
    {
        public string ImageFile { get; set; } = "";
        /// <summary>Own mask (white = object), used by the "eigene Maske" cut-out.</summary>
        public string? MaskFile { get; set; }
        public IReadOnlyList<ClickPoint> Clicks { get; set; } = Array.Empty<ClickPoint>();
        public string ObjectName { get; set; } = "";
        public ParameterSet Parameters { get; set; } = new ParameterSet();
    }

    public sealed class GenerationProgress
    {
        public string Stage { get; set; } = "";
        /// <summary>0 to 1 over the whole run; an estimate based on nodes and sampling steps.</summary>
        public double Fraction { get; set; }
        public string Detail { get; set; } = "";
    }

    /// <summary>
    /// The one class most callers need: image in, LOD models and measurements out.
    /// <code>
    /// var options = TrellisOptions.Load();
    /// using var server = new ComfyServer(options);
    /// await server.StartAsync();
    /// var run = await new TrellisGenerator(options).GenerateAsync(new GenerationRequest { ImageFile = "auto.png" });
    /// </code>
    /// </summary>
    public sealed class TrellisGenerator
    {
        private readonly TrellisOptions _o;
        public TrellisGenerator(TrellisOptions options) => _o = options;

        /// <summary>Replace this to plug in SAM directly from C#.</summary>
        public ISegmenter? Sam { get; set; }

        /// <summary>Loads the available weight files into the choices and repairs values that do not exist here.</summary>
        public async Task<Dictionary<string, IReadOnlyList<string>>> ResolveFilesAsync(ParameterSet p)
        {
            using var c = new ComfyClient(_o.Port);
            var result = new Dictionary<string, IReadOnlyList<string>>();
            foreach (var d in ParameterCatalog.All.Where(d => d.ServerChoices != null))
            {
                var parts = d.ServerChoices!.Split('.');
                var files = await c.GetChoicesAsync(parts[0], parts[1]).ConfigureAwait(false);
                result[d.Key] = files;
                if (!files.Contains(p.Text(d.Key)))
                    p[d.Key] = d.Preferred.FirstOrDefault(files.Contains) ?? throw new TrellisException($"Modelldatei fehlt: {d.Label} ({d.Preferred[0]})");
            }
            return result;
        }

        /// <summary>Returns a PNG of the cut-out object exactly as the network will see it.</summary>
        public async Task<byte[]> PreviewCutoutAsync(GenerationRequest r, CancellationToken cancel = default)
        {
            using var c = new ComfyClient(_o.Port);
            var p = r.Parameters.Clone();
            await ResolveFilesAsync(p).ConfigureAwait(false);
            string temp = Path.Combine(_o.Data, "dienst", "temp"); Directory.CreateDirectory(temp);
            var (image, mask) = await UploadAsync(c, r, p, temp, cancel).ConfigureAwait(false);
            var files = await c.RunAsync(WorkflowBuilder.BuildCutoutPreview(p, image, mask), null, cancel).ConfigureAwait(false);
            // An unchanged preview comes from the cache and still lists its file.
            return await c.DownloadAsync(files.FirstOrDefault() ?? throw new TrellisException("Der Freisteller hat kein Bild geliefert.")).ConfigureAwait(false);
        }

        public async Task<RunRecord> GenerateAsync(GenerationRequest r, IProgress<GenerationProgress>? progress = null, CancellationToken cancel = default)
        {
            if (!File.Exists(r.ImageFile)) throw new TrellisException($"Bild nicht gefunden: {r.ImageFile}");
            var p = r.Parameters.Clone();
            using var c = new ComfyClient(_o.Port);
            await ResolveFilesAsync(p).ConfigureAwait(false);

            string name = Clean(r.ObjectName == "" ? Path.GetFileNameWithoutExtension(r.ImageFile) : r.ObjectName);
            var now = DateTime.Now;
            string id = $"{now:yyyy-MM-dd_HHmmss}_{name}_s{p.Long("seed.main")}";
            string folder = Path.Combine(_o.Runs, id);
            Directory.CreateDirectory(folder);
            try
            {
                string input = "eingabe" + Path.GetExtension(r.ImageFile).ToLowerInvariant();
                File.Copy(r.ImageFile, Path.Combine(folder, input), true);
                p.Save(Path.Combine(folder, "einstellungen.json"));
                var (image, mask) = await UploadAsync(c, r, p, folder, cancel).ConfigureAwait(false);
                var graph = WorkflowBuilder.Build(p, image, mask, "studio/" + id);
                File.WriteAllText(Path.Combine(folder, "workflow.json"), graph.ToJsonString(ParameterSet.Json));
                if (p.Flag("run.coldStart")) { await c.FreeMemoryAsync().ConfigureAwait(false); await Task.Delay(3000, cancel).ConfigureAwait(false); }

                var clock = new StageClock(graph.Count, progress);
                IReadOnlyList<OutputFile> outputs;
                int vramStart, vramPeak;
                using (var gpu = new GpuMonitor(_o.Gpu))
                {
                    await Task.Delay(600, cancel).ConfigureAwait(false); // let the monitor see the idle value first
                    clock.Start();
                    outputs = await c.RunAsync(graph, clock, cancel).ConfigureAwait(false);
                    clock.Finish();
                    vramStart = gpu.StartMiB; vramPeak = gpu.PeakMiB;
                }

                progress?.Report(new GenerationProgress { Stage = "Messen", Fraction = 0.98, Detail = "Dreiecke zählen und Abweichungen messen" });
                var record = new RunRecord
                {
                    Id = id, ObjectName = name, Date = now, InputImage = input, Folder = folder, Seed = p.Long("seed.main"), Resolution = p.Text("shape.resolution"),
                    Weights = p.Text("model.main"), ColdStart = p.Flag("run.coldStart"), SecondsTotal = Math.Round(clock.Total, 1), SecondsPerStage = clock.Seconds,
                    VramStartMiB = vramStart, VramPeakMiB = vramPeak, Settings = p.ToJson()
                };
                MeshData? first = null;
                for (int i = 0; i < p.Lods.Count; i++)
                {
                    var f = outputs.FirstOrDefault(x => x.Node == WorkflowBuilder.SaveNodeId(i)) ?? throw new TrellisException($"Für {p.Lods[i].Name} wurde keine Datei erzeugt.");
                    string file = $"{Clean(p.Lods[i].Name)}.glb";
                    if (record.Lods.Any(l => l.File.Equals(file, StringComparison.OrdinalIgnoreCase))) file = $"{i}_{file}";
                    string path = Path.Combine(folder, file);
                    File.WriteAllBytes(path, await c.DownloadAsync(f).ConfigureAwait(false));
                    DeleteServerCopy(f);
                    var mesh = await Task.Run(() => MeshData.Load(path), cancel).ConfigureAwait(false);
                    record.Lods.Add(new LodResult
                    {
                        Name = p.Lods[i].Name, File = file, RequestedTriangles = p.Lods[i].Triangles, SwitchDistance = p.Lods[i].SwitchDistance,
                        Stats = await Task.Run(() => MeshStats.Measure(mesh, new FileInfo(path).Length), cancel).ConfigureAwait(false),
                        ToFirstLod = first == null ? null : await Task.Run(() => MeshDistance.Compare(first, mesh), cancel).ConfigureAwait(false)
                    });
                    first ??= mesh;
                }
                RunStore.Save(record);
                progress?.Report(new GenerationProgress { Stage = "Fertig", Fraction = 1 });
                return record;
            }
            catch
            {
                // Keep settings and workflow of a failed run for diagnosis, but mark it.
                File.WriteAllText(Path.Combine(folder, "ABGEBROCHEN.txt"), DateTime.Now.ToString("s"));
                throw;
            }
        }

        private async Task<(string Image, string? Mask)> UploadAsync(ComfyClient c, GenerationRequest r, ParameterSet p, string folder, CancellationToken cancel)
        {
            // Name by content: the backend cache then recognises an unchanged picture.
            string image = await c.UploadImageAsync(r.ImageFile, Hash(r.ImageFile) + Path.GetExtension(r.ImageFile).ToLowerInvariant()).ConfigureAwait(false);
            string? mask = null;
            switch (p.Text("seg.method"))
            {
                case ParameterCatalog.SegMask:
                    string own = r.MaskFile ?? throw new TrellisException("Wähle zuerst eine Maske aus (Schwarz-Weiß-Bild, Weiß = Objekt).");
                    mask = Path.Combine(folder, "maske.png"); // a copy next to the result; readers go by content, not by extension
                    File.Copy(own, mask, true);
                    break;
                case ParameterCatalog.SegSam:
                    mask = await (Sam ?? new SamPlaceholder(_o.SamCommand)).CreateMaskAsync(r.ImageFile, r.Clicks, Path.Combine(folder, "maske.png"), cancel).ConfigureAwait(false);
                    break;
            }
            return (image, mask == null ? null : await c.UploadImageAsync(mask, "maske_" + Hash(mask) + Path.GetExtension(mask).ToLowerInvariant()).ConfigureAwait(false));
        }

        // The run folder holds the result; without this every model would be stored twice.
        private void DeleteServerCopy(OutputFile f)
        {
            string file = Path.Combine(_o.Data, "dienst", "ausgabe", f.Subfolder, f.FileName);
            if (!File.Exists(file)) return;
            File.Delete(file);
            var dir = Path.GetDirectoryName(file)!;
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }

        private static string Hash(string file)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            using var s = File.OpenRead(file);
            return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").Substring(0, 20).ToLowerInvariant();
        }

        public static string Clean(string s)
        {
            s = Regex.Replace(s.Trim(), @"[^\p{L}\p{Nd}_-]+", "_").Trim('_');
            return s == "" ? "objekt" : s.Length > 60 ? s.Substring(0, 60) : s;
        }

        /// <summary>Turns backend messages into time per stage and an overall progress value.</summary>
        private sealed class StageClock : IProgress<NodeEvent>
        {
            // Rough share of the total time (measured on an RTX 4070 at 1024); only used for the progress bar.
            private static readonly double[] Share = { 0.05, 0.10, 0.30, 0.15, 0.40 };
            private readonly int _nodes;
            private readonly IProgress<GenerationProgress>? _out;
            private readonly HashSet<string> _seen = new HashSet<string>();
            private string _stage = Stages.Prepare;
            private DateTime _start, _last;
            private double _fraction;
            public Dictionary<string, double> Seconds { get; } = Stages.All.ToDictionary(s => s, _ => 0.0);
            public double Total { get; private set; }

            public StageClock(int nodes, IProgress<GenerationProgress>? output) { _nodes = nodes; _out = output; }
            public void Start() => _start = _last = DateTime.UtcNow;

            public void Report(NodeEvent e)
            {
                Close(e.Time);
                _stage = WorkflowBuilder.StageOf(e.Node);
                _seen.Add(e.Node);
                int i = Array.IndexOf(Stages.All, _stage);
                double inside = e.StepCount > 0 ? (double)e.Step / e.StepCount
                    : _stage == Stages.Lod ? (double)_seen.Count(n => n.StartsWith("lod")) / Math.Max(1, _nodes - 27) : 0;
                _fraction = Math.Max(_fraction, Math.Min(0.97, Share.Take(i).Sum() + Share[i] * Math.Min(1, inside)));
                _out?.Report(new GenerationProgress { Stage = _stage, Fraction = _fraction, Detail = e.StepCount > 0 ? $"Schritt {e.Step} von {e.StepCount}" : "" });
            }

            public void Finish()
            {
                Close(DateTime.UtcNow);
                Total = (_last - _start).TotalSeconds;
                foreach (var s in Stages.All) Seconds[s] = Math.Round(Seconds[s], 1);
            }

            private void Close(DateTime t) { Seconds[_stage] += Math.Max(0, (t - _last).TotalSeconds); _last = t; }
        }
    }
}
