using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Trellis2;
using Trellis2.Study;

namespace TrellisStudio.ViewModels;

public sealed record TimeEntry(string Date, string Object, string Method, string Lod, string Phase, double Minutes, string Note);

/// <summary>Working time per phase, and blind ratings by colleagues. Everything ends up as CSV in data\studie.</summary>
public sealed partial class StudyVm : ObservableObject
{
    public AppState App => AppState.Current;
    private string Folder => Path.Combine(App.Options.Data, "studie");

    // ---- stopwatch ----
    public string[] Methods { get; } = { "Von Hand", "Generiert", "Generiert und nachbearbeitet" };
    public string[] Phases { get; } = { "Material suchen", "Grundform", "Modellieren", "UV", "Textur", "LOD ableiten", "Generieren", "Nacharbeit", "Export und Einbau" };
    public ObservableCollection<TimeEntry> Times { get; } = new();
    [ObservableProperty] private string _object = "";
    [ObservableProperty] private string _method = "Von Hand";
    [ObservableProperty] private string _lod = "LOD0";
    [ObservableProperty] private string _phase = "Modellieren";
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private string _clock = "0:00:00";
    [ObservableProperty] private bool _isRunning;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private TimeSpan _before;
    private DateTime _since;
    private TimeSpan Elapsed => _before + (IsRunning ? DateTime.UtcNow - _since : TimeSpan.Zero);

    // ---- rating ----
    public ObservableCollection<RatingPair> Pairs { get; } = new();
    public string[] Scale { get; } = { "Links klar besser", "Links etwas besser", "Gleich", "Rechts etwas besser", "Rechts klar besser" };
    public string[] Yes { get; } = { "Beide", "Nur links", "Nur rechts", "Keins" };
    [ObservableProperty] private string _rater = "";
    [ObservableProperty] private bool _isRating;
    [ObservableProperty] private string _ratingTitle = "";
    [ObservableProperty] private string? _shape;
    [ObservableProperty] private string? _material;
    [ObservableProperty] private string? _usable;
    [ObservableProperty] private string _comment = "";
    private List<(RatingPair Pair, bool Swapped)> _queue = new();
    private int _index;
    private DateTime _shownAt;
    public Func<ViewerModel?, ViewerModel?, Task>? Show { get; set; }

    public StudyVm()
    {
        _timer.Tick += (_, _) => Clock = Elapsed.ToString(@"h\:mm\:ss");
        LoadTimes(); LoadPairs();
        RatingPair.Changed += LoadPairs;
    }
    private void LoadPairs() { Pairs.Clear(); foreach (var p in RatingPair.Load(App.Options.Data)) Pairs.Add(p); }
    private void LoadTimes()
    {
        string f = Path.Combine(Folder, "zeiten.csv");
        if (!File.Exists(f)) return;
        foreach (var c in File.ReadLines(f).Skip(1).Select(l => l.Split(';')).Where(c => c.Length >= 7).Reverse())
            Times.Add(new TimeEntry(c[0], c[1], c[2], c[3], c[4], double.TryParse(c[5], out var m) ? m : 0, c[6].Trim('"')));
    }

    [RelayCommand]
    private void StartPause()
    {
        if (IsRunning) { _before = Elapsed; IsRunning = false; _timer.Stop(); }
        else { _since = DateTime.UtcNow; IsRunning = true; _timer.Start(); }
    }
    [RelayCommand]
    private void SaveTime()
    {
        if (Object.Trim() == "") { App.Error(new TrellisException("Trage zuerst den Namen des Objekts ein.")); return; }
        if (Elapsed.TotalSeconds < 1) { App.Error(new TrellisException("Die Uhr steht noch auf null.")); return; }
        if (IsRunning) StartPause();
        string Clean(string s) => s.Replace(';', ',').Replace('\n', ' ').Replace('\r', ' ').Replace("\"", "'").Trim();
        var e = new TimeEntry(DateTime.Now.ToString("yyyy-MM-dd HH:mm"), Clean(Object), Method, Clean(Lod), Phase, Math.Round(_before.TotalMinutes, 2), Clean(Note));
        Csv.Append(Path.Combine(Folder, "zeiten.csv"), new[] { "Datum", "Objekt", "Methode", "LOD", "Arbeitsschritt", "Minuten", "Notiz" }, e.Date, e.Object, e.Method, e.Lod, e.Phase, e.Minutes, e.Note);
        Times.Insert(0, e);
        _before = TimeSpan.Zero; Clock = "0:00:00"; Note = "";
    }

    [RelayCommand] private void RemovePair(RatingPair? p) { if (p == null) return; var l = Pairs.ToList(); l.Remove(p); RatingPair.Save(App.Options.Data, l); }

    [RelayCommand]
    private Task StartRating() => App.Try(async () =>
    {
        if (Rater.Trim() == "") throw new TrellisException("Trage ein Kürzel ein, zum Beispiel P01. Bitte keine echten Namen.");
        if (Pairs.Count == 0) throw new TrellisException("Es gibt noch keine Paare. Lege sie auf der Seite „Vergleichen“ an.");
        // Order and side are random per person, so neither gives away which model is which.
        _queue = Pairs.OrderBy(_ => Random.Shared.Next()).Select(p => (p, Random.Shared.Next(2) == 1)).ToList();
        _index = 0; IsRating = true;
        await ShowPair();
    });

    private async Task ShowPair()
    {
        var (p, swapped) = _queue[_index];
        Shape = Material = Usable = null; Comment = "";
        RatingTitle = $"Paar {_index + 1} von {_queue.Count}";
        var a = new ViewerModel(p.FileA, swapped ? "Rechts" : "Links"); var b = new ViewerModel(p.FileB, swapped ? "Links" : "Rechts", p.MatrixB);
        await Show!(swapped ? b : a, swapped ? a : b);
        _shownAt = DateTime.UtcNow;
    }

    [RelayCommand]
    private Task NextPair() => App.Try(async () =>
    {
        if (Shape == null || Material == null || Usable == null) throw new TrellisException("Bitte alle drei Fragen beantworten.");
        var (p, swapped) = _queue[_index];
        int Score(string s) => (Array.IndexOf(Scale, s) - 2) * (swapped ? -1 : 1);        // -2 = A clearly better, +2 = B clearly better
        bool left = Usable is "Beide" or "Nur links", right = Usable is "Beide" or "Nur rechts";
        Csv.Append(Path.Combine(Folder, "bewertungen.csv"),
            new[] { "Datum", "Person", "Modell A", "Modell B", "A war", "Form (-2 = A besser, 2 = B besser)", "Material (-2 = A besser, 2 = B besser)", "A brauchbar", "B brauchbar", "Sekunden", "Kommentar" },
            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Rater.Trim(), p.NameA, p.NameB, swapped ? "rechts" : "links", Score(Shape), Score(Material), swapped ? right : left, swapped ? left : right, Math.Round((DateTime.UtcNow - _shownAt).TotalSeconds, 1), Comment.Replace('\n', ' ').Replace('\r', ' '));
        if (++_index < _queue.Count) { await ShowPair(); return; }
        IsRating = false; Rater = "";
        await Show!(null, null);
        App.Info("Danke! Alle Paare sind bewertet und gespeichert.");
    });
    [RelayCommand] private Task StopRating() { IsRating = false; return Show!(null, null); }
    [RelayCommand] private void OpenFolder() { Directory.CreateDirectory(Folder); AppState.Open(Folder); }
}
