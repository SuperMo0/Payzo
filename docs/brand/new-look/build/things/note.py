# the print on the notes: invented, only frames, waves and "ل.س". No number, face, building or emblem
import json, math, os
from PIL import Image, ImageDraw
D = os.path.dirname(os.path.abspath(__file__)); G = json.load(open(D + '/glyphs.json'))['lira']; W, H, K = 1000, 472, 3
def note(name, paper, ink, soft):
    im = Image.new('RGBA', (W * K, H * K), (0, 0, 0, 0)); d = ImageDraw.Draw(im); q = lambda *a: [v * K for v in a]
    d.rounded_rectangle(q(0, 0, W - 1, H - 1), 34 * K, fill=paper)
    for j in range(5): d.line([(x * K, (84 + j * 76 + 18 * math.sin(x / 70 + j * .8)) * K) for x in range(60, W - 58, 4)], fill=soft, width=15 * K)
    d.rounded_rectangle(q(30, 30, W - 31, H - 31), 20 * K, outline=ink, width=13 * K)
    for x in (92, W - 92):
        for y in (92, H - 92): d.ellipse(q(x - 25, y - 25, x + 25, y + 25), fill=ink)
    d.ellipse(q(W / 2 - 152, H / 2 - 152, W / 2 + 152, H / 2 + 152), fill=paper, outline=ink, width=13 * K); d.ellipse(q(W / 2 - 122, H / 2 - 122, W / 2 + 122, H / 2 + 122), fill=soft)
    for l in G: d.polygon([((W / 2 + x * 178) * K, (H / 2 - y * 178) * K) for x, y in l], fill=ink)
    im.resize((W, H), Image.LANCZOS).save(f'{D}/note-{name}.png')
note('sky', '#D7E2FF', '#1E2C92', '#A9BEFF'); 