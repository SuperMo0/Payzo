# The logo's two letters as soft, matt objects. Made with Blender 5.3.1 as a Python module (pip install bpy); no window needed, 2 to 4 minutes a picture.
# python letters.py <light|dark> <picture.png> 1000 900 140 <noball|ball>   then: python finish.py <folder of the pictures>
# letters.json holds the outline of both letters: points on the 100-unit grid of the logo.
import bpy, sys, math, json, os
from mathutils import Vector
D = os.path.dirname(os.path.abspath(__file__))
mode, out, W, H, SPP = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4]), int(sys.argv[5]); part = sys.argv[6] if len(sys.argv) > 6 else 'all'
bpy.ops.wm.read_factory_settings(use_empty=True); S = bpy.context.scene
S.render.engine = 'CYCLES'; S.cycles.device = 'CPU'; S.cycles.samples = SPP; S.cycles.use_denoising = True; S.cycles.max_bounces = 8
S.render.resolution_x, S.render.resolution_y = W, H; S.view_settings.view_transform = 'Standard'; S.render.film_transparent = True
S.render.image_settings.file_format = 'PNG'; S.render.image_settings.color_mode = 'RGBA'
link = lambda o: (S.collection.objects.link(o), o)[1]
def srgb(h):
    h = h.lstrip('#'); c = [int(h[i:i+2], 16) / 255 for i in (0, 2, 4)]
    return tuple((x / 12.92 if x <= .04045 else ((x + .055) / 1.055) ** 2.4) for x in c) + (1,)
def enamel(name, col, rough=.32, coat=.7, sub=None):
    m = bpy.data.materials.new(name); m.use_nodes = True; b = m.node_tree.nodes['Principled BSDF']
    b.inputs['Base Color'].default_value = srgb(col); b.inputs['Roughness'].default_value = rough; b.inputs['Coat Weight'].default_value = coat; b.inputs['Coat Roughness'].default_value = .06; b.inputs['Coat IOR'].default_value = 1.45
    return m
def area(loc, tgt, size, power, col, sy=None, gl=True):
    d = bpy.data.lights.new('a', 'AREA'); d.energy = power; d.size = size; d.color = srgb(col)[:3]
    if sy: d.shape = 'RECTANGLE'; d.size_y = sy
    o = link(bpy.data.objects.new('a', d)); o.location = loc; o.rotation_euler = (Vector(tgt) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler(); o.visible_glossy = gl; return o
dark = mode == 'dark'
P = json.load(open(D + '/letters.json'))
root = link(bpy.data.objects.new('root', None))
def letter(sub, m, y=0, ex=.13, bv=.115):
    c = bpy.data.curves.new('l', 'CURVE'); c.dimensions = '2D'; c.fill_mode = 'BOTH'
    for pts in sub:
        s = c.splines.new('POLY'); s.points.add(len(pts) - 1); s.use_cyclic_u = True
        for q, (x, yy) in zip(s.points, pts): q.co = ((x - 50) / 50, (50 - yy) / 50, 0, 1)
    c.extrude = ex; c.bevel_depth = bv; c.bevel_resolution = 8; c.offset = -bv
    o = link(bpy.data.objects.new('l', c)); o.rotation_euler = (math.pi / 2, 0, 0); o.location.y = y; o.parent = root; c.materials.append(m)
    bpy.context.view_layer.update(); bpy.ops.object.select_all(action='DESELECT'); bpy.context.view_layer.objects.active = o; o.select_set(True); bpy.ops.object.convert(target='MESH'); o = bpy.context.object
    o.data.polygons.foreach_set('use_smooth', [True] * len(o.data.polygons)); mo = o.modifiers.new('w', 'WEIGHTED_NORMAL'); mo.keep_sharp = False; return o
navy = enamel('navy', '#141F7A' if not dark else '#3A4CD0', .55, .12); org = enamel('org', '#F2621A', .52, .14); crm = enamel('crm', '#FFD9BE' if not dark else '#FFE3CE', .5, .16)
waw = letter(P[0], navy); zay = letter(P[1], org)
bpy.ops.mesh.primitive_uv_sphere_add(segments=96, ring_count=48, radius=.34, location=((81.5 - 50) / 50, 0, (50 - 22) / 50)); ball = bpy.context.object; bpy.ops.object.shade_smooth(); ball.data.materials.append(crm); ball.parent = root
root.rotation_euler = (0, 0, math.radians(-22))
w = bpy.data.worlds.new('w'); S.world = w; w.use_nodes = True; bg = w.node_tree.nodes['Background']; bg.inputs[0].default_value = srgb('#DCE5FF' if not dark else '#2A3380'); bg.inputs[1].default_value = .42 if not dark else .5
if not dark:
    bpy.ops.mesh.primitive_plane_add(size=40, location=(0, 0, -1.22)); f = bpy.context.object; f.is_shadow_catcher = True
area((-2.8, -2.6, 4.2), (0, 0, 0), 1.5, 290 if not dark else 400, '#fff6ec', 1.1)          # the sun, one source from the upper left
area((3.4, -2.4, 1.0), (0, 0, 0),   .5, 40, '#ffffff' if not dark else '#8fa4ff', 3.0)        # a window on the right, for the edge
area((0, -5, -1.4), (0, 0, 0), 4, 40, '#ffd9bd' if not dark else '#ff9a5c', None, False)     # light coming back from the floor
if dark: area((1.5, 2.8, 2.2), (0, 0, 0), 2.6, 260, '#7f93ff')
if part == 'noball': ball.hide_render = True
if part == 'ball':
    for o in (waw, zay): o.hide_render = True
    if not dark: f.hide_render = True
cd = bpy.data.cameras.new('c'); cd.lens = 88; cd.shift_x = .03; cd.shift_y = -.03; cam = link(bpy.data.objects.new('c', cd)); cam.location = (0, -8.2, 1.5); cam.rotation_euler = (Vector((0, 0, -.12)) - Vector(cam.location)).to_track_quat('-Z', 'Y').to_euler(); S.camera = cam
S.render.filepath = out; bpy.ops.render.render(write_still=True)
