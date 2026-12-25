"""Draws the avatar frames and computes the sound effects of Good Puzzles.

Everything here is original and made only of shapes and tones, without any input files:
    python eng/art/make_art.py
Needs Pillow (see eng/art/requirements.txt). The results are committed, so builds do not run this.
"""
import math
import random
import struct
import wave
from pathlib import Path

from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parents[2] / "src/Good.Puzzles.App/Resources/Raw"
SIZE, SCALE = 512, 4
S = SIZE * SCALE
NAVY, PURPLE, YELLOW, PINK, TEAL, WHITE = "#101344", "#8A55F0", "#FFC928", "#FF4F97", "#12CDB4", "#FFFFFF"
COLORS = [YELLOW, PINK, TEAL, PURPLE]


def point(radius, degrees):
    a = math.radians(degrees - 90)
    return S / 2 + radius * S * math.cos(a), S / 2 + radius * S * math.sin(a)


def arc(outer, inner, start, end, steps=40):
    angles = [start + (end - start) * i / steps for i in range(steps + 1)]
    return [point(outer, a) for a in angles] + [point(inner, a) for a in reversed(angles)]


def ring(draw, outer, inner, color):
    # The picture of the player is a circle of 0.8 of the size, so the ring covers its edge a little.
    draw.ellipse([S * (.5 - outer), S * (.5 - outer), S * (.5 + outer), S * (.5 + outer)], fill=color)
    draw.ellipse([S * (.5 - inner), S * (.5 - inner), S * (.5 + inner), S * (.5 + inner)], fill=(0, 0, 0, 0))


def knob(draw, degrees, color, radius=.026, at=.438):
    x, y = point(at, degrees)
    r = radius * S
    draw.ellipse([x - r, y - r, x + r, y + r], fill=color)


def tiles(draw, count, start=0, end=360, gap=2.6):
    step = (end - start) / count
    for i in range(count):
        a = start + i * step
        draw.polygon(arc(.482, .404, a + gap / 2, a + step - gap / 2), fill=COLORS[i % 4])
        draw.polygon(arc(.482, .468, a + gap / 2, a + step - gap / 2), fill=(255, 255, 255, 255))


def pieces(draw, count, start=0, end=360):
    step = (end - start) / count
    for i in range(count):
        draw.polygon(arc(.485, .4, start + i * step + .5, start + (i + 1) * step - .5), fill=COLORS[i % 4])
    for i in range(count):
        if i < count - 1 or end - start == 360:
            edge = start + (i + 1) * step
            knob(draw, edge + 2.6, NAVY, .0245)
            knob(draw, edge + 2.3, COLORS[i % 4], .0205)


def star(draw, degrees, at, size, color):
    x, y = point(at, degrees)
    dots = []
    for i in range(10):
        a = math.radians(i * 36 + degrees - 90)
        r = size * S * (1 if i % 2 == 0 else .48)
        dots.append((x + r * math.cos(a), y + r * math.sin(a)))
    draw.polygon(dots, fill=color)


def first_sliding(draw):
    ring(draw, .497, .392, NAVY)
    tiles(draw, 12, 30, 360 + 0, 3)


def first_jigsaw(draw):
    ring(draw, .497, .392, NAVY)
    pieces(draw, 12)


def both_ways(draw):
    ring(draw, .497, .392, NAVY)
    tiles(draw, 6, 184, 356, 3)
    pieces(draw, 6, 4, 176)
    for a in (0, 180):
        star(draw, a, .443, .05, WHITE)


def ten_pictures(draw):
    ring(draw, .497, .392, NAVY)
    ring(draw, .484, .47, YELLOW)
    ring(draw, .416, .402, YELLOW)
    # The rings above clear their middle, so the navy band is drawn again between them.
    draw.polygon(arc(.468, .418, 0, 360, 240), fill=NAVY)
    for i in range(10):
        star(draw, i * 36, .443, .033, COLORS[i % 3])


def frame(name, paint):
    image = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    paint(ImageDraw.Draw(image))
    # Clear the middle again, whatever was painted there.
    ImageDraw.Draw(image).ellipse([S * .108, S * .108, S * .892, S * .892], fill=(0, 0, 0, 0))
    image.resize((SIZE, SIZE), Image.Resampling.LANCZOS).save(OUT / "frames" / f"{name}.png", optimize=True)


RATE = 44100


def sound(name, seconds, sample):
    count = int(RATE * seconds)
    data = bytearray()
    for i in range(count):
        t = i / RATE
        fade = min(1, i / 60, (count - i) / 400)
        data += struct.pack("<h", int(max(-1, min(1, sample(t) * fade)) * 32767))
    with wave.open(str(OUT / "sounds" / f"{name}.wav"), "wb") as out:
        out.setnchannels(1)
        out.setsampwidth(2)
        out.setframerate(RATE)
        out.writeframes(bytes(data))


def tone(t, frequency, decay, start=0.0):
    t -= start
    return 0 if t < 0 else math.sin(2 * math.pi * frequency * t) * math.exp(-t * decay)


def main():
    for name, paint in [("first-sliding", first_sliding), ("first-jigsaw", first_jigsaw), ("both-ways", both_ways), ("ten-pictures", ten_pictures)]:
        frame(name, paint)
    noise = random.Random(1)
    sound("slide", .09, lambda t: .28 * tone(t, 330 - 900 * t, 45) + .05 * noise.uniform(-1, 1) * math.exp(-t * 60))
    sound("snap", .16, lambda t: .32 * tone(t, 620, 38) + .22 * tone(t, 1240, 60, .018) + .08 * noise.uniform(-1, 1) * math.exp(-t * 220))
    sound("shake", .42, lambda t: .2 * noise.uniform(-1, 1) * math.exp(-((t * 9) % 1) * 5) * (1 - t / .42))
    notes = [523.25, 659.25, 783.99, 1046.5]
    sound("complete", 1.3, lambda t: sum(.17 * tone(t, f, 4.2, i * .13) + .04 * tone(t, 2 * f, 7, i * .13) for i, f in enumerate(notes)))


if __name__ == "__main__":
    main()
