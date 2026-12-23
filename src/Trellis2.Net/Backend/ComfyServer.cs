using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Trellis2.Backend
{
    /// <summary>Starts and stops the hidden Python backend.</summary>
    public sealed class ComfyServer : IDisposable
    {
        private readonly TrellisOptions _o;
        private Process? _process;
        private readonly Queue<string> _tail = new Queue<string>();

        public ComfyServer(TrellisOptions options) => _o = options;

        public event Action<string>? LogLine;
        /// <summary>True if this object started the process. An already running server is used but never stopped.</summary>
        public bool OwnsProcess => _process is { HasExited: false };

        /// <summary>Everything that is missing for a start, in plain words. Empty = ready.</summary>
        public static List<string> CheckSetup(TrellisOptions o)
        {
            var missing = new List<string>();
            if (!File.Exists(Path.Combine(o.Runtime, "python_embeded", "python.exe"))) missing.Add($"Laufzeitumgebung fehlt: {o.Runtime}");
            void Weight(string what, string folder, params string[] names)
            {
                var folders = new[] { Path.Combine(o.Models, folder) }.Concat(folder == "clip_vision" && o.DinoFolder != "" ? new[] { o.DinoFolder } : Array.Empty<string>());
                if (!folders.Any(f => names.Any(n => File.Exists(Path.Combine(f, n))))) missing.Add($"{what} fehlt: {Path.Combine(o.Models, folder, names[0])}");
            }
            Weight("TRELLIS.2", "diffusion_models", "trellis_2_bf16.safetensors", "trellis_2_int8_convrot.safetensors");
            Weight("Form-Decoder", "vae", "trellis_2_shape_vae_bf16.safetensors");
            Weight("Material-Decoder", "vae", "trellis_2_texture_vae_bf16.safetensors");
            Weight("DINOv3", "clip_vision", "dino_v3_vit_l.safetensors", "model.safetensors");
            Weight("BiRefNet", "background_removal", "birefnet.safetensors");
            return missing;
        }

        public string BuildArguments(string modelPathsFile)
        {
            var a = new List<string>
            {
                "-s", "ComfyUI\\main.py", "--windows-standalone-build", "--listen", "127.0.0.1", "--port", _o.Port.ToString(), "--disable-auto-launch",
                "--extra-model-paths-config", Quote(modelPathsFile),
                "--output-directory", Quote(Dir("ausgabe")), "--input-directory", Quote(Dir("eingabe")), "--temp-directory", Quote(Dir("temp")),
            };
            if (_o.VramMode != "cpu") { a.Add("--cuda-device"); a.Add(_o.Gpu.ToString()); }
            if (_o.VramMode != "auto") a.Add("--" + _o.VramMode);
            if (_o.ReserveVramGb > 0) { a.Add("--reserve-vram"); a.Add(_o.ReserveVramGb.ToString(CultureInfo.InvariantCulture)); }
            if (_o.Deterministic) a.Add("--deterministic");
            if (_o.ExtraArguments.Trim() != "") a.Add(_o.ExtraArguments.Trim());
            return string.Join(" ", a);
        }

        public async Task StartAsync(CancellationToken cancel = default)
        {
            using var client = new ComfyClient(_o.Port);
            if (await client.IsAliveAsync().ConfigureAwait(false)) { Log("Dienst läuft bereits und wird mitbenutzt."); return; }
            var missing = CheckSetup(_o);
            if (missing.Count > 0) throw new TrellisException("Die Einrichtung ist unvollständig:\n• " + string.Join("\n• ", missing) + "\n\nStarte EINRICHTEN.bat oder passe die Pfade in den Einstellungen an.");

            string paths = Path.Combine(Dir(""), "modellpfade.yaml");
            File.WriteAllText(paths, ModelPathsYaml());
            var info = new ProcessStartInfo(Path.Combine(_o.Runtime, "python_embeded", "python.exe"), BuildArguments(paths))
            {
                WorkingDirectory = _o.Runtime, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            info.EnvironmentVariables["PYTORCH_CUDA_ALLOC_CONF"] = "expandable_segments:True";
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            info.EnvironmentVariables["CUDA_DEVICE_ORDER"] = "PCI_BUS_ID"; // same numbering as nvidia-smi
            _process = new Process { StartInfo = info };
            _process.OutputDataReceived += (_, e) => { if (e.Data != null) Log(e.Data); };
            _process.ErrorDataReceived += (_, e) => { if (e.Data != null) Log(e.Data); };
            _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            var limit = DateTime.UtcNow.AddMinutes(4);
            while (!await client.IsAliveAsync().ConfigureAwait(false))
            {
                cancel.ThrowIfCancellationRequested();
                if (_process.HasExited) throw new TrellisException("Der TRELLIS-Dienst ist beim Start abgebrochen:\n" + Tail());
                if (DateTime.UtcNow > limit) { Stop(); throw new TrellisException("Der TRELLIS-Dienst antwortet nach 4 Minuten nicht:\n" + Tail()); }
                await Task.Delay(700, cancel).ConfigureAwait(false);
            }
            Log("Dienst bereit.");
        }

        public void Stop()
        {
            if (_process is { HasExited: false })
            {
                // /T also ends child processes, which Process.Kill() in netstandard2.1 cannot do.
                using var k = Process.Start(new ProcessStartInfo("taskkill", $"/PID {_process.Id} /T /F") { CreateNoWindow = true, UseShellExecute = false });
                k?.WaitForExit(5000);
            }
            _process?.Dispose();
            _process = null;
        }

        public void Dispose() => Stop();

        private string ModelPathsYaml()
        {
            string P(string s) => "'" + s.Replace('\\', '/').Replace("'", "''") + "'";
            var y = new StringBuilder("trellis_studio:\n");
            y.Append($"    base_path: {P(_o.Models)}\n    is_default: true\n    diffusion_models: diffusion_models/\n    vae: vae/\n    clip_vision: clip_vision/\n    background_removal: background_removal/\n");
            if (_o.DinoFolder != "") y.Append($"trellis_studio_dino:\n    base_path: {P(_o.DinoFolder)}\n    clip_vision: .\n");
            return y.ToString();
        }

        private string Dir(string name) { var d = Path.Combine(_o.Data, "dienst", name); Directory.CreateDirectory(d); return d.TrimEnd('\\'); }
        private static string Quote(string s) => "\"" + s + "\"";
        private string Tail() { lock (_tail) return string.Join("\n", _tail); }
        private void Log(string line)
        {
            lock (_tail) { _tail.Enqueue(line); while (_tail.Count > 25) _tail.Dequeue(); }
            LogLine?.Invoke(line);
        }
    }
}
