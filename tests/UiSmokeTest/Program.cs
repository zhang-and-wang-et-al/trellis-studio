// Drives the real window from the inside with the real model and saves pictures of every page.
//   UiSmokeTest <image> <output folder> [seiten] [erzeugen] [masken] [vergleich] [export] [studie]
// Needs a finished setup and a GPU. Works on a locked screen, because WPF renders into memory.
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Trellis2.Parameters;
using Trellis2.Segmentation;
using TrellisStudio;
using TrellisStudio.ViewModels;
using TrellisStudio.Views;

static class Program
{
    static string _out = "";
    static MainWindow _w = null!;
    static int _failed;

    [STAThread]
    static int Main(string[] args)
    {
        string image = Path.GetFullPath(args[0]); _out = Path.GetFullPath(args[1]); Directory.CreateDirectory(_out);
        var steps = args.Skip(2).ToHashSet();
        var app = new App(); app.InitializeComponent();
        app.StartupUri = new Uri("pack://application:,,,/TrellisStudio;component/MainWindow.xaml");
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () =>
        {
            try { _w = (MainWindow)app.MainWindow; await Run(image, steps); }
            catch (Exception e) { Console.WriteLine("FEHLER " + e); _failed++; }
            _w.Close();
        });
        app.Run();
        Console.WriteLine(_failed == 0 ? "UI OK" : $"UI {_failed} FEHLER");
        return _failed;
    }

    static void Check(bool ok, string what) { Console.WriteLine((ok ? "ok      " : "FEHLER  ") + what); if (!ok) _failed++; }

    static async Task Run(string image, HashSet<string> steps)
    {
        var s = AppState.Current; var g = _w.Generate.Vm;
        for (int i = 0; i < 240 && s.ServerState is not ("Bereit" or "Fehler"); i++) await Task.Delay(500);
        Check(s.ServerState == "Bereit", "Dienst startet: " + s.ServerState + " " + s.Message);
        await Task.Delay(1500);
        g.Add(new[] { image });

        if (steps.Contains("seiten"))
        {
            await Shot("1_einfach");
            g.Parameters.Level = DetailLevel.Experte; foreach (var x in g.Parameters.Groups) x.IsOpen = true;
            await Shot("2_experte");
            var left = Find<System.Windows.Controls.ScrollViewer>(Find<GenerateView>(_w)!)!;
            for (int i = 0; i < 3; i++) { left.ScrollToVerticalOffset(480 + i * 1500); await Shot("2_experte_" + (char)('a' + i)); }
            left.ScrollToTop();
            Check(g.Parameters.All.Count(p => p.IsShown) >= 60, $"Expertenansicht zeigt {g.Parameters.All.Count(p => p.IsShown)} von {g.Parameters.All.Count()} Einstellungen");
            g.Parameters.Search = "Kante"; await Shot("3_suche"); g.Parameters.Search = ""; g.Parameters.Level = DetailLevel.Einfach;
            g.Preset = "Technisches Objekt (Fahrzeug, Gebäude)"; Check(g.Parameters.Set.Text("decimate.mode") == "qem", "Vorlage wirkt"); g.ResetAllCommand.Execute(null);
            foreach (var (i, n) in new[] { (1, "4_vergleichen"), (2, "5_studie"), (3, "6_laeufe"), (4, "7_einstellungen") }) { s.Tab = i; await Task.Delay(1200); await Shot(n); }
            s.Tab = 0;
        }
        if (steps.Contains("masken"))
        {
            await g.PreviewCutoutCommand.ExecuteAsync(null); Check(g.Image!.Cutout != null, "BiRefNet-Vorschau " + s.Message); await Shot("8_birefnet");
            double auto = Covered(g.Image.Cutout!);
            string alpha = Path.Combine(_out, "alpha.png"), mask = Path.Combine(_out, "maske.png");
            MakeTestImages(g.Image.Cutout!, alpha, mask);
            g.Add(new[] { alpha });
            g.Parameters.Set["seg.method"] = ParameterCatalog.SegAlpha; g.Parameters.OnChanged();
            await g.PreviewCutoutCommand.ExecuteAsync(null); Check(Math.Abs(Covered(g.Image.Cutout!) - auto) < 0.06, $"Alpha-Freisteller: Objekt füllt {Covered(g.Image.Cutout!):P0}, automatisch {auto:P0} " + s.Message);
            g.Image.MaskFile = mask; g.Parameters.Set["seg.method"] = ParameterCatalog.SegMask; g.Parameters.OnChanged();
            await g.PreviewCutoutCommand.ExecuteAsync(null); Check(Math.Abs(Covered(g.Image.Cutout!) - auto) < 0.06, $"Eigene Maske: {Covered(g.Image.Cutout!):P0} " + s.Message);
            g.Parameters.Set["seg.method"] = ParameterCatalog.SegSam; g.Parameters.OnChanged(); g.Image.Clicks.Add(new ClickPoint { X = 300, Y = 300 });
            string command = s.Options.SamCommand;
            s.Options.SamCommand = ""; await g.PreviewCutoutCommand.ExecuteAsync(null); Check(s.MessageIsError && s.Message.Contains("SAM"), "SAM ohne Anbindung wird erklärt"); await Shot("9_sam_hinweis");
            s.Options.SamCommand = "python sam_adapter\\sam_adapter.py --test --image {image} --points {points} --mask {mask}"; g.Image.Cutout = null;
            await g.PreviewCutoutCommand.ExecuteAsync(null); Check(g.Image.Cutout != null, "SAM-Platzhalter mit Testmaske " + s.Message);
            s.Options.SamCommand = command; g.RemoveImageCommand.Execute(null); g.ResetAllCommand.Execute(null); g.ShowCutout = false;
        }
        if (steps.Contains("erzeugen"))
        {
            g.Parameters.Set["shape.resolution"] = "512"; g.Parameters.Set["remesh.resolution"] = 512; g.Parameters.OnChanged();
            var t = g.GenerateCommand.ExecuteAsync(null); await Task.Delay(9000); Check(g.IsBusy && g.ProgressText != "", "Fortschritt: " + g.ProgressText); await Shot("10_laeuft"); await t;
            Check(!s.MessageIsError && g.Run!.Lods.Count == 4, "Erzeugen: " + s.Message);
            await Task.Delay(2500); await Shot("11_fertig");
            var first = g.Run!;
            g.Parameters.Lods.RemoveAt(3); g.Parameters.Lods[1].Triangles = 3000; await g.RebuildLodsCommand.ExecuteAsync(null);
            Check(g.Run != first && g.Run!.Lods.Count == 3 && Math.Abs(g.Run.Lods[1].Stats.Triangles - 3000) < 60 && g.Run.SecondsPerStage["Form"] < 1, $"Nur LODs: {g.Run!.SecondsTotal} s statt {first.SecondsTotal} s");
            t = g.GenerateCommand.ExecuteAsync(null); g.Parameters.Set["seed.main"] = 7; await Task.Delay(400); g.CancelCommand.Execute(null); await t; Check(s.Message == "Abgebrochen.", "Abbrechen: " + s.Message);
        }
        if (steps.Contains("vergleich"))
        {
            s.Tab = 1; await Task.Delay(1000);
            var c = Find<CompareView>(_w)!.Vm; var run = s.Runs.First(r => r.Lods.Count > 2);
            c.A = c.Items.First(i => i.File == run.PathOf(run.Lods[0])); c.B = c.Items.First(i => i.File == run.PathOf(run.Lods[2]));
            await c.CompareCommand.ExecuteAsync(null); Check(!s.MessageIsError && c.Distances.Count == 6, "Vergleich: " + s.Message); Console.WriteLine("        " + c.Summary);
            foreach (var d in c.Distances) Console.WriteLine($"        {d.Distance} m: {d.Pixels} px, Umriss {d.Silhouette:0.0} %, Rand {d.Edge:0.00} px, Bild {d.Color:0.0} %, {d.Verdict}");
            Check(c.Distances[^1].Color <= c.Distances[0].Color + 3, "Unterschied wird mit der Entfernung nicht größer");
            await Task.Delay(1500); await Shot("12_vergleich"); Find<System.Windows.Controls.ScrollViewer>(Find<CompareView>(_w)!)!.ScrollToEnd(); await Shot("12_vergleich_b");
            c.B = c.A; await c.CompareCommand.ExecuteAsync(null); Check(c.Distances.All(d => d.Silhouette > 99.9 && d.Color < 0.5), "Gleiches Modell = kein Unterschied");
        }
        if (steps.Contains("handmodell"))
        {
            // Stands in for a hand-made model: LOD1 turned by 90 degrees, 7 m high, Z up, as FBX.
            var run = s.Runs.First(r => r.Lods.Count > 2); string folder = Path.Combine(_out, "hand"), hand = Path.Combine(s.Options.Data, "handmodelle", "ui_test.glb"); Directory.CreateDirectory(Path.GetDirectoryName(hand)!);
            var f = await Trellis2.Export.ModelExporter.ExportAsync(new[] { ("LOD1", run.PathOf(run.Lods[1])) }.ToList(), "hand", folder, new Trellis2.Export.ExportSettings { Format = "fbx", SizeMeans = "hoehe", SizeMeters = 7, ZUp = true, PivotAtGround = true, RotateDegrees = 90 }, s.Options);
            await Trellis2.Export.ModelExporter.ConvertToGlbAsync(f.First(x => x.EndsWith(".fbx")), hand, s.Options); s.ReloadRuns();
            s.Tab = 1; await Task.Delay(1000); var c = Find<CompareView>(_w)!.Vm;
            c.A = c.Items.First(i => i.File == run.PathOf(run.Lods[0])); c.B = c.Items.First(i => i.File == hand); await c.CompareCommand.ExecuteAsync(null);
            Check(!s.MessageIsError && c.Distances[0].Silhouette > 90, $"Handmodell ausgerichtet: Umriss {c.Distances.FirstOrDefault()?.Silhouette:0.0} % {s.Message}"); Console.WriteLine("        " + c.Summary);
            await Task.Delay(1500); await Shot("15_handmodell"); File.Delete(hand);
        }
        if (steps.Contains("export"))
        {
            var r = _w.RunsPage.Vm; s.Tab = 3; r.Selected = s.Runs.First(x => x.Lods.Count > 2); r.SizeMeters = 2; r.TargetFolder = Path.Combine(_out, "export");
            foreach (var f in new[] { "obj", "fbx", "fbx-unity", "glb" }) { r.Format = f; r.ObjectName = "axt_" + f; await r.ExportCommand.ExecuteAsync(null); Check(!s.MessageIsError, $"Export {f}: {s.Message}"); }
            await Shot("13_export");
        }
        if (steps.Contains("studie"))
        {
            var c = Find<CompareView>(_w)?.Vm; s.Tab = 2; await Task.Delay(1000); var v = Find<StudyView>(_w)!.Vm;
            v.Object = "UI-Test"; v.StartPauseCommand.Execute(null); await Task.Delay(1300); v.SaveTimeCommand.Execute(null); Check(v.Times.FirstOrDefault()?.Object == "UI-Test", "Zeit gespeichert");
            var run = s.Runs.First(x => x.Lods.Count > 2); var before = RatingPair.Load(s.Options.Data);
            RatingPair.Save(s.Options.Data, new() { new RatingPair { NameA = "A", FileA = run.PathOf(run.Lods[0]), NameB = "B", FileB = run.PathOf(run.Lods[1]) } });
            v.Rater = "TEST"; await v.StartRatingCommand.ExecuteAsync(null); await Task.Delay(2000); await Shot("14_bewertung");
            v.Shape = v.Scale[2]; v.Material = v.Scale[2]; v.Usable = v.Yes[0]; await v.NextPairCommand.ExecuteAsync(null); Check(!v.IsRating && !s.MessageIsError, "Bewertung: " + s.Message);
            RatingPair.Save(s.Options.Data, before);
        }
    }

    static T? Find<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var c = VisualTreeHelper.GetChild(d, i); if (c is T t) return t; if (Find<T>(c) is { } r) return r; }
        return null;
    }

    static double Covered(BitmapSource b)
    {
        var f = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0); var d = new byte[f.PixelWidth * f.PixelHeight * 4]; f.CopyPixels(d, f.PixelWidth * 4, 0);
        int n = 0; for (int i = 0; i < d.Length; i += 4) if (d[i] + d[i + 1] + d[i + 2] > 24) n++;
        return n / (double)(d.Length / 4);
    }

    static void MakeTestImages(BitmapSource cut, string alpha, string mask)
    {
        var f = new FormatConvertedBitmap(cut, PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, h = f.PixelHeight; var d = new byte[w * h * 4]; f.CopyPixels(d, w * 4, 0); var m = new byte[w * h];
        for (int i = 0; i < m.Length; i++) { bool on = d[4 * i] + d[4 * i + 1] + d[4 * i + 2] > 24; m[i] = (byte)(on ? 255 : 0); d[4 * i + 3] = m[i]; if (!on) d[4 * i] = d[4 * i + 1] = d[4 * i + 2] = 200; }
        SavePng(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, d, w * 4), alpha); SavePng(BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, m, w), mask);
    }
    static void SavePng(BitmapSource b, string file) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var s = File.Create(file); e.Save(s); }

    static async Task Shot(string name)
    {
        await _w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); await Task.Delay(400);
        var root = (FrameworkElement)_w.Content; var v = new DrawingVisual();
        ModelViewer? viewer = Find<ModelViewer>(root); byte[]? view = viewer is { IsVisible: true } ? await viewer.CaptureAsync() : null;
        using (var c = v.RenderOpen())
        {
            c.DrawRectangle(_w.Background, null, new Rect(root.RenderSize)); c.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(root.RenderSize));
            if (view != null) c.DrawImage(ImageItem.Load(view), viewer!.TransformToAncestor(root).TransformBounds(new Rect(viewer.RenderSize)));
        }
        var b = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32); b.Render(v); SavePng(b, Path.Combine(_out, name + ".png"));
    }
}
