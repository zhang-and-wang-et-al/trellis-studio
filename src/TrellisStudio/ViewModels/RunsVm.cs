using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using Trellis2;
using Trellis2.Export;
using Trellis2.Study;

namespace TrellisStudio.ViewModels;

public sealed partial class LodChoice : ObservableObject { public LodResult Lod { get; init; } = new(); [ObservableProperty] private bool _use = true; }

/// <summary>List of all runs, and the export to Trian3D and Unity.</summary>
public sealed partial class RunsVm : ObservableObject
{
    public AppState App => AppState.Current;
    public ObservableCollection<LodChoice> Lods { get; } = new();
    public Dictionary<string, string> Formats { get; } = new() { ["obj"] = "OBJ (Trian3D, je LOD eine Datei)", ["fbx"] = "FBX (je LOD eine Datei)", ["fbx-unity"] = "FBX für Unity (alle LODs in einer Datei)", ["glb"] = "GLB (je LOD eine Datei)" };
    public Dictionary<string, string> SizeKinds { get; } = new() { ["hoehe"] = "Höhe", ["laenge"] = "Länge (längere Seite am Boden)", ["keine"] = "nicht ändern" };
    [ObservableProperty] private RunRecord? _selected;
    [ObservableProperty] private string _objectName = "";
    [ObservableProperty] private string _format = "obj";
    [ObservableProperty] private string _sizeMeans = "hoehe";
    [ObservableProperty] private double _sizeMeters = 2;
    [ObservableProperty] private bool _zUp = true;
    [ObservableProperty] private bool _pivotAtGround = true;
    [ObservableProperty] private double _rotate;
    [ObservableProperty] private string _targetFolder = "";
    [ObservableProperty] private bool _isBusy;
    public event Action<RunRecord>? ShowRequested;
    public event Action<RunRecord>? SettingsRequested;

    partial void OnSelectedChanged(RunRecord? value)
    {
        Lods.Clear();
        if (value == null) return;
        foreach (var l in value.Lods) Lods.Add(new LodChoice { Lod = l });
        ObjectName = value.ObjectName;
    }

    [RelayCommand] private void ForTrian3D() { Format = "obj"; ZUp = true; PivotAtGround = true; }
    [RelayCommand] private void ForUnity() { Format = "fbx-unity"; ZUp = false; PivotAtGround = true; }
    [RelayCommand] private void ChooseFolder() { var d = new OpenFolderDialog { Title = "Zielordner" }; if (d.ShowDialog() == true) TargetFolder = d.FolderName; }

    [RelayCommand]
    private Task Export() => App.Try(async () =>
    {
        var run = Selected ?? throw new TrellisException("Wähle zuerst einen Lauf aus der Liste.");
        if (SizeMeans != "keine" && SizeMeters <= 0) throw new TrellisException("Die Größe muss größer als null sein.");
        string name = TrellisGenerator.Clean(ObjectName), folder = Path.Combine(TargetFolder.Trim() == "" ? Path.Combine(App.Options.Data, "export") : TargetFolder, name);
        IsBusy = true;
        try
        {
            var files = await ModelExporter.ExportAsync(Lods.Where(l => l.Use).Select(l => (l.Lod.Name, run.PathOf(l.Lod))).ToList(), name, folder,
                new ExportSettings { Format = Format, SizeMeans = SizeMeans, SizeMeters = SizeMeters, ZUp = ZUp, PivotAtGround = PivotAtGround, RotateDegrees = Rotate }, App.Options);
            App.Info($"{files.Count} Datei(en) exportiert nach {folder}");
            AppState.Open(folder);
        }
        finally { IsBusy = false; }
    });

    [RelayCommand] private void Show() { if (Selected != null) ShowRequested?.Invoke(Selected); }
    [RelayCommand] private void UseSettings() { if (Selected != null) SettingsRequested?.Invoke(Selected); }
    [RelayCommand] private void OpenFolder() { if (Selected != null) AppState.Open(Selected.Folder); }
    [RelayCommand] private void Reload() => App.ReloadRuns();
    [RelayCommand]
    private void SaveCsv()
    {
        var d = new SaveFileDialog { Filter = "Tabelle für Excel|*.csv", FileName = $"laeufe_{DateTime.Now:yyyy-MM-dd}.csv" };
        if (d.ShowDialog() != true) return;
        try { RunStore.ExportCsv(App.Runs, d.FileName); App.Info("Tabelle gespeichert: " + d.FileName); }
        catch (IOException e) { App.Error(new TrellisException("Die Datei ist noch in Excel geöffnet. Schließe sie und versuche es noch einmal.", e)); }
    }
    [RelayCommand]
    private void Delete()
    {
        if (Selected is not { } r || MessageBox.Show($"„{r.Id}“ in den Papierkorb legen?", "Lauf löschen", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { FileSystem.DeleteDirectory(r.Folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin); App.Runs.Remove(r); }
        catch (Exception e) when (e is IOException or OperationCanceledException) { App.Error(e); }
    }
}
