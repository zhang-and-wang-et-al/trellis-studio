using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Trellis2.Parameters;

namespace Trellis2.Backend
{
    /// <summary>Where things are on this PC and how the backend is started. Stored in data/einstellungen.json.</summary>
    public sealed class TrellisOptions
    {
        /// <summary>Folder that contains python_embeded and ComfyUI. Empty = runtime\ComfyUI_windows_portable in the repo.</summary>
        public string RuntimeFolder { get; set; } = "";
        /// <summary>Folder with diffusion_models, vae, clip_vision, background_removal. Empty = models in the repo.</summary>
        public string ModelsFolder { get; set; } = "";
        /// <summary>Optional second folder for the DINOv3 file.</summary>
        public string DinoFolder { get; set; } = "";
        public string DataFolder { get; set; } = "";
        public string BlenderExe { get; set; } = "";
        public int Port { get; set; } = 8190;
        /// <summary>GPU number as shown by nvidia-smi.</summary>
        public int Gpu { get; set; }
        /// <summary>auto, highvram, lowvram, novram or cpu.</summary>
        public string VramMode { get; set; } = "auto";
        public double ReserveVramGb { get; set; }
        public bool Deterministic { get; set; }
        public string ExtraArguments { get; set; } = "";
        /// <summary>Command for SAM. Placeholders: {image} {points} {mask}.</summary>
        public string SamCommand { get; set; } = "";
        public bool StartServerWithApp { get; set; } = true;
        // Camera of the simulation, used to turn a distance into pixels.
        public double CameraFov { get; set; } = 60;
        public int ScreenHeight { get; set; } = 1080;

        public static string RepoRoot { get; } = FindRepoRoot();

        public string Runtime => Or(RuntimeFolder, Path.Combine(RepoRoot, "runtime", "ComfyUI_windows_portable"));
        public string Models => Or(ModelsFolder, Path.Combine(RepoRoot, "models"));
        public string Data => Or(DataFolder, Path.Combine(RepoRoot, "data"));
        public string Runs => Path.Combine(Data, "laeufe");
        public string PresetFolder => Path.Combine(Data, "vorlagen");
        public string Blender => Or(BlenderExe, FindBlender());

        private static string Or(string a, string b) => string.IsNullOrWhiteSpace(a) ? b : a.Trim();
        private static string SettingsFile => Path.Combine(RepoRoot, "data", "einstellungen.json");

        public static TrellisOptions Load()
        {
            try { if (File.Exists(SettingsFile)) return JsonSerializer.Deserialize<TrellisOptions>(File.ReadAllText(SettingsFile)) ?? new TrellisOptions(); }
            catch (JsonException) { File.Copy(SettingsFile, SettingsFile + ".defekt", true); }
            return new TrellisOptions();
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, ParameterSet.Json));
        }

        private static string FindRepoRoot()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "trellis-studio.root"))) return d.FullName;
            return AppContext.BaseDirectory;
        }

        private static string FindBlender()
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Blender Foundation");
            if (!Directory.Exists(root)) return "";
            return Directory.GetDirectories(root).OrderByDescending(d => d).Select(d => Path.Combine(d, "blender.exe")).FirstOrDefault(File.Exists) ?? "";
        }
    }
}
