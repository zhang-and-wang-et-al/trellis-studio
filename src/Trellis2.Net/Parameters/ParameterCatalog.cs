using System.Collections.Generic;
using System.Linq;

namespace Trellis2.Parameters
{
    /// <summary>
    /// Every setting of the pipeline. The UI is generated from this list: add an entry here and it appears there.
    /// A unit test checks that no input of the workflow is missing.
    /// </summary>
    public static class ParameterCatalog
    {
        public const string SegBiRefNet = "birefnet", SegAlpha = "alpha", SegMask = "maske", SegSam = "sam";

        private static readonly string[] Samplers =
        {
            "euler", "euler_cfg_pp", "euler_ancestral", "euler_ancestral_cfg_pp", "heun", "heunpp2", "exp_heun_2_x0", "exp_heun_2_x0_sde",
            "dpm_2", "dpm_2_ancestral", "lms", "ab3", "dpm_fast", "dpm_adaptive", "dpmpp_2s_ancestral", "dpmpp_2s_ancestral_cfg_pp",
            "dpmpp_sde", "dpmpp_sde_gpu", "dpmpp_2m", "dpmpp_2m_cfg_pp", "dpmpp_2m_sde", "dpmpp_2m_sde_gpu", "dpmpp_2m_sde_heun",
            "dpmpp_2m_sde_heun_gpu", "dpmpp_3m_sde", "dpmpp_3m_sde_gpu", "ddpm", "lcm", "ipndm", "ipndm_v", "deis", "cfgpp_ud10_ab",
            "res_multistep", "res_multistep_cfg_pp", "res_multistep_ancestral", "res_multistep_ancestral_cfg_pp", "gradient_estimation",
            "gradient_estimation_cfg_pp", "er_sde", "seeds_2", "seeds_3", "sa_solver", "sa_solver_pece", "ddim", "uni_pc", "uni_pc_bh2"
        };
        private static readonly string[] Schedulers =
            { "simple", "sgm_uniform", "karras", "exponential", "ddim_uniform", "beta", "normal", "linear_quadratic", "kl_optimal" };

        public static readonly IReadOnlyList<ParameterDefinition> All = Build();
        private static readonly Dictionary<string, ParameterDefinition> ByKey = All.ToDictionary(p => p.Key);

        public static ParameterDefinition Get(string key) => ByKey[key];
        public static ParameterDefinition? Find(string key) => ByKey.TryGetValue(key, out var p) ? p : null;

        private static List<ParameterDefinition> Build()
        {
            var l = new List<ParameterDefinition>();
            const DetailLevel S = DetailLevel.Einfach, A = DetailLevel.Erweitert, X = DetailLevel.Experte;

            ParameterDefinition Add(string key, string group, DetailLevel level, string label, string help, ParameterKind kind, object def, params string[] bind)
            {
                var p = new ParameterDefinition { Key = key, Group = group, Level = level, Label = label, Help = help, Kind = kind, Default = def, Bindings = bind };
                l.Add(p);
                return p;
            }
            ParameterDefinition Int(string key, string g, DetailLevel lv, string label, string help, long def, double min, double max, double step, params string[] bind)
            { var p = Add(key, g, lv, label, help, ParameterKind.Integer, def, bind); p.Min = min; p.Max = max; p.Step = step; return p; }
            ParameterDefinition Num(string key, string g, DetailLevel lv, string label, string help, double def, double min, double max, double step, params string[] bind)
            { var p = Add(key, g, lv, label, help, ParameterKind.Number, def, bind); p.Min = min; p.Max = max; p.Step = step; return p; }
            ParameterDefinition Bool(string key, string g, DetailLevel lv, string label, string help, bool def, params string[] bind)
                => Add(key, g, lv, label, help, ParameterKind.Switch, def, bind);
            ParameterDefinition Pick(string key, string g, DetailLevel lv, string label, string help, string def, string[] choices, params string[] bind)
            { var p = Add(key, g, lv, label, help, ParameterKind.Choice, def, bind); p.Choices = choices; return p; }
            void When(ParameterDefinition p, string key, params string[] values) { p.VisibleWhenKey = key; p.VisibleWhenValues = values; }

            // ---- 1 Bild ----
            const string gImg = "1 · Bild vorbereiten";
            Pick("seg.method", gImg, S, "Freisteller", "Trennt das Objekt vom Hintergrund. TRELLIS.2 braucht ein sauber ausgeschnittenes Objekt.", SegBiRefNet,
                new[] { SegBiRefNet, SegAlpha, SegMask, SegSam }).ChoiceLabels = new Dictionary<string, string>
                {
                    [SegBiRefNet] = "Automatisch (BiRefNet)", [SegAlpha] = "Bild ist schon freigestellt (PNG)",
                    [SegMask] = "Eigene Maske (Schwarz-Weiß-Bild)", [SegSam] = "SAM (im Betrieb anbinden)"
                };
            Num("crop.pad", gImg, A, "Rand um das Objekt", "Freier Platz um das Objekt. 1,0 = kein Rand, 1,1 = 10 % Rand.", 1.1, 1, 2, 0.01, "312.pad_factor");
            Int("crop.grow", gImg, A, "Maske vergrößern / verkleinern", "In Pixeln. Negativ schneidet knapper aus und entfernt helle Säume, positiv lässt mehr stehen.", 0, -32, 32, 1, "312.grow_mask");
            Add("crop.background", gImg, X, "Hintergrundfarbe", "Farbe hinter dem freigestellten Objekt. Das Modell erwartet Schwarz.", ParameterKind.Color, "#000000", "312.background");
            Int("crop.size", gImg, X, "Bildgröße für das Modell", "Kantenlänge des Ausschnitts in Pixeln.", 1024, 64, 4096, 8, "312.width", "312.height");
            When(Int("seg.resolution", gImg, X, "Auflösung des Freistellers", "BiRefNet ist für 1024 trainiert.", 1024, 256, 4096, 32, "192.resolution"), "seg.method", SegBiRefNet);

            // ---- 2 Generieren ----
            const string gGen = "2 · 3D-Modell erzeugen";
            var res = Pick("shape.resolution", gGen, S, "Detailstufe der Form", "Feinheit des 3D-Gitters. Höher zeigt mehr Details, dauert länger und braucht mehr Grafikspeicher.", "1024",
                new[] { "512", "1024", "1152", "1280", "1408", "1536", "1664", "1792", "1920", "2048" });
            res.ChoiceLabels = new Dictionary<string, string> { ["512"] = "512 (schnelle Vorschau)", ["1024"] = "1024 (Standard)", ["1536"] = "1536 (hoch)", ["2048"] = "2048 (maximal)" };
            Int("seed.main", gGen, S, "Zufallszahl (Seed)", "Gleiche Zahl = praktisch gleiches Ergebnis. Eine andere Zahl liefert eine neue Variante vom selben Bild.", 42, 0, 4294967295, 1);
            Int("run.variants", gGen, S, "Anzahl Varianten", "Erzeugt mehrere Modelle mit fortlaufender Zufallszahl, damit du das beste auswählen kannst.", 1, 1, 20, 1);
            Bool("run.coldStart", gGen, A, "Messmodus (Kaltstart)", "Leert vor jedem Lauf den Speicher. Dauert länger, macht Zeitmessungen aber vergleichbar. Für Messreihen der Arbeit einschalten.", false);
            Bool("seed.separate", gGen, X, "Eigene Zufallszahl je Schritt", "Damit lässt sich zum Beispiel die Form behalten und nur die Textur neu würfeln.", false);
            void Seed(string key, string label, long def, string node) => When(Int(key, gGen, X, label, "Gilt nur für diesen Schritt.", def, 0, 4294967295, 1, node), "seed.separate", "True");
            Seed("seed.structure", "Seed Grundform", 56, "3.seed");
            Seed("seed.shape", "Seed Form", 42, "18.seed");
            Seed("seed.refine", "Seed Feinform", 42, "23.seed");
            Seed("seed.texture", "Seed Textur", 43, "12.seed");

            void Stage(string key, string title, string node, long steps, double cfg, string scheduler, string what)
            {
                string g = "3 · " + title;
                Int(key + ".steps", g, A, "Rechenschritte", what + " Mehr Schritte sind genauer, aber langsamer. Über 25 ändert sich meist wenig.", steps, 1, 100, 1, node + ".steps");
                Num(key + ".cfg", g, A, "Bildtreue (CFG)", "Wie streng sich das Modell an das Bild hält. Zu hoch erzeugt Artefakte.", cfg, 0, 30, 0.1, node + ".cfg");
                Pick(key + ".sampler", g, X, "Rechenverfahren (Sampler)", "TRELLIS.2 ist auf euler abgestimmt.", "euler", Samplers, node + ".sampler_name");
                Pick(key + ".scheduler", g, X, "Schrittverteilung (Scheduler)", "Wie die Schritte über den Prozess verteilt werden.", scheduler, Schedulers, node + ".scheduler");
                Num(key + ".denoise", g, X, "Entrauschen", "1,0 = vollständig neu erzeugen. Andere Werte sind nur für Experimente.", 1, 0, 1, 0.01, node + ".denoise");
            }
            Stage("structure", "Schritt A: Grundform", "3", 12, 7.5, "normal", "Legt fest, wo überhaupt Material ist.");
            const string gA = "3 · Schritt A: Grundform";
            Pick("structure.voxel", gA, X, "Gitter der Grundform", "32 ist Standard. 64 hält feine Teile besser fest, braucht aber mehr Speicher.", "32", new[] { "32", "64" }, "119.resolution");
            Num("structure.shift", gA, X, "Zeitverschiebung (Shift)", "Höher legt mehr Gewicht auf die grobe Form.", 5, 0, 100, 0.01, "108.shift");
            Num("structure.rescale", gA, X, "CFG-Dämpfung", "Verhindert Übersteuern bei hoher Bildtreue.", 0.7, 0, 1, 0.01, "125.multiplier");
            Num("structure.cfgEnd", gA, X, "CFG am Ende: Wert", "Bildtreue im letzten Abschnitt.", 1, 0, 100, 0.1, "199.cfg");
            Num("structure.cfgStart", gA, X, "CFG am Ende: ab", "Ab diesem Anteil des Ablaufs gilt der End-Wert.", 0.667, 0, 1, 0.001, "199.start_percent");
            Num("structure.cfgStop", gA, X, "CFG am Ende: bis", "Bis zu diesem Anteil des Ablaufs gilt der End-Wert.", 1, 0, 1, 0.001, "199.end_percent");

            Stage("shape", "Schritt B: Form", "18", 20, 7.5, "normal", "Rechnet die Oberfläche bei 512 aus.");
            const string gB = "3 · Schritt B: Form";
            Num("shape.rescale", gB, X, "CFG-Dämpfung", "Gilt für Form und Feinform.", 0.5, 0, 1, 0.01, "126.multiplier");
            Num("shape.cfgEnd", gB, X, "CFG am Ende: Wert", "Gilt für Form und Feinform.", 1, 0, 100, 0.1, "279.cfg");
            Num("shape.cfgStart", gB, X, "CFG am Ende: ab", "Gilt für Form und Feinform.", 0.769, 0, 1, 0.001, "279.start_percent");
            Num("shape.cfgStop", gB, X, "CFG am Ende: bis", "Gilt für Form und Feinform.", 1, 0, 1, 0.001, "279.end_percent");

            Stage("refine", "Schritt C: Feinform (ab 1024)", "23", 12, 7.5, "simple", "Verfeinert die Oberfläche. Entfällt bei Detailstufe 512.");
            Stage("texture", "Schritt D: Material", "12", 12, 1.0, "normal", "Erzeugt Farbe, Rauheit und Metall.");

            // ---- 4 Netz ----
            const string gMesh = "4 · Netz aufräumen";
            Int("remesh.resolution", gMesh, A, "Feinheit des Zwischennetzes", "Aus diesem dichten Netz entstehen alle LOD-Stufen. 512 sind grob 1 Million Dreiecke.", 768, 32, 2048, 32, "241.resolution");
            Int("remesh.smooth", gMesh, A, "Glättung", "Entfernt Treppenstufen. Hohe Werte runden scharfe Kanten ab. Für Fahrzeuge und Gebäude eher 2 bis 5 probieren.", 20, 0, 20, 1, "241.smooth_iters");
            Num("remesh.dropSmall", gMesh, A, "Kleine lose Teile entfernen", "Teile, die kleiner sind als dieser Anteil des größten Teils, fallen weg. 0 = alles behalten.", 0.01, 0, 0.5, 0.005, "241.drop_small_components");
            Pick("remesh.mode", gMesh, X, "Verfahren", "Wie die Oberfläche geschlossen wird.", "solid", new[] { "solid", "udf", "sdf" }, "241.sign_mode").ChoiceLabels =
                new Dictionary<string, string> { ["solid"] = "solid (geschlossener Körper)", ["udf"] = "udf (robust, auch offene Flächen)", ["sdf"] = "sdf (scharfe Kanten)" };
            When(Num("remesh.fill", gMesh, X, "Löcher schließen", "Niedrig schließt auch große Öffnungen, hoch nur kleine Risse.", 20, 0, 1000, 1, "241.sign_mode.fill"), "remesh.mode", "solid");
            Bool("remesh.qef", gMesh, X, "Scharfe Kanten erhalten (QEF)", "Gut für technische Objekte, unruhig bei organischen Formen.", false, "241.sign_mode.qef");
            When(Bool("remesh.manifold", gMesh, X, "Sauberes Netz erzwingen", "Langsamer, vermeidet mehrfach genutzte Kanten.", false, "241.sign_mode.manifold"), "remesh.mode", "sdf");
            When(Bool("remesh.dropInverted", gMesh, X, "Innere Hülle entfernen", "Entfernt nach innen zeigende geschlossene Teile.", false, "241.sign_mode.drop_inverted_components"), "remesh.mode", "udf");
            When(Bool("remesh.dropEnclosed", gMesh, X, "Eingeschlossene Teile entfernen", "Ausschalten, wenn innere Teile wichtig sind, etwa Sitze.", false, "241.sign_mode.drop_enclosed_components"), "remesh.mode", "udf");
            Num("remesh.band", gMesh, X, "Schließradius", "Breite in Gitterzellen, über die Spalten geschlossen werden.", 1, 0.5, 4, 0.1, "241.band");
            Num("remesh.projectBack", gMesh, X, "An Original heranziehen", "0 = geglättet, 1 = genau auf der erzeugten Oberfläche.", 0, 0, 1, 0.05, "241.project_back");
            Bool("remesh.fixPoles", gMesh, X, "Pole bereinigen", "Fasst störende Dreier-Knoten zusammen.", false, "241.fix_poles");
            Int("remesh.maxVerts", gMesh, X, "Obergrenze Eingangspunkte", "Schutz vor Speicherüberlauf bei riesigen Netzen.", 20000000, 0, 100000000, 100000, "241.precluster_max_verts");

            // ---- 5 LOD allgemein ----
            const string gLod = "5 · LOD-Berechnung";
            Num("normals.crease", gLod, A, "Kantenwinkel", "Ab diesem Winkel bleiben Kanten hart. 180 = alles weich, 30 bis 60 passt für Fahrzeuge und Gebäude.", 180, 0, 180, 1, "238.crease_angle", "260.crease_angle");
            Pick("decimate.mode", gLod, A, "Vereinfachung", "Wie Dreiecke zusammengefasst werden.", "midpoint", new[] { "midpoint", "qem" }, "186.placement_mode").ChoiceLabels =
                new Dictionary<string, string> { ["midpoint"] = "Mittelpunkt (Standard)", ["qem"] = "Kantengenau (QEM)" };
            void Qem(ParameterDefinition p) => When(p, "decimate.mode", "qem");
            Qem(Num("decimate.lineWeight", gLod, X, "Gewicht für Grate", "Höher hält scharfe Grate und Rillen besser. 0 = aus.", 0, 0, 100, 0.1, "186.placement_mode.line_quadric_weight"));
            Qem(Num("decimate.featureWeight", gLod, X, "Gewicht für Kanten", "Höher hält Knickkanten besser. 0 = aus.", 0, 0, 1000, 1, "186.placement_mode.feature_edge_quadric_weight"));
            Qem(Num("decimate.featureAngle", gLod, X, "Kante ab Winkel", "Ab diesem Winkel zählt eine Kante als Knick.", 30, 0, 180, 1, "186.placement_mode.feature_edge_min_dihedral_deg"));
            Qem(Bool("decimate.clamp", gLod, X, "Punkte auf der Kante halten", "Verhindert Ausreißer.", true, "186.placement_mode.clamp_v_to_edge"));
            Bool("uv.matchTexture", gLod, X, "UV-Raster = Texturgröße", "Empfohlen. Ausschalten, um das Raster selbst zu setzen.", true);
            When(Int("uv.resolution", gLod, X, "UV-Raster", "0 = an den Inhalt anpassen.", 4096, 0, 8192, 256, "196.resolution"), "uv.matchTexture", "False");
            Int("uv.padding", gLod, A, "Abstand der UV-Inseln", "In Pixeln. Höher verhindert Farbränder in der Ferne (Mipmaps).", 2, 0, 16, 1, "196.padding");
            Pick("uv.segmenter", gLod, X, "UV-Verfahren", "pec rechnet schnell auf der Grafikkarte, adaptive langsam auf dem Prozessor.", "pec", new[] { "pec", "adaptive" }, "196.segmenter");
            Num("uv.weld", gLod, X, "Punkte verschweißen", "Auf etwa 0,001 erhöhen, wenn die UV in Einzeldreiecke zerfällt.", 0.0002, 0, 1, 0.0001, "196.weld_distance");
            Bool("bake.reference", gLod, X, "Farbe vom Detailmodell holen", "Verhindert Facetten in der Textur bei groben Stufen.", true, "147.reference_mesh");
            Num("bake.cage", gLod, A, "Suchabstand Normal Map", "Bei fehlerhaften Flecken auf groben Stufen erhöhen.", 0.05, 0.001, 0.5, 0.001, "224.cage_distance");
            Bool("bake.ignoreBack", gLod, X, "Rückseiten ignorieren", "Nur ausschalten, wenn Normal Maps Löcher haben.", true, "224.ignore_backfaces");
            Int("ao.samples", gLod, X, "AO: Strahlen", "Mehr Strahlen = weniger Rauschen, langsamer.", 64, 4, 1024, 4, "233.samples");
            Num("ao.distance", gLod, X, "AO: Reichweite", "Kleiner = nur enge Spalten werden dunkel.", 0.71, 0.01, 2, 0.01, "233.max_distance");
            Num("ao.strength", gLod, A, "AO: Stärke", "Stärke der Umgebungsverdeckung. Über 1 dunkler, unter 1 heller.", 1, 0, 2, 0.05, "233.strength");
            Num("ao.bias", gLod, X, "AO: Abstand", "Erhöhen, wenn ebene Flächen dunkle Flecken haben.", 0.01, 0.0001, 0.2, 0.0005, "233.bias");

            // ---- 6 Modelldateien ----
            const string gFiles = "6 · Modelldateien";
            void FileOf(string key, string label, string help, string def, string server, string bind, params string[] more)
            { var p = Pick(key, gFiles, X, label, help, def, new[] { def }, bind); p.ServerChoices = server; p.Preferred = new[] { def }.Concat(more).ToArray(); }
            FileOf("model.main", "TRELLIS.2", "bf16 ist das große Originalmodell. Eine int8-Datei braucht etwa die Hälfte des Speichers.", "trellis_2_bf16.safetensors", "UNETLoader.unet_name", "40.unet_name", "trellis_2_int8_convrot.safetensors");
            Pick("model.dtype", gFiles, X, "Rechengenauigkeit", "default übernimmt die Genauigkeit der Datei.", "default", new[] { "default", "fp8_e4m3fn", "fp8_e4m3fn_fast", "fp8_e5m2" }, "40.weight_dtype");
            FileOf("model.shapeVae", "Form-Decoder", "Wandelt das Ergebnis in ein Netz um.", "trellis_2_shape_vae_bf16.safetensors", "VAELoader.vae_name", "117.vae_name");
            FileOf("model.textureVae", "Material-Decoder", "Wandelt das Ergebnis in Farben um.", "trellis_2_texture_vae_bf16.safetensors", "VAELoader.vae_name", "118.vae_name");
            FileOf("model.dino", "Bildversteher (DINOv3)", "Liest das Eingabebild.", "dino_v3_vit_l.safetensors", "CLIPVisionLoader.clip_name", "15.clip_name", "model.safetensors");
            FileOf("model.birefnet", "Freisteller (BiRefNet)", "Trennt das Objekt vom Hintergrund.", "birefnet.safetensors", "LoadBackgroundRemovalModel.bg_removal_name", "193.bg_removal_name");
            return l;
        }
    }

    /// <summary>Ready-made starting points for the simple view.</summary>
    public static class Presets
    {
        public static readonly string[] Names = { "Schnelle Vorschau", "Standard", "Hohe Qualität", "Technisches Objekt (Fahrzeug, Gebäude)" };

        public static void Apply(string name, ParameterSet set)
        {
            var lods = set.Lods;
            foreach (var p in ParameterCatalog.All)
                if (!p.Key.StartsWith("model.") && !p.Key.StartsWith("seg.") && p.Key != "seed.main") set[p.Key] = p.Default;
            set.Lods = lods;
            switch (name)
            {
                case "Schnelle Vorschau": set["shape.resolution"] = "512"; set["remesh.resolution"] = 512; break;
                case "Hohe Qualität": set["shape.resolution"] = "1536"; set["remesh.resolution"] = 1024; break;
                case "Technisches Objekt (Fahrzeug, Gebäude)":
                    set["remesh.smooth"] = 3; set["normals.crease"] = 45.0; set["decimate.mode"] = "qem"; set["decimate.featureWeight"] = 10.0; break;
            }
        }
    }
}
