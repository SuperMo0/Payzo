# The small things that float on the first screen: coins, a note, and what people pay for. All drawn by code, nothing copied.
# Blender 5.3.1 as a Python module (pip install bpy), no window needed. python scatter.py <folder> <size> <samples> [names...]
# glyphs.json: outlines of the lira sign from Readex Pro (outlines.py); note-*.png: made by note.py
import bpy, bmesh, sys, math, json, os
from mathutils import Vector, Euler
D = os.path.dirname(os.path.abspath(__file__)); OUT, SZ, SPP, WANT = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), sys.argv[4:]
G = json.load(open(D + '/glyphs.json')); pi = math.pi
def srgb(h):
    h = h.lstrip('#'); c = [int(h[i:i+2], 16) / 255 for i in (0, 2, 4)]; return tuple((x / 12.92 if x <= .04045 else ((x + .055) / 1.055) ** 2.4) for x in c) + (1,)
COL = {'orange': '#F2621A', 'night': '#1E2C92', 'navy': '#101A66', 'sky': '#9DB5FF', 'light': '#D3DEFF', 'coffee': '#230B04'}
link = lambda o: (S.collection.objects.link(o), o)[1]
def area(loc, size, power, col, sy=None, gl=True):
    d = bpy.data.lights.new('a', 'AREA'); d.energy = power; d.size = size; d.color = srgb(col)[:3]
    if sy: d.shape = 'RECTANGLE'; d.size_y = sy
    o = link(bpy.data.objects.new('a', d)); o.location = loc; o.rotation_euler = (-Vector(loc)).to_track_quat('-Z', 'Y').to_euler(); o.visible_glossy = gl
def scene():
    global S; bpy.ops.wm.read_factory_settings(use_empty=True); S = bpy.context.scene; S.render.engine = 'CYCLES'; S.cycles.device = 'CPU'; S.cycles.samples = SPP; S.cycles.use_denoising = True; S.cycles.max_bounces = 6
    S.render.resolution_x = S.render.resolution_y = SZ; S.view_settings.view_transform = 'Standard'; S.render.film_transparent = True; S.render.image_settings.file_format = 'PNG'; S.render.image_settings.color_mode = 'RGBA'
    w = bpy.data.worlds.new('w'); S.world = w; w.use_nodes = True; b = w.node_tree.nodes['Background']; b.inputs[0].default_value = srgb('#DCE5FF'); b.inputs[1].default_value = .55
    area((-2.8, -2.8, 4.2), 2.6, 262, '#fffaf4', 2.0); area((3.4, -2.4, .8), 1.2, 40, '#ffffff', 3); area((0, -5, -1.8), 4, 40, '#dfe7ff', None, False); area((1.5, 2.8, 2.2), 2.6, 130, '#c9d4ff')
    c = bpy.data.cameras.new('c'); c.lens = 88; cam = link(bpy.data.objects.new('c', c)); cam.location = (0, -8.2, 1.5); cam.rotation_euler = (-Vector(cam.location)).to_track_quat('-Z', 'Y').to_euler(); S.camera = cam
def matt(k, rough=.58, coat=.06):
    m = bpy.data.materials.new(k); m.use_nodes = True; b = m.node_tree.nodes['Principled BSDF']; b.inputs['Base Color'].default_value = srgb(COL.get(k, k)); b.inputs['Roughness'].default_value = rough; b.inputs['Coat Weight'].default_value = coat; b.inputs['Coat Roughness'].default_value = .2; b.inputs['Specular IOR Level'].default_value = .3; return m
def mesh(name, v, f, m, smooth=40):
    me = bpy.data.meshes.new(name); me.from_pydata(v, [], f); me.validate(); o = link(bpy.data.objects.new(name, me)); me.materials.append(m)
    bm = bmesh.new(); bm.from_mesh(me); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.to_mesh(me); bm.free()
    if smooth: bpy.ops.object.select_all(action='DESELECT'); bpy.context.view_layer.objects.active = o; o.select_set(True); bpy.ops.object.shade_smooth_by_angle(angle=math.radians(smooth))
    return o
def lathe(prof, m, n=128, ridge=0, smooth=40):   # prof: (radius, height). ridge: the outermost points get a ribbed edge
    R = max(r for r, _ in prof); v = []; f = []; k = len(prof)
    for i in range(n):
        a = 2 * pi * i / n; d = .036 * (i // 2 % 2) if ridge else 0
        for r, z in prof: q = r - (d if r > R - .012 else 0); v.append((q * math.cos(a), q * math.sin(a), z))
    for i in range(n):
        for j in range(k - 1): a, b = i * k + j, (i + 1) % n * k + j; f.append((a, b, b + 1, a + 1))
    return mesh('l', v, f, m, smooth)
def tube(pts, r, m, cyc=False, res=10):
    c = bpy.data.curves.new('t', 'CURVE'); c.dimensions = '3D'; c.bevel_depth = r; c.bevel_resolution = res; c.use_fill_caps = True; s = c.splines.new('POLY'); s.points.add(len(pts) - 1); s.use_cyclic_u = cyc
    for q, p in zip(s.points, pts): q.co = (*p, 1)
    o = link(bpy.data.objects.new('t', c)); c.materials.append(m); s.use_smooth = True; return o
def shape(loops, m, ex, bv=.02, k=1):   # a flat outline, made thick and soft; lies in x-y
    c = bpy.data.curves.new('s', 'CURVE'); c.dimensions = '2D'; c.fill_mode = 'BOTH'; c.extrude = ex; c.bevel_depth = bv; c.bevel_resolution = 5; c.offset = -bv * .6
    for L in loops:
        s = c.splines.new('POLY'); s.points.add(len(L) - 1); s.use_cyclic_u = True
        for q, (x, y) in zip(s.points, L): q.co = (x * k, y * k, 0, 1)
    o = link(bpy.data.objects.new('s', c)); c.materials.append(m); return o
def box(w, d, h, m, bv=.08, seg=6, loc=(0, 0, 0), taper=0):
    v = [(x * w / 2 * (1 - (taper if z < 0 else 0)), y * d / 2 * (1 - (taper if z < 0 else 0)), z * h / 2) for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]; o = mesh('b', v, [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)], m, 0); o.location = loc
    b = o.modifiers.new('b', 'BEVEL'); b.width = bv; b.segments = seg; o.data.polygons.foreach_set('use_smooth', [True] * len(o.data.polygons)); o.modifiers.new('w', 'WEIGHTED_NORMAL'); return o
def group(rot, k=1, loc=(0, 0, 0)):
    r = link(bpy.data.objects.new('g', None))
    for o in list(S.collection.objects):
        if o.type in ('MESH', 'CURVE') and o.parent is None: o.parent = r
    r.rotation_euler = Euler([math.radians(a) for a in rot], 'XYZ'); r.scale = (k,) * 3; r.location = loc
# --- money
def coin(c, relief, rot, k=1.0):
    t = .18; p = [(0, t - .06), (.70, t - .06), (.735, t - .05), (.765, t), (.89, t), (.94, t - .02), (.98, t - .055)]
    lathe(p + [(1, t - .068), (1, -t + .068)] + [(r, -z) for r, z in reversed(p)], matt(c), 192, 1, 28)
    for s in (1, -1):
        for l in G['lira']: g = shape([l], matt(relief), .035, .016, 1.06); g.location.z = s * (t - .035); g.rotation_euler = (0 if s > 0 else pi, 0, 0)
    group(rot, k)
def note(img, rot, k=.94, amp=.24, ph=.5):
    N, M, L, H = 90, 40, 2.5, 1.18; v = []; f = []; x = z = 0; pts = []
    for i in range(N + 1): a = amp * 4.6 * math.cos(2 * pi * i / N * .92 + ph); pts.append((x, z)); x += math.cos(a) * L / N; z += math.sin(a) * L / N
    cx, cz = sum(p[0] for p in pts) / len(pts), sum(p[1] for p in pts) / len(pts)
    for i, (px, pz) in enumerate(pts):
        for j in range(M + 1): v.append((px - cx, (j / M - .5) * H + .05 * math.sin(3 * i / N), pz - cz + .05 * (j / M - .5) * math.sin(5 * i / N)))
    for i in range(N):
        for j in range(M): a = i * (M + 1) + j; f.append((a, a + M + 1, a + M + 2, a + 1))
    m = matt('light', .6, .05); o = mesh('n', v, f, m, 0); o.data.polygons.foreach_set('use_smooth', [True] * len(o.data.polygons)); uv = o.data.uv_layers.new(name='u')
    for l in o.data.loops: i, j = divmod(l.vertex_index, M + 1); uv.data[l.index].uv = (i / N, j / M)
    T = m.node_tree; t = T.nodes.new('ShaderNodeTexImage'); t.image = bpy.data.images.load(f'{D}/note-{img}.png'); b = T.nodes['Principled BSDF']; T.links.new(t.outputs[0], b.inputs['Base Color']); T.links.new(t.outputs[1], b.inputs['Alpha']); group(rot, k)
# --- what people pay for
def arc(cx, cz, r, a0, a1, n=40, ry=1): return [(cx + r * math.cos(math.radians(a0 + (a1 - a0) * i / n)), cz + r * ry * math.sin(math.radians(a0 + (a1 - a0) * i / n))) for i in range(n + 1)]
def cup():
    m = matt('light'); lathe([(0, -.52), (.34, -.52), (.38, -.47), (.40, -.40), (.56, -.22), (.68, .05), (.73, .42), (.755, .46), (.735, .49), (.70, .47), (.66, .2), (.5, -.2), (0, -.34)], m, 128, 0, 60)
    lathe([(0, .30), (.685, .30)], matt('coffee', .5, 0), 96); lathe([(0, -.60), (.5, -.60), (.8, -.55), (1.16, -.38), (1.19, -.34), (1.16, -.31), (.8, -.46), (.4, -.50), (0, -.50)], matt('night'), 128, 0, 60)
    tube([(x, 0, z) for x, z in arc(.70, .03, .33, -112, 92, 40, .95)], .085, m); group((9, 0, -24), .98, (-.04, 0, .06))
def bag():
    box(1.3, .62, 1.34, matt('sky'), .05, 5, (0, 0, -.28), .07); box(1.16, .48, .02, matt('night'), .005, 2, (0, 0, .395))
    for y in (-.312, .312): tube([(-.3, y, .2), (-.3, y, .55)] + [(x, y, z) for x, z in arc(0, .55, .3, 180, 0, 30, 1.25)] + [(.3, y, .2)], .055, matt('navy'))
    for x in (-.3, .3): o = lathe([(0, .02), (.07, .02), (.085, 0), (0, 0)], matt('navy'), 40); o.rotation_euler = (pi / 2, 0, 0); o.location = (x, -.335, .22)
    group((5, 0, -30), .98)
def gift():
    n = matt('night'); p = matt('light'); box(1.24, 1.24, .92, n, .07, 6, (0, 0, -.32)); box(1.38, 1.38, .34, n, .07, 6, (0, 0, .23)); box(.3, 1.26, .94, p, .02, 3, (0, 0, -.32)); box(1.26, .3, .94, p, .02, 3, (0, 0, -.32)); box(.3, 1.41, .37, p, .03, 3, (0, 0, .23)); box(1.41, .3, .37, p, .03, 3, (0, 0, .23))
    for s in (-1, 1):   # the bow: two loops of a wide band
        v = []; f = []
        for i in range(49): t = 2 * pi * i / 48; w = .11 + .09 * (1 - math.cos(t)) / 2; x = s * .36 * (1 - math.cos(t)); z = .43 + .30 * math.sin(t) * (1 if t < pi else .25) + .07 * (1 - math.cos(t)); v += [(x, -w, z), (x, w, z)]
        for i in range(48): f.append((2 * i, 2 * i + 1, 2 * i + 3, 2 * i + 2))
        o = mesh('w', v, f, p, 0); o.data.polygons.foreach_set('use_smooth', [True] * len(o.data.polygons)); q = o.modifiers.new('s', 'SOLIDIFY'); q.thickness = .06; q.offset = 0; o.rotation_euler = (0, 0, math.radians(24 * s))
    box(.24, .24, .2, p, .08, 6, (0, 0, .5)); group((8, 0, -32), .88, (0, 0, .02))
def key():
    m = matt('night'); a = math.asin(.13 / .52); head = [(.52 * math.cos(t), .52 + .52 * math.sin(t)) for t in [(-pi / 2 + a) + (2 * pi - 2 * a) * i / 70 for i in range(71)]]; eye = [(.23 * math.cos(-2 * pi * i / 60), .60 + .23 * math.sin(-2 * pi * i / 60)) for i in range(60)]
    shape([head + [(-.13, -1.12), (-.06, -1.2), (.08, -1.2), (.13, -1.14), (.13, -1.06), (.40, -1.06), (.44, -1.02), (.44, -.86), (.40, -.82), (.25, -.82), (.25, -.70), (.36, -.70), (.40, -.66), (.40, -.52), (.36, -.48), (.13, -.48)], eye], m, .09, .055)
    o = tube([(.42 * math.cos(2 * pi * i / 80), .98 + .42 * math.sin(2 * pi * i / 80), 0) for i in range(80)], .055, matt('sky'), True); o.location = (0, 0, 0); o.rotation_euler = (0, math.radians(58), 0)
    group((74, -40, -24), .84, (0, 0, -.06))
def van():
    c = matt('light'); o = matt('sky'); n = matt('navy', .25, .5); w = matt('#141B4D', .7, 0); p = matt('light')
    prof = [(-1.12, -.42), (1.14, -.42), (1.18, -.36), (1.18, -.02), (1.1, .10), (.86, .56), (.74, .64), (-1.02, .64), (-1.14, .54), (-1.18, -.02), (-1.18, -.36)]
    def slab(pts, m, d, bv, y=0): b = shape([pts], m, d, bv); b.rotation_euler = (pi / 2, 0, 0); b.location.y = y; return b
    slab(prof, c, .46, .1); slab([(-1.2, -.44), (1.2, -.44), (1.2, -.05), (-1.2, -.05)], o, .475, .1)
    for y in (-.565, .565):
        for a, b in ((-1.0, -.52), (-.42, .06)): slab([(a, .12), (b, .12), (b, .5), (a, .5)], n, .012, .012, y)
        slab([(.16, .12), (.9, .12), (.72, .5), (.16, .5)], n, .012, .012, y)
        for x in (-.68, .68):
            t = lathe([(0, .10), (.12, .10), (.14, .08), (.15, .06), (.24, .07), (.28, .03), (.28, -.09), (.24, -.13), (0, -.13)], w, 72); h = lathe([(0, .125), (.10, .125), (.13, .10), (.13, .0)], p, 48)
            for q in (t, h): q.rotation_euler = (pi / 2 if y < 0 else -pi / 2, 0, 0); q.location = (x, y, -.46)
    mesh('f', [(1.235, -.4, .13), (1.235, .4, .13), (1.03, .38, .55), (1.03, -.38, .55)], [(0, 1, 2, 3)], n, 0)
    for y in (-.36, .36): l = lathe([(0, .05), (.07, .05), (.09, .02), (.09, -.04)], matt('orange'), 40); l.rotation_euler = (0, pi / 2, 0); l.location = (1.28, y, -.2)
    group((7, 0, -34), .84, (0, 0, .02))
THINGS = {'coin-orange': lambda: coin('orange', '#FFB489', (62, -16, -22)), 'coin-night': lambda: coin('night', 'sky', (80, 28, 52)), 'coin-light': lambda: coin('light', 'night', (26, 14, 20)), 'coin-sky': lambda: coin('sky', 'navy', (56, 24, 26)),
          'note': lambda: note('sky', (52, 14, -20)), 'cup': cup, 'bag': bag, 'gift': gift, 'key': key, 'van': van}
for k in WANT or THINGS: scene(); THINGS[k](); S.render.filepath = f'{OUT}/{k}.png'; bpy.ops.render.render(write_still=True); print('DONE', k, flush=True)
