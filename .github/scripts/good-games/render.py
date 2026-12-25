#!/usr/bin/env python3
"""Puts the captures into the approved Good Games store layout (Good.Games assets/templates), without distorting them."""
import hashlib
import json
import math
import os
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

SLOGAN = "Good games. No ads. No strings attached."
# In store order. Every headline says only what the picture shows.
HEADLINES = (("jigsaw-in-progress", "Pieces snap together"), ("sliding-picture", "Slide the picture right"), ("image-gallery", "Pick a picture"),
             ("box-top", "Peek at the Box Top"), ("sliding-number", "Or play with numbers"), ("setup", "Choose how many pieces"),
             ("complete", "Enjoy the finish"), ("home", "Two classic puzzles"))


def font(size, bold):
    """The system font of the Mac that renders, or the closest one elsewhere for tests."""
    for path, index in (("/System/Library/Fonts/HelveticaNeue.ttc", 1 if bold else 0),
                        ("C:/Windows/Fonts/segoeuib.ttf" if bold else "C:/Windows/Fonts/segoeui.ttf", 0),
                        (f"/usr/share/fonts/truetype/dejavu/DejaVuSans{'-Bold' if bold else ''}.ttf", 0)):
        if Path(path).is_file():
            return ImageFont.truetype(path, size, index=index)
    raise RuntimeError("No system font found")


def background(width, height):
    """The navy to purple gradients of the layout, calculated small and enlarged smoothly."""
    w, h = width // 12, height // 12
    small = Image.new("RGB", (w, h))
    stops = ((0, (0x14, 0x1A, 0x6E)), (.6, (0x07, 0x0A, 0x3C)), (1, (0x05, 0x06, 0x2A)))
    for y in range(h):
        for x in range(w):
            u, v = x / (w - 1), y / (h - 1)
            t = min(1, math.hypot(u - .42, v - .45) / .75)
            (a, ca), (b, cb) = next(pair for pair in zip(stops, stops[1:]) if t <= pair[1][0])
            k = (t - a) / (b - a)
            glow = .85 * max(0, 1 - math.hypot(u - 1, v - 1) / .6)
            small.putpixel((x, y), tuple(round((p + (q - p) * k) * (1 - glow) + g * glow) for p, q, g in zip(ca, cb, (0x9A, 0x18, 0xE0))))
    return small.resize((width, height), Image.Resampling.BICUBIC)


def compose(capture, headline):
    width, height = capture.size
    k = width / 1320
    canvas = background(width, height)
    draw = ImageDraw.Draw(canvas)
    left = round(100 * k)
    top = height * 160 / 2868
    draw.text((left, top), "Good Puzzles", font=font(round(44 * k), True), fill="#B5DAFF", anchor="ls")
    size = round(84 * k)
    while draw.textlength(headline, font=font(size, True)) > width - 2 * left:
        size -= 2
    draw.text((left, top + 125 * k), headline, font=font(size, True), fill="white", anchor="ls")
    slogan_y = height - 153 * height / 2868
    draw.text((width / 2, slogan_y), SLOGAN, font=font(round(44 * k), False), fill="white", anchor="ms")

    first, last = top + 230 * k, slogan_y - 110 * k
    scale = min((width - 2 * round(108 * k)) / width, (last - first) / height)
    size = (round(width * scale), round(height * scale))
    picture = capture.resize(size, Image.Resampling.LANCZOS)
    # An iPad has its clock close to the corner, which a large radius would cut off.
    radius = round((48 if height > 2 * width else 14) * k)
    mask = Image.new("L", (size[0] * 2, size[1] * 2))
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, size[0] * 2 - 1, size[1] * 2 - 1), radius * 2, fill=255)
    x, y = (width - size[0]) // 2, round(first + (last - first - size[1]) / 2)
    edge = round(5 * k)
    draw.rounded_rectangle((x - edge, y - edge, x + size[0] + edge, y + size[1] + edge), radius + edge, fill="#6376A1")
    canvas.paste(picture, (x, y), mask.resize(size, Image.Resampling.LANCZOS))
    return canvas


def main():
    out = Path(os.environ["CAPTURE_DIR"])
    path = out / "capture.json"
    report = json.loads(path.read_text())
    screens = {s["id"]: s for s in report["screens"]}
    if set(screens) != {i for i, _ in HEADLINES}:
        raise SystemExit(f"Expected other screens: {sorted(screens)}")
    (out / "store").mkdir(exist_ok=True)
    for number, (identifier, headline) in enumerate(HEADLINES, 1):
        screen = screens[identifier]
        with Image.open(out / screen["raw"]) as raw:
            image = raw.convert("RGBA")
        if image.getextrema()[3] != (255, 255):
            # Rounded display corners would be transparent; put them on the page color.
            image = Image.alpha_composite(Image.new("RGBA", image.size, "#F5F7FC"), image)
        export = compose(image.convert("RGB"), headline)
        target = out / "store" / f"{number:02}-{identifier}.png"
        export.save(target, optimize=True)
        screen.update(store=f"store/{target.name}", headline=headline, storeSha256=hashlib.sha256(target.read_bytes()).hexdigest())
    path.write_text(json.dumps(report, indent=2) + "\n")
    print(f"Rendered {len(HEADLINES)} store images.")


if __name__ == "__main__":
    main()
