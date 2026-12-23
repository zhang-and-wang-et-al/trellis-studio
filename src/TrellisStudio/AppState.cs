using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using Trellis2;
using Trellis2.Backend;
using Trellis2.Study;

namespace TrellisStudio;

/// <summary>What all pages share: settings, the backend, the list of runs, and the message bar.</summary>
public sealed partial class AppState : ObservableObject
{
    public static AppState Current { get; } = new();

    public TrellisOptions Options { get; } = TrellisOptions.Load();
    public ComfyServer Server { get; }
    public ObservableCollection<RunRecord> Runs { get; } = new();
    public ObservableCollection<string> Log { get; } = new();

    [ObservableProperty] private string _serverState = "Aus";       // Aus, Startet, Bereit, Fehler
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _messageIsError;
    [ObservableProperty] private int _tab;
    private Task? _starting;

    private AppState()
    {
        Server = new ComfyServer(Options);
        Server.LogLine += l => Application.Current?.Dispatcher.BeginInvoke(() => { Log.Add(System.Text.RegularExpressions.Regex.Replace(l, @"\x1b\[[0-9;]*m", "")); while (Log.Count > 600) Log.RemoveAt(0); });
        ReloadRuns();
    }

    public void ReloadRuns() { Runs.Clear(); foreach (var r in RunStore.LoadAll(Options.Runs)) Runs.Add(r); }

    public void Info(string text) { MessageIsError = false; Message = text; }
    public void Error(Exception e)
    {
        MessageIsError = true;
        Message = e is TrellisException ? e.Message : $"{e.GetType().Name}: {e.Message}";
        if (e is not TrellisException) Log.Add(e.ToString());
    }

    /// <summary>Starts the backend if needed; parallel callers wait for the same start.</summary>
    public Task EnsureServerAsync()
    {
        if (_starting is { IsCompleted: false }) return _starting;
        return _starting = StartAsync();
        async Task StartAsync()
        {
            using var c = new ComfyClient(Options.Port);
            if (await c.IsAliveAsync()) { ServerState = "Bereit"; return; }
            ServerState = "Startet";
            try { await Server.StartAsync(); ServerState = "Bereit"; }
            catch { ServerState = "Fehler"; throw; }
        }
    }

    public void StopServer() { Server.Stop(); ServerState = "Aus"; }

    /// <summary>Runs an action of a button and shows errors in the message bar.</summary>
    public async Task Try(Func<Task> action)
    {
        try { Message = ""; await action(); }
        catch (OperationCanceledException) { Info("Abgebrochen."); }
        catch (Exception e) { Error(e); }
    }

    public static void Open(string path)
    {
        if (Directory.Exists(path) || File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
