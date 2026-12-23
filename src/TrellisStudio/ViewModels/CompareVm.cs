using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Trellis2;
using Trellis2.Export;
using Trellis2.Geometry;
using Trellis2.Study;

namespace TrellisStudio.ViewModels;

/// <summary>A model that can be compared: one LOD of a run, or a hand-made model.</summary>
public sealed record CompareItem(string Name, string File, bool IsHandMade) { public override string ToString() => Name; }
public sealed record CompareRow(string What, string A, string B, string Help);
public sealed record DistanceRow(double Distance, int Pixels, double Silhouette, double Edge, double Color, string Verdict);

public sealed partial class CompareVm : ObservableObject
{
    public AppState App => AppState.Current;
    public ObservableCollection<CompareItem> Items { get; } = new();
    public ObservableCollection<CompareRow> Rows { get; } = new();
    public ObservableCollection<DistanceRow> Distances { get; } = new();
    [ObservableProperty] private CompareItem? _a;
    [ObservableProperty] private CompareItem? _b;
    [ObservableProperty] private bool _align = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private double _objectHeight = 2;
    [ObservableProperty] private string _distanceList = "10; 25; 50; 100; 200; 400";
    public float[]? MatrixB { get; private set; }
    /// <summary>Set by the page, because only the 3D view can render.</summary>
    public Func<ViewerModel, ViewerModel, IEnumerable<double>, Task<ViewDifference[]>>? Measure { get; set; }
    public Func<ViewerModel, ViewerModel, Task>? Show { get; set; }
    private string HandFolder => Path.Combine(App.Options.Data, "handmodelle");

    public CompareVm() { Reload(); App.Runs.CollectionChanged += (_, _) => Reload(); }

    partial void OnAChanged(CompareItem? value) => _compared = false;
    partial void OnBChanged(CompareItem? value) => _compared = false;
    private bool _compared;

    private void Reload()
    {
        var (a, b) = (A?.File, B?.File);
        Items.Clear();
        if (Directory.Exists(HandFolder)) foreach (var f in Directory.GetFiles(HandFolder, "*.glb")) Items.Add(new CompareItem("Handmodell: " + Path.GetFileNameWithoutExtension(f), f, true));
        foreach (var r in App.Runs) foreach (var l in r.Lods) Items.Add(new CompareItem($"{r.ObjectName} · {l.Name} · {l.Stats.Triangles:N0} Dreiecke · {r.Date:dd.MM. HH:mm}", r.PathOf(l), false));
        A = Items.FirstOrDefault(i => i.File == a); B = Items.FirstOrDefault(i => i.File == b);
    }

    [RelayCommand]
    private Task AddHandModel() => App.Try(async () =>
    {
        var d = new OpenFileDialog { Title = "Von Hand gebautes Modell laden", Filter = "3D-Modelle|*.glb;*.gltf;*.fbx;*.obj;*.blend;*.stl;*.ply", Multiselect = true };
        if (d.ShowDialog() != true) return;
        IsBusy = true;
        try
        {
            Directory.CreateDirectory(HandFolder);
            foreach (var f in d.FileNames)
            {
                string target = Path.Combine(HandFolder, TrellisGenerator.Clean(Path.GetFileNameWithoutExtension(f)) + ".glb");
                if (File.Exists(target)) throw new TrellisException($"Ein Handmodell „{Path.GetFileNameWithoutExtension(target)}“ gibt es schon. Benenne die Datei um.");
                if (Path.GetExtension(f).Equals(".glb", StringComparison.OrdinalIgnoreCase)) File.Copy(f, target);
                else await ModelExporter.ConvertToGlbAsync(f, target, App.Options);
                Reload();
                B = Items.First(i => i.File == target);
            }
            App.Info("Handmodell geladen. Es kann jetzt als A oder B gewählt werden.");
        }
        finally { IsBusy = false; }
    });

    [RelayCommand] private void Swap() => (A, B) = (B, A);

    [RelayCommand]
    private Task Compare() => App.Try(async () =>
    {
        if (A == null || B == null) throw new TrellisException("Wähle links und rechts je ein Modell.");
        var distances = DistanceList.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : throw new TrellisException($"„{s}“ ist keine gültige Entfernung.")).ToArray();
        IsBusy = true;
        try
        {
            var (a, b, align) = (A, B, Align && (A.IsHandMade || B.IsHandMade));
            var (ma, mb, sa, sb, t, d) = await Task.Run(() =>
            {
                var ma = MeshData.Load(a.File); var mb = MeshData.Load(b.File);
                Matrix4x4? t = align ? MeshAlignment.Align(ma, mb) : null;
                return (ma, mb, MeshStats.Measure(ma, new FileInfo(a.File).Length), MeshStats.Measure(mb, new FileInfo(b.File).Length), t, MeshDistance.Compare(ma, mb, t));
            });
            MatrixB = t is { } m ? new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 } : null;
            var va = new ViewerModel(a.File, "A · " + a.Name); var vb = new ViewerModel(b.File, "B · " + b.Name, MatrixB);
            await Show!(va, vb);

            Rows.Clear();
            void Row(string what, Func<MeshStats, object> f, string help) => Rows.Add(new CompareRow(what, $"{f(sa):N0}", $"{f(sb):N0}", help));
            Row("Dreiecke", s => s.Triangles, "Bestimmt den Rechenaufwand in der Simulation.");
            Row("Punkte (Vertices)", s => s.VerticesWelded, "Echte Punkte der Oberfläche, UV-Nähte nicht doppelt gezählt.");
            Row("Punkte in der Datei", s => s.VerticesStored, "So viele verarbeitet die Grafikkarte.");
            Row("Einzelne Teile", s => s.Components, "Zusammenhängende Netzteile.");
            Row("Offene Kanten", s => s.OpenEdges, "0 = geschlossenes Netz.");
            Row("Unsaubere Kanten", s => s.NonManifoldEdges, "Kanten mit mehr als zwei Flächen.");
            Row("Texturgröße (px)", s => s.TextureSize, "Größte enthaltene Textur.");
            Rows.Add(new CompareRow("Karten", sa.Maps, sb.Maps, "Enthaltene Materialkarten."));
            Rows.Add(new CompareRow("Datei (MB)", $"{sa.FileBytes / 1e6:0.0}", $"{sb.FileBytes / 1e6:0.0}", ""));
            Summary = $"Formabweichung B gegen A: im Mittel {d.MeanPercent:0.00} %, 95 % der Fläche unter {d.P95Percent:0.00} %, größte {d.MaxPercent:0.0} % (Prozent der Objektdiagonale). F-Score bei 1 %: {d.FScore1Percent:0}.";

            var (lo, hi) = ma.Bounds(); var size = hi - lo;
            double diagonal = ObjectHeight * size.Length() / Math.Max(size.Y, 1e-9);
            double Pixels(double dist) => diagonal * App.Options.ScreenHeight / (2 * dist * Math.Tan(App.Options.CameraFov * Math.PI / 360));
            var views = await Measure!(va, vb, distances.Select(Pixels));
            Distances.Clear();
            for (int i = 0; i < views.Length; i++)
            {
                var v = views[i];
                // Rule of thumb until the blind ratings give a measured limit.
                string verdict = v.Edge <= 0.5 && v.Color <= 5 ? "kaum sichtbar" : v.Edge <= 1.5 && v.Color <= 10 ? "sichtbar" : "deutlich sichtbar";
                Distances.Add(new DistanceRow(distances[i], v.Px, v.Silhouette, v.Edge, v.Color, verdict));
                Csv.Append(Path.Combine(App.Options.Data, "studie", "vergleiche.csv"),
                    new[] { "Datum", "Modell A", "Modell B", "Dreiecke A", "Dreiecke B", "Ausgerichtet", "Abweichung Mittel %", "Abweichung P95 %", "Abweichung Max %", "F-Score 1 %", "Objekthöhe m", "Entfernung m", "Pixel", "Pixel gemessen", "Umriss gleich %", "Rand verschoben px", "Bildunterschied %" },
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), a.Name, b.Name, sa.Triangles, sb.Triangles, align, d.MeanPercent, d.P95Percent, d.MaxPercent, d.FScore1Percent, ObjectHeight, distances[i], v.Wanted, v.Px, v.Silhouette, v.Edge, v.Color);
            }
            _compared = true;
            App.Info("Vergleich fertig und in data\\studie\\vergleiche.csv gespeichert.");
        }
        finally { IsBusy = false; }
    });

    [RelayCommand]
    private void AddToRating()
    {
        if (!_compared || A == null || B == null) { App.Error(new TrellisException("Vergleiche das Paar zuerst, damit beide Modelle richtig übereinander liegen.")); return; }

        RatingPair.Add(App.Options.Data, new RatingPair { NameA = A.Name, FileA = A.File, NameB = B.Name, FileB = B.File, MatrixB = MatrixB });
        App.Info("Paar zum Bewertungsbogen hinzugefügt (Seite „Studie“).");
    }
    [RelayCommand] private void OpenStudyFolder() { var f = Path.Combine(App.Options.Data, "studie"); Directory.CreateDirectory(f); AppState.Open(f); }
}

public sealed class RatingPair
{
    public string NameA { get; set; } = ""; public string FileA { get; set; } = "";
    public string NameB { get; set; } = ""; public string FileB { get; set; } = "";
    public float[]? MatrixB { get; set; }
    public static event Action? Changed;
    private static string PathIn(string data) => Path.Combine(data, "studie", "bewertungspaare.json");
    public static List<RatingPair> Load(string data) => File.Exists(PathIn(data)) ? JsonSerializer.Deserialize<List<RatingPair>>(File.ReadAllText(PathIn(data)))! : new();
    public static void Save(string data, List<RatingPair> pairs)
    { Directory.CreateDirectory(Path.GetDirectoryName(PathIn(data))!); File.WriteAllText(PathIn(data), JsonSerializer.Serialize(pairs, new JsonSerializerOptions { WriteIndented = true })); Changed?.Invoke(); }
    public static void Add(string data, RatingPair p) { var l = Load(data); l.Add(p); Save(data, l); }
}
