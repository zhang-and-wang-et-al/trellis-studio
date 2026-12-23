using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Trellis2.Backend
{
    /// <summary>One message while a graph runs. Step/StepCount are set for sampling nodes.</summary>
    public sealed class NodeEvent
    {
        public string Node { get; set; } = "";
        public int Step { get; set; }
        public int StepCount { get; set; }
        public DateTime Time { get; set; } = DateTime.UtcNow;
    }

    public sealed class OutputFile
    {
        public string Node { get; set; } = "";
        public string FileName { get; set; } = "";
        public string Subfolder { get; set; } = "";
        public string Type { get; set; } = "output";
    }

    /// <summary>Talks to the backend over HTTP and WebSocket.</summary>
    public sealed class ComfyClient : IDisposable
    {
        private readonly HttpClient _http;
        private readonly Uri _base;

        public ComfyClient(int port)
        {
            _base = new Uri($"http://127.0.0.1:{port}/");
            _http = new HttpClient { BaseAddress = _base, Timeout = TimeSpan.FromMinutes(5) };
        }

        public void Dispose() => _http.Dispose();

        public async Task<bool> IsAliveAsync()
        {
            using var cts = new CancellationTokenSource(2000);
            try { using var r = await _http.GetAsync("system_stats", cts.Token).ConfigureAwait(false); return r.IsSuccessStatusCode; }
            catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException) { return false; }
        }

        public async Task<JsonNode> GetJsonAsync(string path)
        {
            using var r = await _http.GetAsync(path).ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
            return JsonNode.Parse(await r.Content.ReadAsStringAsync().ConfigureAwait(false))!;
        }

        /// <summary>The files the server offers for an input, e.g. ("UNETLoader", "unet_name").</summary>
        public async Task<IReadOnlyList<string>> GetChoicesAsync(string nodeClass, string input)
        {
            var info = (await GetJsonAsync("object_info/" + nodeClass).ConfigureAwait(false))[nodeClass]?["input"]?["required"]?[input] as JsonArray;
            var list = info?[0] as JsonArray ?? (info != null && info.Count > 1 ? info[1]?["options"] as JsonArray : null);
            return list?.Select(x => x!.ToString()).ToArray() ?? Array.Empty<string>();
        }

        public async Task<string> UploadImageAsync(string file, string nameOnServer)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(await File.ReadAllBytesAsync(file).ConfigureAwait(false)), "image", nameOnServer);
            form.Add(new StringContent("true"), "overwrite");
            using var r = await _http.PostAsync("upload/image", form).ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
            return JsonNode.Parse(await r.Content.ReadAsStringAsync().ConfigureAwait(false))!["name"]!.GetValue<string>();
        }

        public Task FreeMemoryAsync() => PostAsync("free", new JsonObject { ["unload_models"] = true, ["free_memory"] = true });
        public Task InterruptAsync() => PostAsync("interrupt", new JsonObject());

        public async Task<byte[]> DownloadAsync(OutputFile f)
        {
            using var r = await _http.GetAsync($"view?filename={Uri.EscapeDataString(f.FileName)}&subfolder={Uri.EscapeDataString(f.Subfolder)}&type={f.Type}").ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
            return await r.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        }

        /// <summary>Runs a graph to the end and returns the files it produced.</summary>
        public async Task<IReadOnlyList<OutputFile>> RunAsync(JsonObject graph, IProgress<NodeEvent>? progress, CancellationToken cancel)
        {
            string client = Guid.NewGuid().ToString("N");
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{_base.Port}/ws?clientId={client}"), cancel).ConfigureAwait(false);

            var body = new JsonObject { ["prompt"] = JsonNode.Parse(graph.ToJsonString()), ["client_id"] = client };
            string id;
            using (var r = await _http.PostAsync("prompt", Content(body), cancel).ConfigureAwait(false))
            {
                string text = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!r.IsSuccessStatusCode) throw new TrellisException(ExplainRejection(text));
                id = JsonNode.Parse(text)!["prompt_id"]!.GetValue<string>();
            }

            // Interrupting the server ends the run there; the loop below then sees the interruption message.
            using var reg = cancel.Register(() => _ = InterruptAsync());
            var buffer = new byte[1 << 16];
            var message = new MemoryStream();
            while (true)
            {
                message.SetLength(0);
                WebSocketReceiveResult part;
                do
                {
                    part = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false);
                    if (part.MessageType == WebSocketMessageType.Close) throw new TrellisException("Der TRELLIS-Dienst wurde während der Berechnung beendet. Siehe Einstellungen > Protokoll.");
                    message.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                if (part.MessageType != WebSocketMessageType.Text) continue;

                var m = JsonNode.Parse(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
                var d = m?["data"] as JsonObject;
                if (d == null || (d["prompt_id"] != null && d["prompt_id"]!.ToString() != id)) continue;
                string type = m!["type"]!.ToString();
                if (type == "executing")
                {
                    if (d["node"] == null) break;
                    progress?.Report(new NodeEvent { Node = d["node"]!.ToString() });
                }
                else if (type == "progress" && d["node"] != null)
                    progress?.Report(new NodeEvent { Node = d["node"]!.ToString(), Step = (int)d["value"]!.GetValue<double>(), StepCount = (int)d["max"]!.GetValue<double>() });
                else if (type == "execution_interrupted") throw new OperationCanceledException();
                else if (type == "execution_error") throw new TrellisException(ExplainError(d));
            }
            cancel.ThrowIfCancellationRequested();

            var files = new List<OutputFile>();
            if ((await GetJsonAsync("history/" + id).ConfigureAwait(false))[id]?["outputs"] is JsonObject outputs)
                foreach (var node in outputs)
                    foreach (var kind in node.Value!.AsObject())
                        if (kind.Value is JsonArray list)
                            foreach (var f in list.OfType<JsonObject>().Where(f => f["filename"] != null))
                                files.Add(new OutputFile { Node = node.Key, FileName = f["filename"]!.ToString(), Subfolder = f["subfolder"]?.ToString() ?? "", Type = f["type"]?.ToString() ?? "output" });
            return files;
        }

        private async Task PostAsync(string path, JsonObject body)
        {
            using var r = await _http.PostAsync(path, Content(body)).ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
        }

        private static StringContent Content(JsonObject body) => new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        private static string ExplainRejection(string text)
        {
            try
            {
                var details = new List<string>();
                if (JsonNode.Parse(text)?["node_errors"] is JsonObject nodes)
                    foreach (var n in nodes)
                        foreach (var e in n.Value?["errors"] as JsonArray ?? new JsonArray())
                            details.Add($"{n.Value!["class_type"]}: {e?["message"]} ({e?["details"]})");
                if (details.Count > 0) return "Der Auftrag wurde abgelehnt:\n" + string.Join("\n", details);
            }
            catch (JsonException) { }
            return "Der Auftrag wurde abgelehnt: " + text;
        }

        private static string ExplainError(JsonObject d)
        {
            string msg = d["exception_message"]?.ToString() ?? "unbekannter Fehler", type = d["exception_type"]?.ToString() ?? "";
            string node = d["node_id"]?.ToString() ?? "";
            if (type.Contains("OutOfMemory") || msg.Contains("out of memory", StringComparison.OrdinalIgnoreCase))
                return $"Der Grafikspeicher reicht nicht (Schritt: {WorkflowBuilder.StageOf(node)}).\n\nDas hilft:\n• Detailstufe der Form senken\n• Feinheit des Zwischennetzes senken\n• andere Programme schließen\n• in den Einstellungen Grafikspeicher reservieren";
            return $"Fehler im Schritt „{WorkflowBuilder.StageOf(node)}“ ({d["node_type"]}):\n{msg.Trim()}";
        }
    }
}
