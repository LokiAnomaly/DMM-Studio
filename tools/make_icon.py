"""Draws src/DmmStudio/app.ico and about.png: a hand-held multimeter. Needs Pillow."""
from pathlib import Path
from PIL import Image, ImageDraw

SCALE = 8  # supersampling


def draw(size):
    n = size * SCALE
    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    u = n / 256

    def box(x0, y0, x1, y1, radius, fill):
        d.rounded_rectangle([x0 * u, y0 * u, x1 * u, y1 * u], radius * u, fill=fill)

    def dot(x, y, r, fill):
        d.ellipse([(x - r) * u, (y - r) * u, (x + r) * u, (y + r) * u], fill=fill)

    body, edge, lcd, ink, dark = (255, 184, 28), (214, 140, 0), (190, 235, 205), (24, 60, 48), (38, 42, 52)
    small = size <= 24  # fewer, bolder shapes so it stays readable
    if small:
        box(24, 0, 232, 256, 44, edge)
        box(40, 16, 216, 240, 32, body)
        box(60, 36, 196, 112, 12, dark)
        box(76, 52, 180, 96, 4, lcd)
        dot(128, 176, 46, dark)
        box(116, 130, 140, 180, 8, (255, 255, 255))
    else:
        box(36, 4, 220, 252, 42, edge)
        box(46, 12, 210, 240, 34, body)
        box(62, 30, 194, 108, 14, dark)
        box(72, 40, 184, 98, 6, lcd)
        # waveform on the display
        points = [(82, 74), (100, 74), (112, 54), (130, 86), (144, 62), (152, 70), (174, 70)]
        d.line([(x * u, y * u) for x, y in points], fill=ink, width=int(7 * u), joint="curve")
        dot(128, 158, 38, dark)
        dot(128, 158, 27, (70, 76, 90))
        box(122, 124, 134, 160, 5, (255, 255, 255))
        dot(86, 216, 13, dark)
        dot(128, 216, 13, dark)
        dot(170, 216, 13, (210, 50, 45))
        for x in (86, 128, 170):
            dot(x, 216, 5, (150, 155, 165))
    return img.resize((size, size), Image.LANCZOS)


sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = [draw(s) for s in sizes]
out = Path(__file__).resolve().parent.parent / "src" / "DmmStudio" / "app.ico"
images[-1].save(out, sizes=[(s, s) for s in sizes], append_images=images[:-1])
# WPF shows the first (16 px) frame of an .ico, so the About page uses its own PNG.
images[-1].save(out.with_name("about.png"))
