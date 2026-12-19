"""Render the flat brand and direct-mode icon. Requires Pillow and PyMuPDF."""
from pathlib import Path
import pymupdf
from PIL import Image, ImageDraw

assets = Path(__file__).resolve().parents[1] / "assets"
root = assets / "icons"
sizes = [(s, s) for s in (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)]
with pymupdf.open(root / "controller.svg") as doc:
    pix = doc[0].get_pixmap(alpha=True)
    brand = Image.frombytes("RGBa", (pix.width, pix.height), pix.samples).convert("RGBA")
brand = brand.resize((256, 256), Image.Resampling.LANCZOS)
brand.save(root / "controller.png")
brand.save(root / "controller.ico", sizes=sizes, bitmap_format="bmp")

# Match tray/svg/circles/Direct.svg, retaining the air gap and hollow output.
direct = Image.new("RGBA", (2048, 2048))
draw = ImageDraw.Draw(direct)
def circle(x, y, radius, color):
    draw.ellipse(tuple(round(v * 128) for v in
                       (x-radius, y-radius, x+radius, y+radius)), fill=color)

violet = "#9750ed"
clear = (0, 0, 0, 0)
circle(5.25, 5.4, 4.95, violet)
circle(10.75, 10.6, 6, clear)
circle(10.75, 10.6, 4.95, violet)
circle(10.75, 10.6, 3.05, clear)
direct.resize((256, 256), Image.Resampling.LANCZOS).save(
    assets / "tray/circles/Direct.ico", sizes=sizes, bitmap_format="bmp")
