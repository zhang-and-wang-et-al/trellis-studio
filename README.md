# Trellis Studio

Aus einem Foto wird ein texturiertes 3D-Modell in mehreren LOD-Stufen, und zwar lokal auf dem eigenen Rechner mit **TRELLIS.2-4B**. Dazu Werkzeuge, um generierte und von Hand gebaute Modelle fair zu vergleichen.

![Seite Erzeugen](docs/bilder/erzeugen.png)

## Einrichten

**Voraussetzungen:** Windows 10/11 (64 Bit), NVIDIA-Grafikkarte mit mindestens 12 GB, 40 GB freier Platz auf einer SSD, [Git](https://git-scm.com/download/win). Für FBX zusätzlich [Blender](https://www.blender.org/download/). .NET und Python werden nicht gebraucht.

```
git clone --single-branch https://github.com/zhang-and-wang-et-al/trellis-studio.git
```

Danach im Ordner:

1. **EINRICHTEN.bat** starten. Lädt etwa 15 GB: Modelle, Laufzeitumgebung und Programm. Bei einer 300-Mbit-Leitung dauerte das 24 Minuten. Darf unterbrochen und neu gestartet werden.
2. **START.bat** starten.

`--single-branch` ist wichtig, sonst lädt Git die 15 GB doppelt. Der Download als ZIP funktioniert nicht. Rechner ohne Internet: den fertig eingerichteten Ordner komplett kopieren.

Windows warnt beim ersten Start eventuell, weil das Programm nicht signiert ist („Weitere Informationen“ > „Trotzdem ausführen“).

## Dokumente

| | |
|---|---|
| [Anleitung](docs/3_Anleitung.md) | Bedienung und Hilfe bei Problemen |
| [Lizenzen](docs/4_Lizenzen.md) | **vor dem Einsatz im Betrieb lesen (DINOv3)** |
| [SAM anbinden](sam_adapter/README.md) | Platzhalter, SAM ist nicht enthalten |

## Was drin ist

```
Foto ─> Freisteller ─> TRELLIS.2 (Grundform, Form, Feinform, Material) ─> LOD0..n ─> GLB ─> OBJ / FBX
        BiRefNet, PNG,                                                    je Stufe eigene Dreiecke,
        Maske oder SAM                                                    Textur, Normal Map, AO
```

| Ordner | Inhalt |
|---|---|
| `src/Trellis2.Net` | C#-Bibliothek (netstandard2.1): Erzeugen, Messen, Ausrichten, Exportieren |
| `src/TrellisStudio` | Oberfläche (WPF) |
| `src/Trellis2.Cli` | Kommandozeile für Serien |
| `tests` | Einheitentests und ein Test, der das echte Programm bedient |
| `tools`, `sam_adapter`, `setup` | Blender-Brücke, SAM-Platzhalter, Einrichtung |
| Zweig `modelle` | alle Modelle und die Laufzeitumgebung in 90-MB-Teilen |

TRELLIS.2 selbst ist Python. Die Bibliothek startet dafür unsichtbar ein mitgeliefertes ComfyUI und steuert es.

## Gemessen

RTX 4070 (12 GB), ein Testobjekt, je ein Lauf, 4 LOD-Stufen:

| Detailstufe | Dauer | Grafikspeicher (Spitze, gesamte Karte) |
|---|---|---|
| 512 | 40 s | 10,2 GB |
| 1024 | 89 s | 11,3 GB |
| 1536 | 156 s | 11,3 GB |

Auf anderen Karten noch nicht gemessen.
