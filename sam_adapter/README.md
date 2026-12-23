# SAM anbinden (Platzhalter)

SAM liegt bewusst nicht in diesem Repository. Trellis Studio ruft dafür einen Befehl auf, den ihr einmal eintragt.

## In drei Schritten

1. In `sam_adapter.py` die Funktion `maske_erzeugen` ausfüllen (dort steht ein Beispiel für SAM 2).
2. In Trellis Studio unter **Einstellungen > SAM** den Befehl eintragen, zum Beispiel:
   `C:\sam\venv\Scripts\python.exe sam_adapter\sam_adapter.py --image {image} --points {points} --mask {mask}`
3. Als Freisteller **SAM** wählen, im Bild klicken (links = Objekt, rechts = Hintergrund) und **Freisteller prüfen** drücken.

## Was übergeben wird

| Platzhalter | Inhalt |
|---|---|
| `{image}` | Pfad des Eingabebilds |
| `{points}` | JSON-Datei, z. B. `[{"x": 512, "y": 300, "label": 1}]`; `label` 1 = Objekt, 0 = Hintergrund; Pixel des Originalbilds |
| `{mask}` | Hierhin muss die Maske geschrieben werden: PNG in Bildgröße, Weiß = Objekt, Schwarz = Hintergrund |

Der Befehl läuft im Hauptordner des Repositorys. Rückgabewert 0 = in Ordnung. Fehlertexte auf `stderr` zeigt die Oberfläche an.

Wer lieber C# schreibt: `Trellis2.Segmentation.ISegmenter` umsetzen und `TrellisGenerator.Sam` zuweisen.

Solange nichts angebunden ist, schreibt `python sam_adapter\sam_adapter.py --test ...` eine Test-Ellipse. Damit lässt sich der Weg prüfen.
