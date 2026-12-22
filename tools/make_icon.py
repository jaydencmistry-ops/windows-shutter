# Copyright (c) 2026 Jayden Mistry. All rights reserved.
# Draws the Windows Shutter icon: a WS monogram in the same block letters, colours and schedule
# bar as MacBricker's MB icon. Needs Pillow. Run from the repo root: python3 tools/make_icon.py
# Writes assets/WindowsShutter.ico (16 to 256 px) and assets/icon-512.png.
from PIL import Image, ImageDraw

BG, INK, TRACK = "#f6f2ec", "#332f29", "#e6e0d5"
BAR = [(111, 235, "#7083a1"), (242, 345, "#9caa7b"), (352, 401, "#d0a970")]
SS = 8  # supersampling


def letters():
    """Polygons on MacBricker's 512 px grid, monogram box (111,108)-(401,328), strokes 43."""
    m = [(111, 108), (145, 108), (195, 193), (236, 123), (236, 108), (279, 108), (279, 328), (236, 328),
         (236, 208), (195, 278), (154, 208), (154, 328), (111, 328)]
    w = [(x, 436 - y) for x, y in m]  # W is the M upside down
    s = [(293, 108), (401, 108), (401, 151), (336, 151), (336, 196), (401, 196), (401, 328), (293, 328),
         (293, 285), (358, 285), (358, 239), (293, 239)]
    return [w, s]


def draw(size):
    small = size <= 32
    n = size * SS
    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((0, 0, n - 1, n - 1), radius=n * 0.2, fill=BG)
    if small:  # no schedule bar: it turns to mush. The letters fill the tile instead.
        k = n * 0.80 / 290
        ox, oy = (n - 290 * k) / 2 - 111 * k, (n - 220 * k) / 2 - 108 * k
    else:      # a little larger than on the Mac, which has its own margin around the tile
        k = n / 512 * 1.22
        ox, oy = n / 2 - 256 * k, n / 2 - 252.5 * k
    p = lambda x, y: (ox + x * k, oy + y * k)
    for poly in letters():
        d.polygon([p(*q) for q in poly], fill=INK)
    if not small:
        d.rounded_rectangle((*p(111, 371), *p(401, 397)), radius=13 * k, fill=TRACK)
        for a, b, c in BAR:
            d.rounded_rectangle((*p(a, 371), *p(b, 397)), radius=13 * k, fill=c)
    return img.resize((size, size), Image.BOX)


if __name__ == "__main__":
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    imgs = [draw(s) for s in sizes]
    imgs[-1].save("assets/WindowsShutter.ico", sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
    draw(512).save("assets/icon-512.png")
