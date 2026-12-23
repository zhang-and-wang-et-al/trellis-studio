using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Trellis2.Backend;

namespace TrellisStudio.ViewModels;

public sealed record CheckRow(bool Ok, string Text, bool Optional = false) { public string Mark => Ok ? "✔" : Optional ? "–" : "✖"; }
public sealed record GpuItem(int Index, string Name);

public sealed partial class SettingsVm : ObservableObject
{
    public AppState App => AppState.Current;
    public TrellisOptions O => App.Options;
    public ObservableCollection<CheckRow> Checks { get; } = new();
    public List<GpuItem> Gpus { get; }
    public Dictionary<string, string> VramModes { get; } = new()
    { ["auto"] = "Automatisch (empfohlen)", ["highvram"] = "Modelle im Grafikspeicher lassen (schneller, ab 24 GB)", ["lowvram"] = "Wenig Speicher", ["novram"] = "Sehr wenig Speicher (langsam)", ["cpu"] = "Ohne Grafikkarte (extrem langsam)" };

    public SettingsVm()
    {
        Gpus = GpuMonitor.ListGpus().Select(l => l.Split(',', 2)).Where(p => p.Length == 2 && int.TryParse(p[0], out _)).Select(p => new GpuItem(int.Parse(p[0]), $"{p[0]}: {p[1].Trim()}")).ToList();
        Check();
    }

    [RelayCommand]
    private void Check()
    {
        Checks.Clear();
        var missing = ComfyServer.CheckSetup(O);
        foreach (var m in missing) Checks.Add(new CheckRow(false, m));
        if (missing.Count == 0) Checks.Add(new CheckRow(true, "Laufzeitumgebung und alle Modelle gefunden"));
        Checks.Add(new CheckRow(Gpus.Count > 0, Gpus.Count > 0 ? "NVIDIA-Grafikkarte gefunden" : "Keine NVIDIA-Grafikkarte gefunden"));
        Checks.Add(new CheckRow(File.Exists(O.Blender), File.Exists(O.Blender) ? "Blender gefunden: " + O.Blender : "Blender fehlt (nur für FBX-Export und zum Laden von FBX, BLEND, OBJ nötig)", true));
        Checks.Add(new CheckRow(O.SamCommand.Trim() != "", O.SamCommand.Trim() != "" ? "SAM-Befehl eingetragen" : "SAM nicht angebunden (freiwillig)", true));
    }

    [RelayCommand] private void Save() { O.Save(); Check(); OnPropertyChanged(nameof(O)); App.Info(App.Server.OwnsProcess ? "Gespeichert. Änderungen an Dienst und Pfaden gelten nach „Neu starten“." : "Gespeichert."); }
    [RelayCommand] private Task Restart() => App.Try(async () => { O.Save(); App.StopServer(); await App.EnsureServerAsync(); App.Info("Der TRELLIS-Dienst läuft."); });
    [RelayCommand] private void Stop() => App.StopServer();

    [RelayCommand]
    private void Browse(string what)
    {
        if (what == "Blender") { var f = new OpenFileDialog { Filter = "blender.exe|blender.exe" }; if (f.ShowDialog() == true) O.BlenderExe = f.FileName; }
        else
        {
            var d = new OpenFolderDialog(); if (d.ShowDialog() != true) return;
            switch (what) { case "Runtime": O.RuntimeFolder = d.FolderName; break; case "Models": O.ModelsFolder = d.FolderName; break; case "Dino": O.DinoFolder = d.FolderName; break; case "Data": O.DataFolder = d.FolderName; break; }
        }
        OnPropertyChanged(nameof(O));
    }
}
