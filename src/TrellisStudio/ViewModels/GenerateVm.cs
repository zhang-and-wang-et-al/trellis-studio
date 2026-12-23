using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Trellis2;
using Trellis2.Parameters;
using Trellis2.Segmentation;
using Trellis2.Study;

namespace TrellisStudio.ViewModels;

public sealed partial class ImageItem : ObservableObject
{
    public string File { get; }
    public BitmapSource Picture { get; }
    public ObservableCollection<ClickPoint> Clicks { get; } = new();
    [ObservableProperty] private string _objectName;
    [ObservableProperty] private string? _maskFile;
    [ObservableProperty] private BitmapSource? _cutout;

    public ImageItem(string file) { File = file; Picture = Load(System.IO.File.ReadAllBytes(file)); _objectName = TrellisGenerator.Clean(Path.GetFileNameWithoutExtension(file)); }

    public static BitmapSource Load(byte[] data)
    {
        var b = new BitmapImage();
        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(data); b.EndInit(); b.Freeze();
        return b;
    }
}

public sealed partial class GenerateVm : ObservableObject
{
    public static readonly string[] ImageTypes = { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
    public AppState App => AppState.Current;
    public ParametersVm Parameters { get; } = new();
    public ObservableCollection<ImageItem> Images { get; } = new();
    public ObservableCollection<string> PresetNames { get; } = new();
    public string[] Modes { get; } = { "material", "form", "netz", "farbe", "rauheit", "metall", "normal", "ao" };

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasImage))] private ImageItem? _image;
    [ObservableProperty] private bool _showCutout;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(GenerateCommand), nameof(GenerateAllCommand), nameof(RebuildLodsCommand), nameof(PreviewCutoutCommand))] private bool _isBusy;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RebuildLodsCommand))] private RunRecord? _run;
    [ObservableProperty] private LodResult? _lod;
    [ObservableProperty] private string? _preset = "Standard";
    private CancellationTokenSource? _cancel;

    public bool HasImage => Image != null;
    public bool NeedsClicks => Parameters.Set.Text("seg.method") == ParameterCatalog.SegSam;
    public bool NeedsMask => Parameters.Set.Text("seg.method") == ParameterCatalog.SegMask;
    private bool CanRun => !IsBusy;
    private bool CanRebuild => !IsBusy && Run != null;

    public GenerateVm()
    {
        Parameters.Changed += () => { OnPropertyChanged(nameof(NeedsClicks)); OnPropertyChanged(nameof(NeedsMask)); };
        Images.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasImage));
        LoadPresetNames();
        Run = App.Runs.FirstOrDefault();
    }

    partial void OnRunChanged(RunRecord? value) => Lod = value?.Lods.FirstOrDefault();

    // ---- images ----
    [RelayCommand]
    private void AddImages()
    {
        var d = new OpenFileDialog { Multiselect = true, Filter = "Bilder|*.png;*.jpg;*.jpeg;*.webp;*.bmp" };
        if (d.ShowDialog() == true) Add(d.FileNames);
    }
    public void Add(IEnumerable<string> files)
    {
        foreach (var f in files.Where(f => ImageTypes.Contains(Path.GetExtension(f).ToLowerInvariant())))
            try { var i = new ImageItem(f); Images.Add(i); Image = i; ShowCutout = false; }
            catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException) { App.Error(new TrellisException($"{Path.GetFileName(f)} ist kein lesbares Bild.", e)); }
    }
    [RelayCommand] private void RemoveImage() { if (Image == null) return; int i = Images.IndexOf(Image); Images.Remove(Image); Image = Images.Count > 0 ? Images[Math.Min(i, Images.Count - 1)] : null; }
    [RelayCommand] private void ClearClicks() => Image?.Clicks.Clear();
    [RelayCommand]
    private void ChooseMask()
    {
        var d = new OpenFileDialog { Title = "Maske wählen (Weiß = Objekt)", Filter = "Bilder|*.png;*.jpg;*.jpeg;*.bmp" };
        if (Image != null && d.ShowDialog() == true) Image.MaskFile = d.FileName;
    }

    private GenerationRequest Request(ImageItem i, ParameterSet p) => new() { ImageFile = i.File, MaskFile = i.MaskFile, Clicks = i.Clicks.ToList(), ObjectName = i.ObjectName, Parameters = p };

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task PreviewCutout() => Busy("Freisteller läuft …", async cancel =>
    {
        var i = Image ?? throw new TrellisException("Lade zuerst ein Bild.");
        i.Cutout = ImageItem.Load(await new TrellisGenerator(App.Options).PreviewCutoutAsync(Request(i, Parameters.Snapshot()), cancel));
        ShowCutout = true;
    });

    // ---- generation ----
    [RelayCommand(CanExecute = nameof(CanRun))] private Task Generate() => GenerateImages(Image == null ? new() : new() { Image });
    [RelayCommand(CanExecute = nameof(CanRun))] private Task GenerateAll() => GenerateImages(Images.ToList());

    private Task GenerateImages(List<ImageItem> images) => Busy("Vorbereiten …", async cancel =>
    {
        if (images.Count == 0) throw new TrellisException("Lade zuerst ein Bild: hineinziehen oder „Bild laden“.");
        var settings = Parameters.Snapshot();
        int variants = settings.Int("run.variants"), total = images.Count * variants, n = 0;
        var failed = new List<string>();
        foreach (var image in images)
            for (int v = 0; v < variants; v++, n++)
            {
                var p = settings.Clone();
                p["seed.main"] = settings.Long("seed.main") + v;
                // With separate seeds the main seed is unused, so variants must move those too.
                if (p.Flag("seed.separate")) foreach (var k in new[] { "seed.structure", "seed.shape", "seed.refine", "seed.texture" }) p[k] = settings.Long(k) + v;
                try { await RunOne(Request(image, p), n, total, cancel); }
                catch (Exception e) when (e is not OperationCanceledException && total > 1) { failed.Add($"{image.ObjectName} (Seed {p.Long("seed.main")}): {e.Message}"); }
            }
        if (failed.Count > 0) throw new TrellisException($"{total - failed.Count} von {total} fertig. Nicht geklappt:\n" + string.Join("\n", failed));
        App.Info(total == 1 ? $"Fertig in {Run!.SecondsTotal:0} Sekunden." : $"Alle {total} Modelle sind fertig.");
    });

    /// <summary>Same model, new LOD table. The backend reuses the neural result if it is still in memory.</summary>
    [RelayCommand(CanExecute = nameof(CanRebuild))]
    private Task RebuildLods() => Busy("LOD-Stufen werden neu berechnet …", async cancel =>
    {
        var old = Run!; var now = Parameters.Snapshot(); var p = ParameterSet.FromJson(old.Settings!);
        foreach (var d in ParameterCatalog.All.Where(d => new[] { "remesh.", "normals.", "decimate.", "uv.", "bake.", "ao." }.Any(d.Key.StartsWith))) p[d.Key] = now[d.Key];
        p.Lods = now.Lods;
        p["run.coldStart"] = false;
        string mask = Path.Combine(old.Folder, "maske.png");
        if (File.Exists(mask)) p["seg.method"] = ParameterCatalog.SegMask;
        await RunOne(new GenerationRequest { ImageFile = Path.Combine(old.Folder, old.InputImage), MaskFile = File.Exists(mask) ? mask : null, ObjectName = old.ObjectName, Parameters = p }, 0, 1, cancel);
        App.Info($"Neue LOD-Stufen in {Run!.SecondsTotal:0} Sekunden.");
    });

    private async Task RunOne(GenerationRequest r, int index, int total, CancellationToken cancel)
    {
        string prefix = total > 1 ? $"Modell {index + 1} von {total} · " : "";
        var report = new Progress<GenerationProgress>(g => { Progress = 100 * (index + g.Fraction) / total; ProgressText = prefix + g.Stage + (g.Detail == "" ? "" : " · " + g.Detail); });
        var run = await new TrellisGenerator(App.Options).GenerateAsync(r, report, cancel);
        App.Runs.Insert(0, run);
        Run = run;
    }

    private Task Busy(string text, Func<CancellationToken, Task> work) => App.Try(async () =>
    {
        _cancel = new CancellationTokenSource();
        IsBusy = true; Progress = 0; ProgressText = App.ServerState == "Bereit" ? text : "TRELLIS-Dienst startet (etwa eine halbe Minute) …";
        try { await App.EnsureServerAsync(); ProgressText = text; await work(_cancel.Token); }
        finally { IsBusy = false; ProgressText = ""; Progress = 0; }
    });

    [RelayCommand] private void Cancel() { ProgressText = "Wird abgebrochen …"; _cancel?.Cancel(); }

    /// <summary>Fills the file lists on the expert page from what the backend really finds.</summary>
    public async Task LoadServerChoicesAsync()
    {
        foreach (var (key, files) in await new TrellisGenerator(App.Options).ResolveFilesAsync(Parameters.Set)) { Parameters[key].SetChoices(files); Parameters[key].Refresh(); }
        Parameters.OnChanged();
    }

    // ---- presets ----
    private void LoadPresetNames()
    {
        PresetNames.Clear();
        foreach (var n in Presets.Names) PresetNames.Add(n);
        if (Directory.Exists(App.Options.PresetFolder))
            foreach (var f in Directory.GetFiles(App.Options.PresetFolder, "*.json")) PresetNames.Add(Path.GetFileNameWithoutExtension(f));
    }
    partial void OnPresetChanged(string? value)
    {
        if (value == null) return;
        if (Presets.Names.Contains(value)) { var p = Parameters.Snapshot(); Presets.Apply(value, p); Parameters.Replace(p); }
        else Parameters.Replace(ParameterSet.Load(Path.Combine(App.Options.PresetFolder, value + ".json")));
    }
    [RelayCommand]
    private void SavePreset()
    {
        Directory.CreateDirectory(App.Options.PresetFolder);
        var d = new SaveFileDialog { Title = "Eigene Vorlage speichern", InitialDirectory = App.Options.PresetFolder, Filter = "Vorlage|*.json", FileName = "Meine Vorlage" };
        if (d.ShowDialog() != true) return;
        Parameters.Snapshot().Save(d.FileName);
        LoadPresetNames();
        App.Info("Vorlage gespeichert.");
    }
    [RelayCommand] private void ResetAll() { Preset = "Standard"; Parameters.Replace(new ParameterSet()); }

    // ---- LOD table ----
    [RelayCommand]
    private void AddLod()
    {
        var last = Parameters.Lods.LastOrDefault() ?? new LodSpec { Name = "LOD-1", Triangles = 80000, TextureSize = 4096, NormalMapSize = 4096, AmbientOcclusionSize = 2048 };
        var l = last.Clone();
        l.Name = "LOD" + Parameters.Lods.Count; l.Triangles = Math.Max(12, last.Triangles / 4); l.TextureSize = Math.Max(64, last.TextureSize / 2); l.NormalMapSize = Math.Max(64, last.NormalMapSize / 2);
        l.AmbientOcclusionSize = Math.Max(64, last.AmbientOcclusionSize / 2); l.SwitchDistance = Parameters.Lods.Count == 0 ? 0 : Math.Max(25, last.SwitchDistance * 2);
        Parameters.Lods.Add(l);
    }
    [RelayCommand] private void RemoveLod(LodSpec? l) { if (l != null && Parameters.Lods.Count > 1) Parameters.Lods.Remove(l); }
    [RelayCommand] private void ResetLods() { Parameters.Lods.Clear(); foreach (var l in LodSpec.Defaults()) Parameters.Lods.Add(l); }
    [RelayCommand] private void OpenRunFolder() { if (Run != null) AppState.Open(Run.Folder); }
}
