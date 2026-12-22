# crops the renders and saves them small. python sprites.py <renders> <out>. Prints the bytes
import sys, os
from PIL import Image
src, out = sys.argv[1:3]; os.makedirs(out, exist_ok=True)
PX = {'note': 320, 'cup': 310, 'van': 300, 'coin-orange': 240, 'coin-sky': 190, 'bag': 170, 'coin-night': 100, 'coin-light': 90, 'gift': 110, 'key': 150, 'coin-orange-small': 110}   # about 2.5 times the size on a phone 390 px wide
for k, w in PX.items():
    im = Image.open(f"{src}/{k.replace('-small', '')}.png").convert('RGBA'); a = im.getchannel('A').point(lambda v: 255 if v > 8 else 0); im = im.crop(a.getbbox()); im = im.resize((w, round(w * im.height / im.width)), Image.LANCZOS)
    im.save(f'{out}/{k}.avif', quality=44, speed=2); im.save(f'{out}/{k}.webp', quality=80, alpha_quality=88, method=6); print(k, im.size, os.path.getsize(f'{out}/{k}.avif'), os.path.getsize(f'{out}/{k}.webp'))
