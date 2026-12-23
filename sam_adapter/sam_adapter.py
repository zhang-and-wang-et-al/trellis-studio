"""PLATZHALTER fuer SAM. Beschreibung: README.md in diesem Ordner."""
import argparse, json, sys


def maske_erzeugen(image_path, points, mask_path):
    """HIER SAM EINBAUEN. Muss eine PNG-Maske in Bildgroesse nach mask_path schreiben (weiss = Objekt).

    Beispiel fuer SAM 2 (Pfade anpassen):

        import numpy as np, torch
        from PIL import Image
        from sam2.build_sam import build_sam2
        from sam2.sam2_image_predictor import SAM2ImagePredictor
        predictor = SAM2ImagePredictor(build_sam2("configs/sam2.1/sam2.1_hiera_l.yaml", r"C:\\sam\\sam2.1_hiera_large.pt"))
        predictor.set_image(np.array(Image.open(image_path).convert("RGB")))
        masks, scores, _ = predictor.predict(point_coords=np.array([[p["x"], p["y"]] for p in points]),
                                             point_labels=np.array([p["label"] for p in points]))
        Image.fromarray((masks[scores.argmax()] * 255).astype("uint8")).save(mask_path)
    """
    sys.exit("SAM ist noch nicht eingebaut: Funktion maske_erzeugen in sam_adapter/sam_adapter.py ausfuellen.")


def test_maske(image_path, points, mask_path):
    """Ellipse in der Bildmitte, nur um den Ablauf zu pruefen."""
    from PIL import Image, ImageDraw
    w, h = Image.open(image_path).size
    m = Image.new("L", (w, h), 0)
    ImageDraw.Draw(m).ellipse((w * 0.15, h * 0.15, w * 0.85, h * 0.85), fill=255)
    m.save(mask_path)


if __name__ == "__main__":
    a = argparse.ArgumentParser()
    a.add_argument("--image", required=True)
    a.add_argument("--points", required=True)
    a.add_argument("--mask", required=True)
    a.add_argument("--test", action="store_true")
    a = a.parse_args()
    points = json.load(open(a.points, encoding="utf-8"))
    (test_maske if a.test else maske_erzeugen)(a.image, points, a.mask)
