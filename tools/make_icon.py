# Copyright (c) 2026 Jayden Mistry. All rights reserved.
# Draws the app icon: a PB monogram in the same block letters, colours and schedule bar as
# MacBricker's MB icon (its B, and a P to go with it). Needs Pillow. Run from the repo root: python3 tools/make_icon.py
# Writes assets/app.ico (16 to 256 px) and assets/icon-512.png.
from PIL import Image, ImageDraw

BG, INK, TRACK = "#f6f2ec", "#332f29", "#e6e0d5"
BAR = [(111, 235, "#7083a1"), (242, 345, "#9caa7b"), (352, 401, "#d0a970")]
SS = 8  # supersampling


def letters():
    """(outline, holes) on MacBricker's 512 px grid, monogram box (111,108)-(401,328), strokes 43."""
    p = [(111, 108), (241, 108), (241, 233.5), (154, 233.5), (154, 328), (111, 328)], [(154, 151, 198, 190.5)]
    b = [(255, 108), (384, 108), (384, 190.5), (401, 190.5), (401, 328), (255, 328)], \
        [(298, 151, 341, 190.5), (298, 233.5, 358, 285)]
    return [p, b]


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
    for outline, holes in letters():
        d.polygon([p(*q) for q in outline], fill=INK)
        for x0, y0, x1, y1 in holes:
            d.rectangle((*p(x0, y0), *p(x1, y1)), fill=BG)
    if not small:
        d.rounded_rectangle((*p(111, 371), *p(401, 397)), radius=13 * k, fill=TRACK)
        for a, b, c in BAR:
            d.rounded_rectangle((*p(a, 371), *p(b, 397)), radius=13 * k, fill=c)
    return img.resize((size, size), Image.BOX)


if __name__ == "__main__":
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    imgs = [draw(s) for s in sizes]
    imgs[-1].save("assets/app.ico", sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
    draw(512).save("assets/icon-512.png")
