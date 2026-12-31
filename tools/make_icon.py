"""Rebuild the Windows icon ladder from the transparent 1024 px master.

Maintainer-only helper; building or running the application does not need Pillow.
Usage: python tools/make_icon.py. Requires Pillow 10+ (tested with Pillow 12.3).
"""
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parents[1] / "assets"
SIZES = [(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)]


def main() -> None:
    master = Image.open(ROOT / "app-icon-1024.png").convert("RGBA")
    if master.size != (1024, 1024):
        raise SystemExit("expected a 1024x1024 RGBA master")
    frames = {size: master.resize(size, Image.Resampling.LANCZOS) for size in SIZES}
    frames[(256, 256)].save(
        ROOT / "app.ico",
        format="ICO",
        sizes=SIZES,
        bitmap_format="png",
        append_images=[frames[size] for size in SIZES[:-1]],
    )
    frames[(256, 256)].save(ROOT / "app-icon-256.png", optimize=True)
    print("Wrote", ROOT / "app.ico", "and", ROOT / "app-icon-256.png")


if __name__ == "__main__":
    main()
