using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Trellis2.Backend
{
    /// <summary>Samples graphics memory four times a second through nvidia-smi (whole card, including other programs).</summary>
    public sealed class GpuMonitor : IDisposable
    {
        private Process? _p;
        private readonly object _lock = new object();
        public int StartMiB { get; private set; }
        public int PeakMiB { get; private set; }

        public GpuMonitor(int gpu)
        {
            try
            {
                _p = new Process { StartInfo = new ProcessStartInfo("nvidia-smi", $"-i {gpu} --query-gpu=memory.used --format=csv,noheader,nounits -lms 250")
                    { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true } };
                _p.OutputDataReceived += (_, e) =>
                {
                    if (!int.TryParse(e.Data, out int v)) return;
                    lock (_lock) { if (StartMiB == 0) StartMiB = v; PeakMiB = Math.Max(PeakMiB, v); }
                };
                _p.Start();
                _p.BeginOutputReadLine();
            }
            catch (System.ComponentModel.Win32Exception) { _p = null; } // no NVIDIA driver: values stay 0
        }

        public static List<string> ListGpus()
        {
            var list = new List<string>();
            try
            {
                using var p = Process.Start(new ProcessStartInfo("nvidia-smi", "--query-gpu=index,name,memory.total --format=csv,noheader")
                    { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
                foreach (var line in p.StandardOutput.ReadToEnd().Split('\n'))
                    if (line.Trim() != "") list.Add(line.Trim());
            }
            catch (System.ComponentModel.Win32Exception) { }
            return list;
        }

        public void Dispose()
        {
            if (_p == null) return;
            try { if (!_p.HasExited) _p.Kill(); } catch (InvalidOperationException) { }
            _p.Dispose();
            _p = null;
        }
    }
}
