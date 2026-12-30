"""Builds everything the screen keeps itself: background, clock digits, date words, mascot frames.
Output: assets/gen/{assets.bin,assets.h} for the screen and PNG files for the PC program.  Needs Chrome and Pillow."""
import json, os, re, shutil, subprocess, tempfile
from PIL import Image
R = os.path.dirname(os.path.dirname(os.path.abspath(__file__))).replace(chr(92), '/')
A = R + '/assets'
G = A + '/gen'
os.makedirs(G, exist_ok=True)
CHROME = 'C:/Program Files/Google/Chrome/Application/chrome.exe'
SEC = 'position:absolute;box-sizing:border-box;border-radius:16px;border:1px solid rgba(226,232,244,0.055);border-top-color:rgba(226,232,244,0.09);background:linear-gradient(180deg,#131417 0%,#111214 45%,#0f1012 100%);box-shadow:0 6px 18px rgba(0,0,0,0.16)'
TILES = [(24, 24, 456, 259), (24, 299, 141, 141), (181, 299, 142, 141), (339, 299, 141, 141), (496, 24, 548, 416), (1060, 24, 516, 416), (24, 456, 1280, 120), (1320, 456, 120, 120), (1456, 456, 120, 120)]
FONT = ''.join((f"@font-face{{font-family:A;font-weight:{w};src:url('file:///{A}/AlbertSans-{w}.ttf')}}" for w in (200, 300, 400, 500)))


def chrome(html, w, h, out=None):
    d = tempfile.mkdtemp()
    f = d + '/p.html'
    open(f, 'w', encoding='utf-8').write(f'<!doctype html><meta charset=utf-8><style>{FONT}*{{margin:0;font-family:A}}body{{width:{w}px;height:{h}px;position:relative;overflow:hidden}}</style>{html}')
    a = [CHROME, '--headless=new', '--disable-gpu', '--user-data-dir=' + d + '/prof', '--allow-file-access-from-files', '--hide-scrollbars', '--force-device-scale-factor=1', f'--window-size={w},{h}', '--virtual-time-budget=4000', '--default-background-color=00000000']
    r = subprocess.run(a + ([f'--screenshot={out}'] if out else ['--dump-dom']) + ['file:///' + f.replace('\\', '/')], capture_output=True, timeout=50)
    return r.stdout.decode('utf-8', 'replace')
ROOT = 'position:absolute;inset:0;background:linear-gradient(180deg,#08090a,#060607)'
chrome(f'<div style="{ROOT}"></div>' + ''.join((f'<div style="{SEC};left:{x}px;top:{y}px;width:{w}px;height:{h}px"></div>' for x, y, w, h in TILES)), 1600, 600, G + '/bg.png')
chrome(f'<div style="{ROOT}"></div>', 1600, 600, G + '/bg0.png')
KEY = 'position:absolute;left:16px;top:16px;width:108px;height:112px;border-radius:13px;background:linear-gradient(180deg,#1d1f22 0%,#1a1b1e 50%,#17181b 100%);box-shadow:inset 0 1px 0 rgba(226,232,244,0.11),inset 0 -3px 0 rgba(0,0,0,0.13),0 3px 0 #070708,0 8px 12px rgba(0,0,0,0.24)'
chrome(f'<div style="{KEY}"></div>', 140, 148, G + '/key.png')
DAYS = ['niedziela', 'poniedziałek', 'wtorek', 'środa', 'czwartek', 'piątek', 'sobota']
MON = ['stycznia', 'lutego', 'marca', 'kwietnia', 'maja', 'czerwca', 'lipca', 'sierpnia', 'września', 'października', 'listopada', 'grudnia']
S = []
for n, sz, lh, ls in (('DIG', 166, 158, -9), ('BIG', 330, 314, -18)):
    S += [(n, c, sz, 200, lh, ls, 1) for c in '0123456789:']
for n, sz, lh in (('W30', 30, 38), ('W46', 46, 58)):
    S += [(n, t, sz, 400, lh, 0, 0) for t in [d + ',' for d in DAYS] + [str(i) for i in range(1, 32)] + MON]
S += [('MSG', t, 28, 400, 36, 0, 0) for t in ('Czekam na komputer', 'Łączę z siecią Wi-Fi')]
P = 24
cells = ''.join((f"""<span class=c style="position:absolute;white-space:pre;font-size:{s}px;line-height:{lh}px;font-weight:{w};color:#fff;{('font-variant-numeric:tabular-nums;' if tb else '')}">{t}</span>""" for _, t, s, w, lh, _, tb in S))
js = f"<script>document.fonts.ready.then(()=>{{let x=0,y=0,rh=0,o=[];for(const e of document.querySelectorAll('.c')){{const w=e.getBoundingClientRect().width,h=e.offsetHeight,W=Math.ceil(w)+{2 * P};if(x+W>2400){{x=0;y+=rh+16;rh=0}}e.style.left=x+{P}+'px';e.style.top=y+8+'px';o.push([x,y+8,W,h,w]);x+=W;rh=Math.max(rh,h)}}const p=document.createElement('pre');p.id='o';p.style.display='none';p.textContent=JSON.stringify(o);document.body.append(p)}})</script>"
page = '<div></div>' + cells + js
page = ''.join((f'<i style="position:absolute;opacity:0;font-weight:{w}">x</i>' for w in (200, 400))) + page
dom = chrome(page, 2400, 3000)
pos = json.loads(re.search('<pre id="o"[^>]*>(.*?)</pre>', dom)[1])
chrome(page, 2400, 3000, G + '/strips.png')
al = Image.open(G + '/strips.png').convert('RGBA').getchannel('A')
bin_ = bytearray()
H = ['/* made by tools/assets.py */', '#include <stdint.h>', 'typedef struct { uint32_t off; uint16_t w, h; int16_t pad, adv; } strip_t;  /* A8; draw at x - pad, step adv/8 px */']


def add(b):
    while len(bin_) % 8:
        bin_.append(0)
    o = len(bin_)
    bin_.extend(b)
    return o
groups = {}
for (n, t, s, w, lh, ls, tb), (x, y, W, h, adv) in zip(S, pos):
    im = al.crop((x, y, x + W, y + h))
    bb = im.getbbox()
    assert bb and bb[0] > 0 and (bb[2] < W), (n, t, bb)
    groups.setdefault(n, []).append((add(im.tobytes()), W, h, P, round((adv + ls) * 8)))
    if n == 'DIG':
        im.save(f"{G}/dig{('0123456789:'.index(t) if t != ':' else 10)}.png")
for n, l in groups.items():
    H.append(f'static const strip_t {n}[{len(l)}] = {{' + ','.join(('{%d,%d,%d,%d,%d}' % v for v in l)) + '};')


def bgra(im):
    r, g, b, a = im.convert('RGBA').split()
    return Image.merge('RGBA', (b, g, r, a)).tobytes()
H.append(f"#define BG_OFF {add(bgra(Image.open(G + '/bg.png')))}")
H.append(f"#define BG0_OFF {add(bgra(Image.open(G + '/bg0.png').crop((0, 0, 1, 600))))}  /* one column, it only changes downwards */")


def qoi(im):
    px = im.convert('RGBA').tobytes()
    out = bytearray()
    idx = [0] * 64
    pr, pg, pb, pa = (0, 0, 0, 255)
    run = 0
    n = len(px)
    for i in range(0, n, 4):
        r, g, b, a = px[i:i + 4]
        if (r, g, b, a) == (pr, pg, pb, pa):
            run += 1
            if run == 62 or i + 4 == n:
                out.append(192 | run - 1)
                run = 0
            continue
        if run:
            out.append(192 | run - 1)
            run = 0
        k = (r * 3 + g * 5 + b * 7 + a * 11) % 64
        v = (r, g, b, a)
        if idx[k] == v:
            out.append(k)
        else:
            idx[k] = v
            if a == pa:
                dr = (r - pr + 128) % 256 - 128
                dg = (g - pg + 128) % 256 - 128
                db = (b - pb + 128) % 256 - 128
                rg = dr - dg
                bg = db - dg
                if -2 <= dr < 2 and -2 <= dg < 2 and (-2 <= db < 2):
                    out.append(64 | dr + 2 << 4 | dg + 2 << 2 | db + 2)
                elif -32 <= dg < 32 and -8 <= rg < 8 and (-8 <= bg < 8):
                    out += bytes((128 | dg + 32, rg + 8 << 4 | bg + 8))
                else:
                    out += bytes((254, r, g, b))
            else:
                out += bytes((255, r, g, b, a))
        pr, pg, pb, pa = v
    return bytes(out)
sh = Image.open(A + '/../art/mascot.webp').convert('RGBA')
FW, FH = (108, 103)
pre = sh.convert('RGBa')
small = Image.new('RGBA', (FW * 16, FH * 8))
off = []
for m in range(8):
    row = []
    for f in range(16):
        im = pre.crop((f * 264, m * 251, f * 264 + 264, m * 251 + 251)).resize((FW, FH), Image.LANCZOS).convert('RGBA')
        im = Image.composite(im, Image.new('RGBA', im.size), im.getchannel('A').point(lambda v: 255 if v > 2 else 0))
        small.paste(im, (f * FW, m * FH))
        q = qoi(im)
        row.append((add(q), len(q)))
    off.append(row)
small.save(G + '/clawd.png', optimize=True)
H += [f'#define CLAWD_W {FW}', f'#define CLAWD_H {FH}', 'static const uint32_t CLAWD[8][16][2] = {' + ','.join(('{' + ','.join(('{%d,%d}' % v for v in r)) + '}' for r in off)) + '};']
open(G + '/assets.bin', 'wb').write(bin_)
open(G + '/assets.h', 'w').write('\n'.join(H) + '\n')
print(len(bin_), 'bytes; mascot', sum((v[1] for r in off for v in r)))
os.remove(G + '/strips.png')

PC = R + '/../../pc/Assets/'
for n in ('bg', 'bg0', 'key', 'clawd'):
    shutil.copyfile(f'{G}/{n}.png', f'{PC}{n}.png')
for i in range(11):
    a = Image.open(f'{G}/dig{i}.png')
    im = Image.new('RGBA', a.size, (232, 233, 236, 0))
    im.putalpha(a)
    im.save(f'{PC}dig{i}.png')
