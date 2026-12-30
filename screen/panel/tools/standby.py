"""Glyphs and weather icons for the standby view (src/standby.c).
Output: assets/gen/{standby.bin,standby.h}.  Needs Pillow only."""
import math, os
from PIL import Image, ImageDraw, ImageFont, ImageChops
R = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
G = R + '/assets/gen'
bin_ = bytearray()
H = ['/* made by tools/standby.py */', 'typedef struct { uint32_t off; uint16_t c, w, h; int16_t x, y, adv; } glyph_t;  /* A8; x,y from the pen on the base line, adv in 1/8 px */', 'typedef struct { int n, cap; const glyph_t *g; } font_t;']


def add(b):
    while len(bin_) % 8:
        bin_.append(0)
    o = len(bin_)
    bin_.extend(b)
    return o
K = 4


def font(name, size, weight, chars, ls=0):
    f = ImageFont.truetype(f'{R}/assets/AlbertSans-{weight}.ttf', size * K)
    no = bytes(f.getmask('\uffff'))
    g = []
    for c in chars:
        if c != ' ' and bytes(f.getmask(c)) == no:
            continue
        w = f.getlength(c) / K
        box = f.getbbox(c, anchor='ls')
        if c == ' ' or box[2] <= box[0]:
            g.append((0, ord(c), 0, 0, 0, 0, round((w + ls) * 8)))
            continue
        x0, y0, x1, y1 = (math.floor(box[0] / K) - 1, math.floor(box[1] / K) - 1, math.ceil(box[2] / K) + 1, math.ceil(box[3] / K) + 1)
        im = Image.new('L', ((x1 - x0) * K, (y1 - y0) * K))
        ImageDraw.Draw(im).text((-x0 * K, -y0 * K), c, fill=255, font=f, anchor='ls')
        im = im.resize((x1 - x0, y1 - y0), Image.BOX)
        g.append((add(im.tobytes()), ord(c), im.width, im.height, x0, y0, round((w + ls) * 8)))
    cap = -f.getbbox('H', anchor='ls')[1] // K
    H.append(f'static const glyph_t {name}_g[{len(g)}] = {{' + ','.join(('{%d,%d,%d,%d,%d,%d,%d}' % v for v in g)) + '};')
    H.append(f'static const font_t {name} = {{{len(g)},{cap},{name}_g}};')
    return {chr(v[1]): v for v in g}
TEXT = ''.join(map(chr, [*range(32, 127), *range(160, 384)])) + '–−·•'
t = font('F_TIME', 368, 500, '0123456789:', -10)
wide = max((sum((t[c][6] for c in f'{h // 10}{h % 10}:{m // 10}{m % 10}')) / 8 for h in range(24) for m in range(60)))
print('widest time', wide)
font('F_TEMP', 116, 400, '0123456789−°', -2)
font('F_28', 28, 500, TEXT)
font('F_24', 24, 400, TEXT)
Y, W, GR, B = ((255, 204, 0, 255), (236, 239, 244, 255), (152, 158, 168, 255), (90, 200, 250, 255))


def icon(kind, px):
    S = px * 8
    k = S / 100
    im = Image.new('RGBA', (S, S))
    d = ImageDraw.Draw(im)

    def ell(x, y, r, c, dd=None):
        (dd or d).ellipse([(x - r) * k, (y - r) * k, (x + r) * k, (y + r) * k], fill=c)

    def line(x0, y0, x1, y1, w, c):
        d.line([x0 * k, y0 * k, x1 * k, y1 * k], fill=c, width=round(w * k))
        ell(x0, y0, w / 2, c)
        ell(x1, y1, w / 2, c)

    def sun(x, y, r, ray, w):
        ell(x, y, r, Y)
        for i in range(8):
            a = i * math.pi / 4
            line(x + math.cos(a) * (r + ray * 0.75), y + math.sin(a) * (r + ray * 0.75), x + math.cos(a) * (r + ray * 1.6), y + math.sin(a) * (r + ray * 1.6), w, Y)

    def moon(x, y, r):
        a = Image.new('L', (S, S))
        q = ImageDraw.Draw(a)
        ell(x, y, r, 255, q)
        ell(x + r * 0.52, y - r * 0.34, r * 0.86, 0, q)
        im.paste((255, 226, 120, 255), (0, 0), a)

    def cloud(x, y, s, c=W, gap=0):

        def shape(q, c, g):
            for cx, cy, r in ((-22, 6, 15), (-4, -8, 21), (18, 2, 17)):
                ell(x + cx * s, y + cy * s, r * s + g, c, q)
            q.rounded_rectangle([(x - 37 * s - g) * k, (y - 6 * s - g) * k, (x + 35 * s + g) * k, (y + 21 * s + g) * k], radius=(13.5 * s + g) * k, fill=c)
        if gap:
            a = Image.new('L', (S, S), 255)
            shape(ImageDraw.Draw(a), 0, gap)
            im.putalpha(ImageChops.multiply(im.getchannel('A'), a))
        shape(d, c, 0)

    def drops(n, y, l, c=B):
        for i in range(n):
            x = 50 + (i - (n - 1) / 2) * (17 if n > 3 else 19)
            line(x + 3, y, x - l * 0.42 + 3, y + l, 5.4, c)

    def flake(x, y, r):
        for i in range(3):
            a = i * math.pi / 3 + math.pi / 2
            line(x - math.cos(a) * r, y - math.sin(a) * r, x + math.cos(a) * r, y + math.sin(a) * r, 3.4, W)
    if kind == 'sun':
        sun(50, 50, 21, 12, 6.5)
    elif kind == 'moon':
        moon(50, 50, 34)
    elif kind == 'pday':
        sun(66, 34, 16, 9, 5.2)
        cloud(44, 62, 0.98, gap=4)
    elif kind == 'pnight':
        moon(68, 34, 24)
        cloud(44, 62, 0.98, gap=4)
    elif kind == 'cloud':
        cloud(64, 40, 0.72, GR)
        cloud(45, 58, 1.08, gap=4)
    elif kind == 'fog':
        cloud(50, 36, 0.98)
        [line(x0, y, x1, y, 5.4, GR) for x0, x1, y in ((18, 82, 68), (28, 72, 80), (20, 64, 92))]
    else:
        cloud(50, 37, 1.06)
        if kind == 'drizzle':
            drops(3, 68, 9)
        elif kind == 'rain':
            drops(4, 67, 20)
        elif kind == 'sleet':
            [line(x + 3, 68, x - 5, 86, 5.4, B) for x in (28, 72)]
            flake(50, 80, 8.5)
        elif kind == 'snow':
            [flake(x, y, 7.5) for x, y in ((27, 73), (50, 84), (73, 73))]
        elif kind == 'storm':
            d.polygon([(p * k, q * k) for p, q in ((54, 58), (36, 82), (49, 82), (43, 99), (66, 74), (53, 74), (61, 58))], fill=Y)
    r = im.convert('RGBa').resize((px, px), Image.BOX).convert('RGBA')
    return r
KIND = ['sun', 'moon', 'pday', 'pnight', 'cloud', 'fog', 'drizzle', 'rain', 'sleet', 'snow', 'storm']
sheet = Image.new('RGBA', (130 * len(KIND), 190), (0, 0, 0, 255))
for n, px in (('ICON_BIG', 116), ('ICON_SMALL', 52)):
    o = []
    for i, kd in enumerate(KIND):
        im = icon(kd, px)
        r, g, b, a = im.split()
        o.append(add(Image.merge('RGBA', (b, g, r, a)).tobytes()))
        sheet.alpha_composite(im, (130 * i + 7, 4 if px > 60 else 130))
    H.append(f'#define {n}_PX {px}')
    H.append(f'static const uint32_t {n}[{len(o)}] = {{' + ','.join(map(str, o)) + '};')
H.append('enum { ' + ', '.join(('I_' + k.upper() for k in KIND)) + ' };')
open(G + '/standby.bin', 'wb').write(bin_)
open(G + '/standby.h', 'w').write('\n'.join(H) + '\n')
print(len(bin_), 'bytes')
os.makedirs(R + '/build', exist_ok=True)
sheet.save(R + '/build/icons.png')
