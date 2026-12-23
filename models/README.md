# Modelle

Dieser Ordner wird von `EINRICHTEN.bat` gefüllt. Die Dateien liegen im Zweig `modelle` dieses Repositorys.

| Datei | Aufgabe | Größe |
|---|---|---|
| `diffusion_models/trellis_2_bf16.safetensors` | TRELLIS.2-4B, volle Genauigkeit | 10,3 GB |
| `clip_vision/dino_v3_vit_l.safetensors` | DINOv3, liest das Foto | 1,2 GB |
| `vae/trellis_2_shape_vae_bf16.safetensors` | macht aus Rechenwerten die Form | 1,1 GB |
| `vae/trellis_2_texture_vae_bf16.safetensors` | macht aus Rechenwerten das Material | 1,0 GB |
| `background_removal/birefnet.safetensors` | stellt das Objekt frei | 0,4 GB |

SAM ist absichtlich nicht dabei: [sam_adapter](../sam_adapter/README.md).
