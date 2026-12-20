"""Generates src/AudioRouter/Assets/app.ico (rounded blue tile with a speaker glyph)."""
import os
from PIL import Image, ImageDraw

SIZE = 512
HERE = os.path.dirname(os.path.abspath(__file__))
OUT_DIR = os.path.join(HERE, "..", "src", "AudioRouter", "Assets")
os.makedirs(OUT_DIR, exist_ok=True)

img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))

# Vertical gradient tile
grad = Image.new("RGBA", (SIZE, SIZE))
px = grad.load()
for y in range(SIZE):
    t = y / (SIZE - 1)
    r = int(0x2E + (0x6A - 0x2E) * t)
    g = int(0x5C + (0x8F - 0x5C) * t)
    b = int(0xF5 + (0xFF - 0xF5) * t)
    for x in range(SIZE):
        px[x, y] = (r, g, b, 255)

mask = Image.new("L", (SIZE, SIZE), 0)
ImageDraw.Draw(mask).rounded_rectangle([16, 16, SIZE - 16, SIZE - 16], radius=112, fill=255)
img.paste(grad, (0, 0), mask)

d = ImageDraw.Draw(img)
# Speaker body + cone
d.rounded_rectangle([96, 200, 168, 312], radius=16, fill=(255, 255, 255, 255))
d.polygon([(168, 226), (248, 150), (248, 362), (168, 286)], fill=(255, 255, 255, 255))
# Sound waves
for radius in (74, 118, 162):
    d.arc([250 - radius, 256 - radius, 250 + radius, 256 + radius], start=-48, end=48, fill=(255, 255, 255, 255), width=24)

sizes = [256, 128, 64, 48, 32, 24, 16]
img.resize((256, 256), Image.LANCZOS).save(
    os.path.join(OUT_DIR, "app.ico"),
    format="ICO",
    sizes=[(s, s) for s in sizes],
)
print("wrote", os.path.join(OUT_DIR, "app.ico"))
