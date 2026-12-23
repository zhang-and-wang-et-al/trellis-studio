using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Trellis2.Backend;
using Trellis2.Parameters;

namespace TrellisStudio;

public partial class MainWindow : Window
{
    private readonly AppState _app = AppState.Current;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _app;
        _app.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.MessageIsError)) PaintBar();
            if (e.PropertyName == nameof(AppState.ServerState) && _app.ServerState == "Bereit") _ = _app.Try(Generate.Vm.LoadServerChoicesAsync);
        };
        PaintBar();
        RunsPage.Vm.ShowRequested += r => { Generate.Vm.Run = r; _app.Tab = 0; };
        RunsPage.Vm.SettingsRequested += r => { Generate.Vm.Parameters.Replace(ParameterSet.FromJson(r.Settings!)); _app.Tab = 0; _app.Info("Einstellungen aus dem Lauf übernommen."); };
        Loaded += async (_, _) =>
        {
            if (ComfyServer.CheckSetup(_app.Options).Count > 0) { _app.Tab = 4; _app.Error(new Trellis2.TrellisException("Es fehlen noch Dateien. Starte EINRICHTEN.bat im Hauptordner oder passe unten die Pfade an.")); }
            else if (_app.Options.StartServerWithApp) await _app.Try(_app.EnsureServerAsync);
        };
    }

    private void PaintBar()
    {
        MessageBar.Background = new SolidColorBrush(_app.MessageIsError ? Color.FromRgb(0xFF, 0xF1, 0xF0) : Color.FromRgb(0xEA, 0xF6, 0xEE));
        MessageBar.BorderBrush = new SolidColorBrush(_app.MessageIsError ? Color.FromRgb(0xE5, 0xA3, 0x9B) : Color.FromRgb(0xA5, 0xD3, 0xB5));
    }
    private void CloseMessage(object s, RoutedEventArgs e) => _app.Message = "";

    protected override void OnClosing(CancelEventArgs e)
    {
        if (Generate.Vm.IsBusy && MessageBox.Show("Es läuft noch eine Berechnung. Trotzdem beenden?", "Trellis Studio", MessageBoxButton.YesNo) != MessageBoxResult.Yes) e.Cancel = true;
        else _app.Server.Stop();
        base.OnClosing(e);
    }
}
