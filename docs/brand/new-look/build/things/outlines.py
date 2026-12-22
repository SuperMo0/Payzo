# the letters of "ل.س" as outlines, from Readex Pro Bold (SIL Open Font License 1.1). python outlines.py <ReadexPro-700.ttf>
import sys, json, os
from fontTools.ttLib import TTFont
from fontTools.pens.recordingPen import DecomposingRecordingPen
f = TTFont(sys.argv[1]); gs = f.getGlyphSet(); cm = f.getBestCmap(); L = []; x = 0
def flat(g, dx):
    p = DecomposingRecordingPen(gs); gs[g].draw(p); out = []; cur = []
    for op, a in p.value:
        if op == 'moveTo': cur = [a[0]]
        elif op == 'lineTo': cur.append(a[0])
        elif op == 'qCurveTo':
            pts = list(a); p0 = cur[-1]
            for i, c in enumerate(pts[:-1]):
                e = pts[-1] if i == len(pts) - 2 else ((c[0] + pts[i + 1][0]) / 2, (c[1] + pts[i + 1][1]) / 2)
                for t in [k / 8 for k in range(1, 9)]: cur.append(((1 - t) ** 2 * p0[0] + 2 * t * (1 - t) * c[0] + t * t * e[0], (1 - t) ** 2 * p0[1] + 2 * t * (1 - t) * c[1] + t * t * e[1]))
                p0 = e
        elif op == 'curveTo':
            p0 = cur[-1]; c1, c2, e = a
            for t in [k / 10 for k in range(1, 11)]: cur.append(tuple((1 - t) ** 3 * p0[i] + 3 * t * (1 - t) ** 2 * c1[i] + 3 * t * t * (1 - t) * c2[i] + t ** 3 * e[i] for i in (0, 1)))
        elif op == 'closePath':
            if len(cur) > 1 and abs(cur[0][0] - cur[-1][0]) + abs(cur[0][1] - cur[-1][1]) < 1: cur = cur[:-1]
            out.append([(q[0] + dx, q[1]) for q in cur])
    return out
for ch in 'س.ل': g = cm[ord(ch)]; L += flat(g, x); x += gs[g].width   # read from the right, so س comes first from the left
X = [p[0] for l in L for p in l]; Y = [p[1] for l in L for p in l]; w = max(X) - min(X); cx, cy = (max(X) + min(X)) / 2, (max(Y) + min(Y)) / 2
json.dump({'lira': [[[round((a - cx) / w, 4), round((b - cy) / w, 4)] for a, b in l] for l in L]}, open(os.path.dirname(os.path.abspath(__file__)) + '/glyphs.json', 'w')); print(len(L), 'loops, height', round((max(Y) - min(Y)) / w, 3))
