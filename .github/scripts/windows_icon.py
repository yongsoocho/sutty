#!/usr/bin/env python3
"""Build or check the Windows application icons in src/sutty.UI/Assets.

sutty.ico is used by the exe and its windows. The sutty.*targetsize-*.png files are
the MSIX counterparts for the taskbar, Alt+Tab and Win+Tab.

    python .github/scripts/windows_icon.py build   # needs Pillow; rewrites the icons
    python .github/scripts/windows_icon.py check   # standard library only; used by CI

Every frame is drawn from the vector outline in Assets/sutty.svg at its own pixel
size. Nothing is scaled down from a larger bitmap. The SVG is the shared brand logo
and keeps its transparent wordmark; these icons fill the wordmark with opaque white
so that it stays readable on any taskbar color. Frames up to 64 px use the
adjustments in SMALL_FRAMES so that the wordmark's strokes land on whole pixels.
Frames below 256 px are stored as 32-bit BMP with an AND mask and the 256 px frame
as PNG, which is the layout every Windows icon loader accepts.
"""
import math
import os
import re
import struct
import sys
import zlib

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
ASSETS = os.path.join(ROOT, 'src', 'sutty.UI', 'Assets')
SVG_PATH = os.path.join(ASSETS, 'sutty.svg')
ICO_PATH = os.path.join(ASSETS, 'sutty.ico')

SIZES = (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
VIEW = 256.0
WHITE = (255, 255, 255)

# The light edge of the tile: its width, never less than one pixel, and its opacity
# from top to bottom. The same stops are in sutty.svg and in the logo inside the app.
RIM_WIDTH = 2.0
RIM = ((0.0, 0.40), (0.3, 0.12), (0.75, 0.05), (1.0, 0.22))

# MSIX icon sizes. The unplated files fill the canvas, like the .ico frames. The plain
# files leave an eighth of the canvas clear on every side.
PACKAGE_SIZES = (16, 24, 32, 48, 256)
UNPLATED = ('sutty.altform-unplated_targetsize-%d.png', 'sutty.altform-lightunplated_targetsize-%d.png')
PLATED = 'sutty.targetsize-%d.png'

# The values Assets/sutty.svg uses. `build` stops if the SVG no longer has them.
SVG_SCALE = 1.23
SVG_STROKE = 2.2
CORNER_RADIUS = 24.0
GRADIENT = ((0.08 * VIEW, VIEW, (0x10, 0x4E, 0x8C)), (0.92 * VIEW, 0.0, (0x11, 0x94, 0x9A)))

# size: (largest wordmark scale, stroke width before scaling). frame_geometry
# lowers the scale where the side margin needs it and aligns the baseline.
SMALL_FRAMES = {
    16: (1.36, 3.4),
    20: (1.36, 3.2),
    24: (1.36, 3.0),
    32: (1.34, 2.8),
    40: (1.32, 2.6),
    48: (1.30, 2.5),
    64: (1.27, 2.4),
}


# ---------------------------------------------------------------- vector outline

def read_wordmark():
    with open(SVG_PATH, encoding='utf-8') as source:
        svg = source.read()
    match = re.search(r'<path[^>]*?\sd="([^"]+)"', svg, re.S)
    if match is None:
        raise SystemExit('sutty.svg: wordmark path not found')
    for expected in ('scale(%s)' % SVG_SCALE, 'stroke-width="%s"' % SVG_STROKE,
                     'rx="%d"' % CORNER_RADIUS, '#104E8C', '#11949A',
                     'x1="8%" y1="100%" x2="92%" y2="0%"', 'viewBox="0 0 256 256"'):
        if expected not in svg:
            raise SystemExit('sutty.svg changed (%s is missing). Update windows_icon.py.' % expected)
    return parse_path(match.group(1))


def parse_path(data):
    """Absolute M, H, V, L, C and Z only, which is all the wordmark uses."""
    tokens = re.findall(r'[MHVLCZ]|-?\d+(?:\.\d+)?', data)
    contours, points, command, x, y, i = [], [], None, 0.0, 0.0, 0

    def number():
        nonlocal i
        i += 1
        return float(tokens[i - 1])

    while i < len(tokens):
        if tokens[i].isalpha():
            command = tokens[i]
            i += 1
            if command == 'Z':
                contours.append(points)
                points = []
            continue
        if command == 'M':
            x, y = number(), number()
            points = [(x, y)]
            command = 'L'
            continue
        if command == 'H':
            x = number()
        elif command == 'V':
            y = number()
        elif command == 'L':
            x, y = number(), number()
        elif command == 'C':
            x1, y1, x2, y2, x3, y3 = (number() for _ in range(6))
            for step in range(1, 24):
                t = step / 24.0
                u = 1.0 - t
                points.append((u * u * u * x + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t * x3,
                               u * u * u * y + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * y3))
            x, y = x3, y3
        else:
            raise SystemExit('sutty.svg: unsupported path command %r' % command)
        points.append((x, y))
    if points:
        raise SystemExit('sutty.svg: wordmark has an open contour')
    return contours


def frame_geometry(size, contours):
    """Returns (scale, stroke, dy) in the 256-unit space of the SVG."""
    if size not in SMALL_FRAMES:
        return SVG_SCALE, SVG_STROKE, 0.0
    scale, stroke = SMALL_FRAMES[size]
    pixel = VIEW / size
    # Keep three quarters of a pixel, and never less than 8 units, clear on each side.
    left = min(x for contour in contours for x, _ in contour)
    right = max(x for contour in contours for x, _ in contour)
    scale = min(scale, (VIEW - 2.0 * max(8.0, pixel * 0.75)) / (right - left + stroke))
    # Put the outer edge of the baseline, where "s", "u" and both "t" end, on a
    # pixel boundary so that row is drawn sharp instead of split over two rows.
    edge = 128.0 + (147.0 - 128.0) * scale + stroke * scale / 2.0
    return scale, stroke, round(edge / pixel) * pixel - edge


# ------------------------------------------------------------------- rasterizing

def rim_opacity(position):
    for (start, first), (end, last) in zip(RIM, RIM[1:]):
        if position <= end:
            return first + (last - first) * (position - start) / (end - start)
    return RIM[-1][1]


def render(size, contours):
    """Returns `size` rows of (r, g, b, a) tuples, top row first."""
    from PIL import Image, ImageDraw

    scale, stroke, dy = frame_geometry(size, contours)
    sample = max(8, 2048 // size)
    unit = size * sample / VIEW
    big = size * sample
    tile = Image.new('L', (big, big), 0)
    ImageDraw.Draw(tile).rounded_rectangle((0, 0, big - 1, big - 1), radius=CORNER_RADIUS * unit, fill=255)
    edge = max(sample, round(RIM_WIDTH * unit))
    rim = tile.copy()
    ImageDraw.Draw(rim).rounded_rectangle((edge, edge, big - 1 - edge, big - 1 - edge),
                                          radius=max(0.0, CORNER_RADIUS * unit - edge), fill=0)
    word = Image.new('L', (big, big), 0)
    draw = ImageDraw.Draw(word)
    half = stroke * scale * unit / 2.0
    for contour in contours:
        outline = [((128.0 + (px - 128.0) * scale) * unit,
                    (128.0 + (py - 128.0) * scale + dy) * unit) for px, py in contour]
        draw.polygon(outline, fill=255)
        draw.line(outline + outline[:1], fill=255, width=max(1, round(half * 2.0)))
        for cx, cy in outline:  # round joins
            draw.ellipse((cx - half, cy - half, cx + half, cy + half), fill=255)
    coverage = tile.reduce(sample).tobytes()
    lettering = word.reduce(sample).tobytes()
    light = rim.reduce(sample).tobytes()

    (x1, y1, first), (x2, y2, last) = GRADIENT
    dx, dyg = x2 - x1, y2 - y1
    length = dx * dx + dyg * dyg
    rows = []
    for row in range(size):
        pixels = []
        for column in range(size):
            ux, uy = (column + 0.5) * VIEW / size, (row + 0.5) * VIEW / size
            t = min(1.0, max(0.0, ((ux - x1) * dx + (uy - y1) * dyg) / length))
            alpha = coverage[row * size + column]
            shine = light[row * size + column] / 255.0 * rim_opacity((row + 0.5) / size)
            white = max(lettering[row * size + column] / 255.0, shine)
            color = (a + (b - a) * t for a, b in zip(first, last))
            pixels.append(tuple(round(c + (w - c) * white) for c, w in zip(color, WHITE)) + (alpha,)
                          if alpha else (0, 0, 0, 0))
        rows.append(pixels)
    return rows


# ---------------------------------------------------------------------- encoding

def encode_bmp(rows):
    size = len(rows)
    header = struct.pack('<IiiHHIIiiII', 40, size, size * 2, 1, 32, 0, size * size * 4, 0, 0, 0, 0)
    color = bytearray()
    mask = bytearray()
    stride = ((size + 31) // 32) * 4
    for pixels in reversed(rows):
        bits = bytearray(stride)
        for column, (r, g, b, a) in enumerate(pixels):
            color += bytes((b, g, r, a))
            if a == 0:
                bits[column // 8] |= 0x80 >> (column % 8)
        mask += bits
    return header + bytes(color) + bytes(mask)


def encode_png(rows):
    size = len(rows)
    raw = b''.join(b'\0' + bytes(channel for pixel in pixels for channel in pixel) for pixels in rows)

    def chunk(kind, body):
        return struct.pack('>I', len(body)) + kind + body + struct.pack('>I', zlib.crc32(kind + body))

    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', size, size, 8, 6, 0, 0, 0)) +
            chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))


def pad(rows, size):
    """Centers `rows` on a transparent canvas of `size` pixels."""
    margin = (size - len(rows)) // 2
    clear = (0, 0, 0, 0)
    middle = [[clear] * margin + row + [clear] * margin for row in rows]
    return [[clear] * size for _ in range(margin)] + middle + [[clear] * size for _ in range(margin)]


def build():
    contours = read_wordmark()
    frames = []
    for size in SIZES:
        rows = render(size, contours)
        frames.append((size, encode_png(rows) if size == 256 else encode_bmp(rows)))
    offset = 6 + 16 * len(frames)
    directory = struct.pack('<HHH', 0, 1, len(frames))
    for size, payload in frames:
        directory += struct.pack('<BBBBHHII', size % 256, size % 256, 0, 0, 1, 32, len(payload), offset)
        offset += len(payload)
    with open(ICO_PATH, 'wb') as target:
        target.write(directory + b''.join(payload for _, payload in frames))
    print('wrote %s (%d bytes)' % (os.path.relpath(ICO_PATH, ROOT), offset))
    for size in PACKAGE_SIZES:
        full = encode_png(render(size, contours))
        images = [(name % size, full) for name in UNPLATED]
        images.append((PLATED % size, encode_png(pad(render(size * 3 // 4, contours), size))))
        for name, payload in images:
            with open(os.path.join(ASSETS, name), 'wb') as target:
                target.write(payload)
    check()


# ---------------------------------------------------------------------- checking

def decode_png(payload):
    """8-bit RGBA, not interlaced. Returns (width, height, RGBA rows)."""
    position, header, data = 8, None, b''
    while position < len(payload):
        length, kind = struct.unpack('>I4s', payload[position:position + 8])
        body = payload[position + 8:position + 8 + length]
        if len(body) != length:
            raise ValueError('PNG chunk runs past the frame')
        if zlib.crc32(kind + body) != struct.unpack('>I', payload[position + 8 + length:position + 12 + length])[0]:
            raise ValueError('PNG chunk checksum is wrong')
        if kind == b'IHDR':
            header = struct.unpack('>IIBBBBB', body)
        elif kind == b'IDAT':
            data += body
        position += 12 + length
    if header is None or header[2:] != (8, 6, 0, 0, 0):
        raise ValueError('PNG frame must be 8-bit RGBA without interlacing')
    width, height = header[:2]
    raw = zlib.decompress(data)
    stride = width * 4
    if len(raw) != (stride + 1) * height:
        raise ValueError('PNG pixel data has the wrong length')
    previous, rows = bytearray(stride), []
    for row in range(height):
        kind = raw[row * (stride + 1)]
        line = bytearray(raw[row * (stride + 1) + 1:(row + 1) * (stride + 1)])
        for i in range(stride):
            left = line[i - 4] if i >= 4 else 0
            up = previous[i]
            corner = previous[i - 4] if i >= 4 else 0
            if kind == 1:
                line[i] = (line[i] + left) & 255
            elif kind == 2:
                line[i] = (line[i] + up) & 255
            elif kind == 3:
                line[i] = (line[i] + (left + up) // 2) & 255
            elif kind == 4:
                estimate = left + up - corner
                near = min((abs(estimate - left), 0, left), (abs(estimate - up), 1, up),
                           (abs(estimate - corner), 2, corner))[2]
                line[i] = (line[i] + near) & 255
            elif kind != 0:
                raise ValueError('PNG filter type is invalid')
        rows.append([tuple(line[i:i + 4]) for i in range(0, stride, 4)])
        previous = line
    return width, height, rows


def decode_bmp(payload):
    """32-bit BI_RGB icon DIB. Returns (width, height, RGBA rows)."""
    if len(payload) < 40:
        raise ValueError('BMP frame is too short')
    head, width, height, planes, bits, compression = struct.unpack('<IiiHHI', payload[:20])
    if (head, planes, bits, compression) != (40, 1, 32, 0) or height != width * 2:
        raise ValueError('BMP frame must be a 32-bit uncompressed icon bitmap')
    stride = ((width + 31) // 32) * 4
    if len(payload) != 40 + width * width * 4 + stride * width:
        raise ValueError('BMP frame length does not match its size')
    rows = []
    for row in reversed(range(width)):
        line = payload[40 + row * width * 4:40 + (row + 1) * width * 4]
        rows.append([(line[i + 2], line[i + 1], line[i], line[i + 3]) for i in range(0, width * 4, 4)])
    return width, width, rows


def inspect_wordmark(rows):
    """Returns a problem with the lettering, or None. It must be opaque and white."""
    size = len(rows)
    middle = [pixel for row in rows[size * 3 // 8:size * 5 // 8] for pixel in row[size // 4:size * 3 // 4]]
    if min(pixel[3] for pixel in middle) != 255:
        return 'has a transparent wordmark'
    # Strokes thinner than a pixel cannot reach full white in the small frames.
    if max(min(pixel[:3]) for pixel in middle) < (255 if size >= 48 else 144):
        return 'has no white wordmark'
    return None


def inspect(data, sizes=SIZES):
    """Returns a list of problems. An empty list means the icon is acceptable."""
    problems = []
    if len(data) < 6:
        return ['file is too short for an icon header']
    reserved, kind, count = struct.unpack('<HHH', data[:6])
    if (reserved, kind) != (0, 1):
        return ['header is not an icon header']
    if count == 0 or len(data) < 6 + 16 * count:
        return ['icon directory is truncated']
    seen, spans = [], []
    for index in range(count):
        width, height, colors, zero, planes, bits, length, offset = struct.unpack(
            '<BBBBHHII', data[6 + 16 * index:22 + 16 * index])
        size = width or 256
        label = 'frame %d (%d px)' % (index, size)
        if (height or 256) != size:
            problems.append('%s is not square' % label)
        if (colors, zero, planes, bits) != (0, 0, 1, 32):
            problems.append('%s is not declared as 32-bit color' % label)
        if size in seen:
            problems.append('%s repeats a size' % label)
        seen.append(size)
        if length == 0 or offset < 6 + 16 * count or offset + length > len(data):
            problems.append('%s points outside the file' % label)
            continue
        spans.append((offset, offset + length, label))
        payload = data[offset:offset + length]
        try:
            if payload[:8] == b'\x89PNG\r\n\x1a\n':
                real_width, real_height, rows = decode_png(payload)
            else:
                real_width, real_height, rows = decode_bmp(payload)
        except (ValueError, struct.error, zlib.error) as error:
            problems.append('%s: %s' % (label, error))
            continue
        if (real_width, real_height) != (size, size):
            problems.append('%s holds a %dx%d image' % (label, real_width, real_height))
            continue
        alpha = [[pixel[3] for pixel in row] for row in rows]
        corners = (alpha[0][0], alpha[0][-1], alpha[-1][0], alpha[-1][-1])
        # Small frames antialias the rounded corner, so it is faint rather than empty.
        if max(corners) >= 224:
            problems.append('%s has opaque corners, so its alpha channel is missing' % label)
        if max(max(line) for line in alpha) != 255:
            problems.append('%s has no opaque tile' % label)
        lettering = inspect_wordmark(rows)
        if lettering:
            problems.append('%s %s' % (label, lettering))
    spans.sort()
    for (_, end, label), (start, _, _) in zip(spans, spans[1:]):
        if start < end:
            problems.append('%s overlaps the next frame' % label)
    for size in sizes:
        if size not in seen:
            problems.append('%d px frame is missing' % size)
    if seen != sorted(seen):
        problems.append('frames are not ordered from small to large')
    return problems


def inspect_package(name, size):
    """Returns a problem with one MSIX icon file, or None."""
    try:
        with open(os.path.join(ASSETS, name), 'rb') as source:
            width, height, rows = decode_png(source.read())
    except (OSError, ValueError, struct.error, zlib.error) as error:
        return str(error)
    if (width, height) != (size, size):
        return 'is %dx%d' % (width, height)
    return inspect_wordmark(rows)


def check():
    with open(ICO_PATH, 'rb') as source:
        data = source.read()
    problems = ['sutty.ico: ' + problem for problem in inspect(data)]
    names = [(name % size, size) for size in PACKAGE_SIZES for name in UNPLATED + (PLATED,)]
    for name, size in names:
        problem = inspect_package(name, size)
        if problem:
            problems.append('%s: %s' % (name, problem))
    for problem in problems:
        print(problem, file=sys.stderr)
    if problems:
        raise SystemExit(1)
    print('sutty.ico: %d bytes, frames %s' % (len(data), ' '.join(str(size) for size in SIZES)))
    print('MSIX icons: %d files' % len(names))


def self_test():
    """Feeds `inspect` icons that must be rejected, and one that must pass."""
    def tile(size, wordmark=(255, 255, 255, 255), alpha=True):
        rows = []
        for row in range(size):
            line = []
            for column in range(size):
                corner = row in (0, size - 1) and column in (0, size - 1)
                if wordmark and row == size // 2 and column % 2 == 1:
                    line.append(wordmark)
                else:
                    line.append((16, 120, 150, 0 if alpha and corner else 255))
            rows.append(line)
        return rows

    def icon(frames, declared=None):
        offset = 6 + 16 * len(frames)
        blob = struct.pack('<HHH', 0, 1, len(frames))
        for index, (size, payload) in enumerate(frames):
            shown = (declared or {}).get(index, size)
            blob += struct.pack('<BBBBHHII', shown % 256, shown % 256, 0, 0, 1, 32, len(payload), offset)
            offset += len(payload)
        return blob + b''.join(payload for _, payload in frames)

    def frame(size, **options):
        rows = tile(size, **options)
        return size, encode_png(rows) if size == 256 else encode_bmp(rows)

    good = [frame(size) for size in SIZES]
    single = icon([frame(256)])
    cases = [
        ('complete icon', icon(good), None),
        ('256 px frame only', single, '16 px frame is missing'),
        ('one size missing', icon(good[:3] + good[4:]), '32 px frame is missing'),
        ('repeated size', icon(good[:2] + good[1:]), 'repeats a size'),
        ('wrong pixel size', icon(good[:1] + [(20, good[0][1])] + good[2:]), 'holds a 16x16 image'),
        ('no alpha', icon([frame(16, alpha=False)] + good[1:]), 'opaque corners'),
        ('no wordmark', icon([frame(16, wordmark=None)] + good[1:]), 'no white wordmark'),
        ('cutout wordmark', icon([frame(16, wordmark=(0, 0, 0, 0))] + good[1:]), 'transparent wordmark'),
        ('gray wordmark', icon(good[:-1] + [frame(256, wordmark=(200, 200, 200, 255))]), 'no white wordmark'),
        ('truncated', icon(good)[:-40], 'points outside the file'),
        ('not an icon', b'\0\0\2\0\1\0' + bytes(16), 'not an icon header'),
        ('empty', b'', 'too short'),
    ]
    failed = 0
    for name, data, expected in cases:
        problems = inspect(data)
        passed = not problems if expected is None else any(expected in problem for problem in problems)
        if not passed:
            failed += 1
            print('FAIL %s: %s' % (name, problems or 'accepted'), file=sys.stderr)
    if failed:
        raise SystemExit(1)
    print('windows_icon self-test: %d cases passed' % len(cases))


if __name__ == '__main__':
    actions = {'build': build, 'check': check, 'self-test': self_test}
    if len(sys.argv) != 2 or sys.argv[1] not in actions:
        raise SystemExit(__doc__)
    actions[sys.argv[1]]()
