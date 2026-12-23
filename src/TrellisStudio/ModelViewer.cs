using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace TrellisStudio;

public sealed record ViewerModel(string File, string Label, float[]? Matrix = null);
public sealed record ViewDifference(double Wanted, int Px, double Silhouette, double Edge, double Color);

/// <summary>3D view (three.js in WebView2, fully offline). Files must lie inside the data folder.</summary>
public sealed class ModelViewer : ContentControl
{
    private readonly WebView2 _web = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0xe9, 0xec, 0xef) };
    private readonly TaskCompletionSource _ready = new();
    private readonly Dictionary<string, TaskCompletionSource<ViewDifference[]>> _measurements = new();
    private string _data = "";
    private bool _started;
    public event Action<string>? Failed;

    public ModelViewer()
    {
        Content = _web;
        Loaded += async (_, _) =>
        {
            if (_started) return;
            _started = true;
            try { await StartAsync(); }
            catch (Exception e) { Failed?.Invoke("Die 3D-Ansicht konnte nicht starten. Fehlt die Microsoft WebView2-Laufzeit?\n" + e.Message); }
        };
    }

    private async Task StartAsync()
    {
        _data = AppState.Current.Options.Data;
        Directory.CreateDirectory(_data);
        await _web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, Path.Combine(_data, "dienst", "webview")));
        var core = _web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.SetVirtualHostNameToFolderMapping("app.local", Path.Combine(AppContext.BaseDirectory, "web"), CoreWebView2HostResourceAccessKind.Allow);
        core.SetVirtualHostNameToFolderMapping("daten.local", _data, CoreWebView2HostResourceAccessKind.Allow);
        core.WebMessageReceived += (_, a) =>
        {
            var m = JsonNode.Parse(a.WebMessageAsJson)!;
            switch (m["type"]!.ToString())
            {
                case "ready": _ready.TrySetResult(); break;
                case "shown" when !m["ok"]!.GetValue<bool>(): Failed?.Invoke("Das Modell konnte nicht angezeigt werden: " + m["error"]); break;
                case "measured":
                    if (!_measurements.Remove(m["id"]!.ToString(), out var t)) break;
                    if (m["ok"]!.GetValue<bool>()) t.SetResult(m["out"]!.Deserialize<ViewDifference[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!);
                    else t.SetException(new InvalidOperationException(m["error"]!.ToString()));
                    break;
            }
        };
        core.Navigate("https://app.local/viewer.html");
    }

    private JsonNode? Json(ViewerModel? m)
    {
        if (m == null) return null;
        string rel = Path.GetRelativePath(_data, m.File);
        if (rel.StartsWith("..")) throw new InvalidOperationException("Die Datei liegt nicht im Datenordner: " + m.File);
        string url = "https://daten.local/" + string.Join("/", rel.Split('\\', '/').Select(Uri.EscapeDataString));
        return new JsonObject { ["url"] = url, ["label"] = m.Label, ["matrix"] = m.Matrix == null ? null : JsonSerializer.SerializeToNode(m.Matrix) };
    }

    private async Task CallAsync(string script) { await _ready.Task; await _web.CoreWebView2.ExecuteScriptAsync(script); }
    private static string S(JsonNode? n) => n?.ToJsonString() ?? "null";

    public async Task ShowAsync(ViewerModel? a, ViewerModel? b = null, bool keepCamera = false, string message = "")
    { await _ready.Task; await CallAsync($"void api.show({S(Json(a))},{S(Json(b))},{(keepCamera ? "true" : "false")},{JsonSerializer.Serialize(message)})"); }
    public Task SetModeAsync(string mode, bool wire) => CallAsync($"api.setMode('{mode}',{(wire ? "true" : "false")})");
    public Task RotateAsync(bool on) => CallAsync($"api.rotate({(on ? "true" : "false")})");
    /// <summary>PNG of the 3D view, used by the UI test.</summary>
    internal async Task<byte[]> CaptureAsync()
    {
        await _ready.Task;
        using var m = new MemoryStream();
        await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, m);
        return m.ToArray();
    }
    public Task ResetCameraAsync() => CallAsync("api.resetCamera()");

    public async Task<ViewDifference[]> MeasureAsync(ViewerModel a, ViewerModel b, IEnumerable<double> pixels)
    {
        await _ready.Task;
        string id = Guid.NewGuid().ToString("N");
        var t = _measurements[id] = new TaskCompletionSource<ViewDifference[]>();
        await CallAsync($"void api.measure('{id}',{S(Json(a))},{S(Json(b))},{JsonSerializer.Serialize(pixels)})");
        return await t.Task;
    }
}
