"""Run python -B art/build.py (Pillow 12.3). Outputs stay beside this script."""
from pathlib import Path
from PIL import Image, ImageDraw
import struct

ROOT = Path(__file__).resolve().parent
SIZES = (16, 24, 32, 48, 256)
INK = '#14896F'
# One open doorframe, a folding corner and a leaf cut through the fold.
FRAME = [
    ('M', 2, 30), ('L', 2, 7), ('C', 2, 4, 4, 2, 7, 2),
    ('L', 21, 2), ('C', 24, 2, 26, 4, 26, 7), ('L', 26, 9),
    ('L', 21, 9), ('L', 21, 7), ('L', 7, 7), ('L', 7, 30),
]
FOLD = [
    ('M', 10, 30), ('C', 10, 17, 17, 12, 30, 12),
    ('C', 30, 25, 25, 30, 13, 30),
]
LEAF = [
    ('M', 15, 26), ('C', 15, 20, 19, 17, 25, 16),
    ('C', 24, 22, 21, 26, 15, 26),
]


def contour(commands):
    points = []
    for op, *args in commands:
        if op == 'C':
            x0, y0 = points[-1]
            x1, y1, x2, y2, x3, y3 = args
            for i in range(1, 129):
                t = i / 128
                u = 1 - t
                points.append((u**3*x0 + 3*u*u*t*x1 + 3*u*t*t*x2 + t**3*x3,
                               u**3*y0 + 3*u*u*t*y1 + 3*u*t*t*y2 + t**3*y3))
        else:
            points.append(args)
    return [(round(x*64), round(y*64)) for x, y in points]


def build():
    paths = []
    mask = Image.new('L', (2048, 2048))
    for commands in (FRAME, FOLD, LEAF):
        paths.append(' '.join(' '.join(map(str, c)) for c in commands) + ' Z')
        ImageDraw.Draw(mask).polygon(contour(commands), fill=0 if commands is LEAF else 255)
    data = '\n      '.join(paths)
    svg = f"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32">
  <title>Entryleaf</title>
  <path fill="{INK}" fill-rule="evenodd" d="
      {data}"/>
</svg>
"""
    (ROOT / 'Entryleaf.svg').write_bytes(svg.encode())
    frames = []
    for n in SIZES:
        frame = Image.new('RGBA', (n, n), INK)
        frame.putalpha(mask.resize(frame.size, Image.Resampling.BOX))
        frames.append(frame)
    frames[-1].save(ROOT / 'Entryleaf.ico', sizes=[f.size for f in frames],
                    append_images=frames[:-1])
    return frames


def verify(frames):
    path = ROOT / 'Entryleaf.ico'
    raw = path.read_bytes()
    assert struct.unpack_from('<HHH', raw) == (0, 1, len(SIZES))
    sheet = Image.new('RGB', (560, 576), '#FAFBFC')
    sheet.paste('#171D22', (0, 288, 560, 576))
    with Image.open(path) as icon:
        assert icon.ico.sizes() == {f.size for f in frames}
        for i, (n, frame) in enumerate(zip(SIZES, frames)):
            w, h, _, _, _, bits, length, offset = struct.unpack_from('<BBBBHHII', raw, 6+16*i)
            assert (w or 256) == (h or 256) == n and bits == 32
            assert offset + length <= len(raw)
            image = icon.ico.getimage(frame.size)
            assert image.tobytes() == frame.tobytes()
            assert image.getpixel((n*5//8, n*21//32))[3] == 0
            assert image.getpixel((n//8, n//2))[3] == 255
            for y in (144, 432):
                sheet.paste(image, ((36, 88, 144, 216, 416)[i]-n//2, y-n//2), image)
            print(f'{n}px RGBA verified')
    sheet.save(ROOT / 'review.png')


if __name__ == '__main__':
    verify(build())

