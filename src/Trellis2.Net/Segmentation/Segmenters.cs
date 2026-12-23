using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Trellis2.Segmentation
{
    /// <summary>A click in the picture. X and Y are pixels of the original image.</summary>
    public sealed class ClickPoint
    {
        public double X { get; set; }
        public double Y { get; set; }
        /// <summary>true = belongs to the object, false = background.</summary>
        public bool IsObject { get; set; } = true;
    }

    /// <summary>Produces a mask file (white = object) for an image.</summary>
    public interface ISegmenter
    {
        Task<string> CreateMaskAsync(string imageFile, IReadOnlyList<ClickPoint> points, string maskFile, CancellationToken cancel);
    }

    /// <summary>
    /// PLACEHOLDER for the SAM installation in the company. Runs any command that writes a mask file.
    /// See sam_adapter/README.md. To call SAM from C# directly, implement <see cref="ISegmenter"/> instead.
    /// </summary>
    public sealed class SamPlaceholder : ISegmenter
    {
        private readonly string _command;
        public SamPlaceholder(string command) => _command = command;

        public async Task<string> CreateMaskAsync(string imageFile, IReadOnlyList<ClickPoint> points, string maskFile, CancellationToken cancel)
        {
            if (string.IsNullOrWhiteSpace(_command))
                throw new TrellisException("SAM ist noch nicht angebunden.\n\nTrage unter Einstellungen > SAM den Befehl eurer SAM-Installation ein (Anleitung: sam_adapter\\README.md) oder wähle einen anderen Freisteller.");
            string pointsFile = Path.ChangeExtension(maskFile, ".punkte.json");
            File.WriteAllText(pointsFile, JsonSerializer.Serialize(points.Select(p => new { x = p.X, y = p.Y, label = p.IsObject ? 1 : 0 })));
            File.Delete(maskFile);
            string cmd = _command.Replace("{image}", $"\"{imageFile}\"").Replace("{points}", $"\"{pointsFile}\"").Replace("{mask}", $"\"{maskFile}\"");

            using var p = new Process { StartInfo = new ProcessStartInfo("cmd.exe", $"/d /s /c \"{cmd}\"")
                { WorkingDirectory = Backend.TrellisOptions.RepoRoot, CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true } };
            p.Start();
            var err = p.StandardError.ReadToEndAsync();
            var std = p.StandardOutput.ReadToEndAsync();
            while (!p.WaitForExit(200))
                if (cancel.IsCancellationRequested) { p.Kill(); cancel.ThrowIfCancellationRequested(); }
            string errors = await err.ConfigureAwait(false);
            await std.ConfigureAwait(false);
            if (p.ExitCode != 0 || !File.Exists(maskFile))
                throw new TrellisException($"SAM hat keine Maske erzeugt (Code {p.ExitCode}).\n{errors.Trim()}");
            return maskFile;
        }
    }
}
