# Turns the four renders into the pictures of the app. Needs Pillow 11.3 or newer and numpy.
# python finish.py <folder with r-light-noball.png, r-light-ball.png, and so on> [folder for the result]
import sys, os
import numpy as np
from PIL import Image
src, out = sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else os.path.dirname(os.path.abspath(__file__))
SHADOW = {'light': ((28, 40, 110), .72)}   # its colour, and how strong it is
def save(im, name, q):
    im.save(f'{out}/{name}.avif', quality=50, speed=2); im.save(f'{out}/{name}.webp', quality=82, alpha_quality=92, method=6)
    print(name, im.size, {e: os.path.getsize(f'{out}/{name}.{e}') for e in ('avif', 'webp')})
for mode in ('light', 'dark'):
    im = np.array(Image.open(f'{src}/r-{mode}-noball.png').convert('RGBA')).astype(float); rgb, a = im[..., :3], im[..., 3]; h, w = a.shape
    if mode in SHADOW:                                   # Blender's shadow is black and see-through: give it the ground's colour
        tint, strong = SHADOW[mode]; sh = (rgb.max(-1) < 12) & (a < 247); rgb[sh] = tint; a[sh] *= strong
        yy, xx = np.mgrid[0:h, 0:w]; a *= np.clip(np.minimum.reduce([xx / 60, (w - 1 - xx) / 150, (h - 1 - yy) / 60]), 0, 1) ** 1.5
        lo = a < 14; a[lo] *= np.clip((a[lo] - 3) / 11, 0, 1); rgb[a == 0] = tint
    save(Image.fromarray(np.dstack([rgb, a]).clip(0, 255).astype('uint8')).resize((640, 576), Image.LANCZOS), f'letters-{mode}', 62)
    save(Image.open(f'{src}/r-{mode}-ball.png').convert('RGBA').crop((543, 124, 754, 335)).resize((170, 170), Image.LANCZOS), f'ball-{mode}', 62)
