# Anleitung für Trellis Studio

## Das erste Modell

1. **START.bat** öffnen und warten, bis oben rechts der Punkt grün ist (etwa eine halbe Minute).
2. Ein Foto in das Fenster ziehen.
3. **Freisteller prüfen** drücken. Nur was jetzt zu sehen ist, wird zu 3D.
4. **3D-Modell erzeugen** drücken und ein bis zwei Minuten warten.
5. Rechts mit der Maus drehen, mit dem Mausrad zoomen und oben zwischen den LOD-Stufen wechseln.

**Gute Fotos:** ein einzelnes Objekt, ganz im Bild, schräg von vorn, gleichmäßiges Licht, nichts davor.

## Seite „Erzeugen“

- **Vorlage** stellt alles auf einmal ein. „Technisches Objekt“ hält Kanten schärfer.
- **Einfach / Erweitert / Experte** bestimmt nur, wie viele Einstellungen du siehst. Verstellte Werte gelten weiter und sind mit „geändert“ markiert.
- **Suchen** findet jede Einstellung, auch die ausgeblendeten. Mit der Maus darüber stehen Standardwert und Bereich.
- **zurücksetzen** neben einer Einstellung holt den Standardwert zurück, **Alles auf Standard** alle.
- **Speichern** legt deine Einstellungen als eigene Vorlage ab.
- **Alle Bilder** arbeitet alle geladenen Bilder nacheinander ab. „Anzahl Varianten“ macht mehrere Versuche je Bild.

**LOD-Tabelle:** Zeilen hinzufügen, entfernen und jeden Wert ändern (Doppelklick auf die Zahl). **Nur LODs neu berechnen** behält das Modell und rechnet nur die Stufen neu. Das dauert Sekunden, solange der Dienst das Modell noch im Speicher hat.

**Ansichten:** „Nur Form“ blendet die Textur aus, so sieht man Beulen. „Facetten“ mit Haken bei „Dreiecke“ zeigt das Netz.

## Freisteller

| Auswahl | Wann |
|---|---|
| Automatisch (BiRefNet) | fast immer |
| PNG mit durchsichtigem Hintergrund | wenn du schon freigestellt hast |
| Eigene Maske | Schwarz-Weiß-Bild, Weiß = Objekt |
| SAM | wenn mehrere Objekte im Bild sind. Muss erst angebunden werden: [sam_adapter](../sam_adapter/README.md) |

## Seite „Vergleichen“

1. **Handmodell laden** (FBX, OBJ, BLEND, GLB, STL). Außer bei GLB muss Blender installiert sein.
2. Links A (Referenz) und rechts B wählen.
3. Die echte Höhe des Objekts eintragen, sonst stimmen die Entfernungen nicht.
4. **Vergleichen und speichern**. Handmodelle werden automatisch gedreht, verschoben und skaliert. Kurz ansehen, ob sie richtig übereinander liegen. Bei sehr symmetrischen Objekten kann das danebengehen.

Alle Ergebnisse landen in `data\studie\vergleiche.csv`.

## Seite „Studie“

- **Arbeitszeit messen:** Objekt, Methode und Arbeitsschritt wählen, Start, in Pausen anhalten, am Ende speichern.
- **Blindbewertung:** Paare auf der Seite „Vergleichen“ hinzufügen, Kürzel eintragen (P01, P02 …) und die Person allein bewerten lassen. Seite und Reihenfolge sind zufällig.

Für Zeitmessungen der Rechenzeit den **Messmodus** einschalten (Erweitert). Sonst ist ein zweiter Lauf schneller, weil noch etwas im Speicher liegt.

## Seite „Läufe und Export“

- Hier steht jeder Lauf mit allen Einstellungen. **Einstellungen übernehmen** stellt alles wieder so ein wie damals.
- **Voreinstellung Trian3D:** OBJ, Z nach oben, Nullpunkt am Boden. Je LOD eine Datei. In Trian3D einer Geometriegruppe hinzufügen.
- **Voreinstellung Unity:** eine FBX-Datei mit `_LOD0`, `_LOD1` … Unity legt daraus selbst eine LOD Group an. Rauheit, Metall und AO liegen als eigene PNG daneben und müssen im Material zugewiesen werden. Unity erwartet Glätte, also umgekehrte Rauheit.
- **Echte Größe** immer eintragen. TRELLIS.2 kennt keinen Maßstab.

## Wenn etwas nicht geht

| Problem | Lösung |
|---|---|
| Punkt oben rechts ist rot | Einstellungen > „Ist alles da?“ und Protokoll ansehen, dann „Dienst neu starten“ |
| Grafikspeicher reicht nicht | andere Programme schließen, Detailstufe 512 oder 1024, Speicherverhalten „Wenig Speicher“ |
| Modell ist flach oder zerrissen | Freisteller prüfen, anderes Foto, andere Zufallszahl |
| Rückseite sieht falsch aus | normal, sie ist geraten. Varianten erzeugen oder in Blender nacharbeiten |
| Kanten wirken weich | Vorlage „Technisches Objekt“ |
| FBX-Export geht nicht | Blender installieren oder unter Einstellungen den Pfad wählen |

## Für Entwickler: die Bibliothek

```csharp
var options = TrellisOptions.Load();
using var server = new ComfyServer(options);
await server.StartAsync();

var p = new ParameterSet();
p["shape.resolution"] = "1024";
p.Lods[1].Triangles = 3000;

var run = await new TrellisGenerator(options).GenerateAsync(
    new GenerationRequest { ImageFile = "auto.png", Parameters = p });
Console.WriteLine(run.PathOf(run.Lods[0]));
```

`Trellis2.Net` ist netstandard2.1 und läuft in WPF, Konsole und Unity. `Trellis2.Cli --parameter` listet alle Einstellungen auf. Eine neue Einstellung kommt an genau einer Stelle dazu: `src/Trellis2.Net/Parameters/ParameterCatalog.cs`. Die Oberfläche zeigt sie dann von selbst.

Tests: `dotnet test tests/Trellis2.Net.Tests` (ohne Grafikkarte) und `tests/UiSmokeTest` (bedient das echte Programm).
