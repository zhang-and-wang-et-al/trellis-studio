// Small example of the library, also handy for overnight batches:
//   Trellis2.Cli bild1.png bild2.png [--vorlage einstellungen.json] [--set shape.resolution=512 ...] [--maske maske.png]
//   Trellis2.Cli --parameter        lists every setting
using Trellis2;
using Trellis2.Backend;
using Trellis2.Parameters;
using Trellis2.Study;

if (args.Length == 0 || args.Contains("--parameter"))
{
    foreach (var d in ParameterCatalog.All) Console.WriteLine($"{d.Key,-26} {d.Default,-14} {d.Label}");
    return 0;
}
var images = new List<string>();
var p = new ParameterSet();
var sets = new List<string>();
string? mask = null;
for (int i = 0; i < args.Length; i++)
    switch (args[i])
    {
        case "--vorlage": p = ParameterSet.Load(args[++i]); break;
        case "--set": sets.Add(args[++i]); break;
        case "--maske": mask = args[++i]; break;
        default: images.Add(Path.GetFullPath(args[i])); break;
    }
foreach (var s in sets) { var kv = s.Split('=', 2); p[kv[0]] = double.TryParse(kv[1], System.Globalization.CultureInfo.InvariantCulture, out var n) && ParameterCatalog.Get(kv[0]).Kind is ParameterKind.Integer or ParameterKind.Number ? double.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture) : kv[1]; }

var options = TrellisOptions.Load();
using var server = new ComfyServer(options);
var log = new StreamWriter(Path.Combine(Directory.CreateDirectory(options.Data).FullName, "cli_dienst.log")) { AutoFlush = true };
server.LogLine += l => { lock (log) log.WriteLine(l); };
try
{
    await server.StartAsync();
    var generator = new TrellisGenerator(options);
    foreach (var image in images)
    {
        string last = "";
        var run = await generator.GenerateAsync(new GenerationRequest { ImageFile = image, MaskFile = mask, Parameters = p },
            new Progress<GenerationProgress>(g => { if (g.Stage != last) { last = g.Stage; Console.WriteLine($"  {g.Fraction,4:P0} {g.Stage}"); } }));
        Console.WriteLine($"{run.Id}: {run.SecondsTotal} s, VRAM {run.VramPeakMiB} MiB (Start {run.VramStartMiB}), Dreiecke {run.LodSummary}");
        foreach (var l in run.Lods) Console.WriteLine($"  {l.Name}: wasserdicht={l.Stats.Watertight} Teile={l.Stats.Components} {l.Stats.FileBytes / 1e6:0.0} MB {l.Stats.Maps} Abweichung={l.ToFirstLod?.MeanPercent:0.000}% max={l.ToFirstLod?.MaxPercent:0.00}%");
        Console.WriteLine("  Zeiten: " + string.Join(", ", run.SecondsPerStage.Select(s => $"{s.Key} {s.Value}")));
    }
    return 0;
}
catch (TrellisException e) { Console.Error.WriteLine(e.Message); return 1; }
