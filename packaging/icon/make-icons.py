"""Photo source et icônes : © Micg, tous droits réservés, hors licence MIT (voir LICENSE-ICON.md).

Génère les icônes de PhotoDeepView à partir d'une photo carrée (papillon blanc sur fougères, © Micg).

    python3 packaging/icon/make-icons.py [photo-source]

Grandes tailles (128 px et plus) : cadrage large autour du papillon.
Petites tailles (16 à 64 px) : cadrage serré, sinon le papillon disparaît.
La photo source est packaging/icon/source.png.
Sorties : src/PhotoDeepView.App/Assets/app-icon.ico (Windows, fenêtres), app-icon.png (À propos),
packaging/macos/PhotoDeepView.icns (Mac, coins arrondis et marge façon macOS).
"""
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageEnhance

ROOT = Path(__file__).resolve().parents[2]
SRC = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).with_name("source.png")
CENTER = (690, 700)          # centre du papillon dans la photo 1400 px
# Côté du cadrage (en pixels de la photo 1400 px) selon la taille de l'icône : plus l'icône est petite, plus on serre.
CROPS = [(32, 240), (64, 330), (128, 560), (100000, 900)]

photo = Image.open(SRC).convert("RGB")
scale = photo.width / 1400


def crop(side: int) -> Image.Image:
    cx, cy, half = CENTER[0] * scale, CENTER[1] * scale, side * scale / 2
    return photo.crop((round(cx - half), round(cy - half), round(cx + half), round(cy + half)))


def rounded(img: Image.Image, size: int, radius_ratio: float, margin_ratio: float = 0.0) -> Image.Image:
    """Image carrée aux coins arrondis, avec une marge transparente (grille d'icônes macOS : 824/1024)."""
    inner = round(size * (1 - 2 * margin_ratio))
    tile = img.resize((inner, inner), Image.LANCZOS).convert("RGBA")
    mask = Image.new("L", (inner * 4, inner * 4), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, inner * 4 - 1, inner * 4 - 1), radius=round(inner * 4 * radius_ratio), fill=255)
    tile.putalpha(mask.resize((inner, inner), Image.LANCZOS))
    out = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    off = (size - inner) // 2
    out.paste(tile, (off, off), tile)
    return out


def framing(size: int) -> Image.Image:
    side = next(c for limit, c in CROPS if size <= limit)
    img = crop(side)
    # Petites tailles : un peu plus de lumière sur les fougères pour que l'icône ne soit pas une tache noire.
    return ImageEnhance.Brightness(img).enhance(1.25) if size <= 64 else img


def windows(size: int) -> Image.Image:
    return rounded(framing(size), size, 0.18)


def mac(size: int) -> Image.Image:
    # La taille utile d'une icône macOS est 82 % du carré : on cadre pour cette taille utile.
    return rounded(framing(round(size * 0.82)), size, 0.225, margin_ratio=0.0977)


assets = ROOT / "src/PhotoDeepView.App/Assets"
ico_sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
big = windows(256)
big.save(assets / "app-icon.ico", sizes=[(s, s) for s in ico_sizes],
         append_images=[windows(s) for s in ico_sizes if s != 256])
windows(512).save(assets / "app-icon.png")

icns = mac(1024)
icns.save(ROOT / "packaging/macos/PhotoDeepView.icns",
          append_images=[mac(s) for s in (16, 32, 64, 128, 256, 512)])
print("icônes écrites")
