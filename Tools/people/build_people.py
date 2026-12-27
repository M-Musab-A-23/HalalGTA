"""Margalla Drive people: fictional, detailed figures in everyday Islamabad dress.

    blender -b --python Tools/people/build_people.py

Each person is a set of separate parts, each with its origin on its joint, so Unity can walk them
by swinging the joints (no skeleton or skinning):

    Person_<Name>                 empty at the feet, +Y forward
      Hips                        pelvis + the kameez skirt (static while walking)
        Torso                     chest, kameez top, collar and buttons, waistcoat / shawl / bag
          Head                    face (eyes, brows, nose, lips, ears), hair, beard, cap or dupatta
          UpperArm_L/R > LowerArm_L/R (sleeve, cuff, hand with fingers)
        Thigh_L/R > Shin_L/R      shalwar leg with folds, gathered cuff, foot in a sandal or shoe

Every part also gets a child "<Part>_LOD1" (about a fifth of the triangles) for people further away;
Unity's PersonLods puts the two into a LODGroup. The joint names and pivots are the same as the
first, low-detail set, so PersonRig and everything that walks them are unchanged.

Writes Assets/Art/People/<Name>.fbx, Blender/People/People.blend, and checks:
Verification/People/lineup.png, walk_pose.png (joints swung, to prove the pivots) and faces.png.
"""
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "Tools", "vehicles"))
import vkit_materials as M  # noqa: E402
import vkit_stage as S  # noqa: E402

TAU = 2 * math.pi
LOD1_RATIO = 0.22


def mat(name, rgb, rough=0.8):
    return M.simple(name, rgb, roughness=rough)


# ------------------------------------------------------------------ geometry helpers
def _assign(faces, mi):
    for f in faces:
        f.material_index = mi


def loft(bm, rings, seg=24, mi=0, x=0.0, y=0.0, cap_bottom=True, cap_top=True, fold=None, keep=None):
    """Loft of rings [(z, rx, ry[, ox, oy])] bottom to top, around (x, y).

    fold(theta, z) -> radius factor adds drape; keep(theta, z) -> False leaves that quad out (openings).
    theta = 0 points to +X, pi/2 to +Y (the front)."""
    loops = []
    for r in rings:
        z, rx, ry = r[0], r[1], r[2]
        ox, oy = (r[3], r[4]) if len(r) > 3 else (0.0, 0.0)
        ring = []
        for k in range(seg):
            t = TAU * k / seg
            f = fold(t, z) if fold else 1.0
            ring.append(bm.verts.new((x + ox + rx * f * math.cos(t), y + oy + ry * f * math.sin(t), z)))
        loops.append(ring)
    faces = []
    for i, (a, b) in enumerate(zip(loops, loops[1:])):
        zc = (rings[i][0] + rings[i + 1][0]) / 2
        for k in range(seg):
            if keep and not keep(TAU * (k + 0.5) / seg, zc):
                continue
            faces.append(bm.faces.new((a[k], a[(k + 1) % seg], b[(k + 1) % seg], b[k])))
    if cap_bottom:
        faces.append(bm.faces.new(list(reversed(loops[0]))))
    if cap_top:
        faces.append(bm.faces.new(loops[-1]))
    _assign(faces, mi)
    return loops


def ellipsoid(bm, c, r, mi=0, seg=16, rings=10, deform=None, keep=None, rot=None):
    """Ellipsoid at c with radii r. deform(d) -> Vector scale for the unit direction d;
    keep(d) -> False removes that vertex (open shells); rot: Matrix applied before moving to c."""
    res = bmesh.ops.create_uvsphere(bm, u_segments=seg, v_segments=rings, radius=1.0)
    verts = res["verts"]
    faces = {f for v in verts for f in v.link_faces}
    _assign(faces, mi)
    drop = []
    for v in verts:
        d = v.co.normalized() if v.co.length > 0 else Vector((0, 0, 1))
        sc = deform(d) if deform else Vector((1, 1, 1))
        p = Vector((v.co.x * r[0] * sc[0], v.co.y * r[1] * sc[1], v.co.z * r[2] * sc[2]))
        if rot is not None:
            p = rot @ p
        if keep and not keep(d):
            drop.append(v)
        v.co = Vector(c) + p
    if drop:
        bmesh.ops.delete(bm, geom=drop, context="VERTS")
    return verts


def limb(bm, pts, radii, seg=8, mi=0):
    """Tube through points with a radius at each point, capped with small domes (fingers, straps)."""
    loops = []
    n = len(pts)
    for i, (p, r) in enumerate(zip(pts, radii)):
        p = Vector(p)
        d = (Vector(pts[min(i + 1, n - 1)]) - Vector(pts[max(i - 1, 0)])).normalized()
        a = d.orthogonal().normalized()
        b = d.cross(a).normalized()
        loops.append([bm.verts.new(p + r * (math.cos(TAU * k / seg) * a + math.sin(TAU * k / seg) * b)) for k in range(seg)])
    faces = []
    for la, lb in zip(loops, loops[1:]):
        for k in range(seg):
            faces.append(bm.faces.new((la[k], la[(k + 1) % seg], lb[(k + 1) % seg], lb[k])))
    for ring, p, q, r in ((loops[0], pts[0], pts[1], radii[0]), (loops[-1], pts[-1], pts[-2], radii[-1])):
        tip = bm.verts.new(Vector(p) + (Vector(p) - Vector(q)).normalized() * r * 0.8)
        for k in range(seg):
            faces.append(bm.faces.new((ring[k], ring[(k + 1) % seg], tip)))
    _assign(faces, mi)


def box(bm, c, size, mi=0, bevel=0.0):
    res = bmesh.ops.create_cube(bm, size=1.0)
    verts = res["verts"]
    for v in verts:
        v.co = Vector((c[0] + v.co.x * size[0], c[1] + v.co.y * size[1], c[2] + v.co.z * size[2]))
    faces = {f for v in verts for f in v.link_faces}
    _assign(faces, mi)
    if bevel > 0:
        edges = list({e for f in faces for e in f.edges})
        bmesh.ops.bevel(bm, geom=edges, offset=bevel, segments=2, affect="EDGES", profile=0.5)
        for f in bm.faces:
            if f.material_index == 0 and all(v in verts for v in f.verts):
                f.material_index = mi


def shell(bm, build, thickness, mi):
    """Build an open surface in a scratch bmesh, give it thickness (cloth, hair), copy it in."""
    tmp = bmesh.new()
    build(tmp)
    bmesh.ops.recalc_face_normals(tmp, faces=tmp.faces)
    bmesh.ops.solidify(tmp, geom=list(tmp.faces), thickness=thickness)
    me = bpy.data.meshes.new("_tmp")
    tmp.to_mesh(me)
    tmp.free()
    for p in me.polygons:
        p.material_index = mi
    bm.from_mesh(me)
    bpy.data.meshes.remove(me)


def drape(amp, waves, phase=0.0, z0=None, z1=None):
    """Cloth folds: a radius factor that grows from z0 (none) to z1 (full amplitude)."""
    def f(t, z):
        k = 1.0
        if z0 is not None and z1 is not None:
            k = min(1.0, max(0.0, (z - z0) / (z1 - z0)))
        return 1.0 + amp * k * (0.75 * math.sin(waves * t + phase) + 0.25 * math.sin(2 * waves * t + 1.7 + phase))
    return f


def part(name, col, mats, pivot, build, parent=None):
    """Mesh built in figure space by build(bm); origin moved to the joint pivot; plus a decimated LOD1 child."""
    bm = bmesh.new()
    build(bm)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0002)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    me.transform(Matrix.Translation(-Vector(pivot)))
    for m in mats:
        me.materials.append(m)
    for p in me.polygons:
        p.use_smooth = True
    ob = bpy.data.objects.new(name, me)
    col.objects.link(ob)
    # Parts only translate relative to each other, so the local position is simply the pivot minus
    # the parent's pivot. (Using parent.matrix_world here read a stale matrix and doubled offsets.)
    ob["pivot"] = list(pivot)
    if parent is not None:
        ob.parent = parent
        ob.matrix_parent_inverse = Matrix.Identity(4)
        ob.location = Vector(pivot) - Vector(parent.get("pivot", (0, 0, 0)))
    else:
        ob.location = pivot

    # LOD1: a decimated copy sitting exactly on the part (a child at the origin, so it swings with it)
    lo_me = me.copy()
    lo_me.name = name + "_LOD1"
    lo = bpy.data.objects.new(name + "_LOD1", lo_me)
    col.objects.link(lo)
    lo.parent = ob
    lo.matrix_parent_inverse = Matrix.Identity(4)
    dec = lo.modifiers.new("Decimate", "DECIMATE")
    dec.ratio = LOD1_RATIO
    dec.use_collapse_triangulate = True
    deps = bpy.context.evaluated_depsgraph_get()
    baked = bpy.data.meshes.new_from_object(lo.evaluated_get(deps))
    lo.modifiers.clear()
    lo.data = baked
    baked.name = name + "_LOD1"
    bpy.data.meshes.remove(lo_me)
    lo["lod1"] = True
    return ob


# ------------------------------------------------------------------ people
# s = scale; skin; kameez (tunic); shalwar (trousers); trim (neckline / cuff embroidery);
# extras: waistcoat / shawl / dupatta / cap / bag; beard / moustache; hair colour and style
PEOPLE = {
    "Man_WhiteWaistcoat": dict(s=1.00, skin=(0.42, 0.27, 0.18), kameez=(0.86, 0.85, 0.80), shalwar=(0.86, 0.85, 0.80),
                               trim=(0.78, 0.77, 0.72), waistcoat=(0.08, 0.08, 0.09), cap=(0.85, 0.83, 0.76),
                               hair=(0.05, 0.04, 0.04), beard="full", seed=11),
    "Man_SkyBlue":        dict(s=0.98, skin=(0.50, 0.33, 0.22), kameez=(0.46, 0.62, 0.74), shalwar=(0.46, 0.62, 0.74),
                               trim=(0.40, 0.55, 0.67), hair=(0.06, 0.05, 0.04), beard="moustache", seed=12),
    "Man_BeigeShawl":     dict(s=1.02, skin=(0.36, 0.23, 0.15), kameez=(0.72, 0.64, 0.50), shalwar=(0.72, 0.64, 0.50),
                               trim=(0.64, 0.56, 0.43), shawl=(0.33, 0.22, 0.15), hair=(0.30, 0.29, 0.28),
                               beard="grey", seed=13),
    "Woman_Maroon":       dict(s=0.94, skin=(0.55, 0.37, 0.26), kameez=(0.45, 0.07, 0.12), shalwar=(0.80, 0.74, 0.62),
                               trim=(0.80, 0.62, 0.25), dupatta=(0.88, 0.82, 0.70), long=True, seed=14),
    "Woman_Navy":         dict(s=0.93, skin=(0.47, 0.30, 0.20), kameez=(0.12, 0.17, 0.33), shalwar=(0.12, 0.17, 0.33),
                               trim=(0.85, 0.85, 0.82), dupatta=(0.92, 0.92, 0.90), long=True, seed=15),
    "Schoolboy":          dict(s=0.78, skin=(0.48, 0.31, 0.21), kameez=(0.93, 0.93, 0.92), shalwar=(0.45, 0.46, 0.48),
                               trim=(0.90, 0.90, 0.89), bag=(0.10, 0.22, 0.45), hair=(0.05, 0.04, 0.04),
                               shirt=True, shoes=True, seed=16),
}


def build_person(name, p, col):
    s = p["s"]
    rnd = random.Random(p["seed"])

    def Z(v):
        return v * s

    skin = mat("Skin " + name, p["skin"], 0.55)
    lips = mat("Lips " + name, tuple(c * 0.72 for c in p["skin"]), 0.45)
    kameez = mat("Kameez " + name, p["kameez"])
    shalwar = mat("Shalwar " + name, p["shalwar"])
    trim = mat("Trim " + name, p["trim"], 0.6)
    hair = mat("Hair " + name, p.get("hair", (0.05, 0.04, 0.04)), 0.75)
    beard_col = (0.40, 0.39, 0.37) if p.get("beard") == "grey" else p.get("hair", (0.05, 0.04, 0.04))
    beard = mat("Beard " + name, beard_col, 0.85)
    eye_white = mat("Eye white", (0.86, 0.84, 0.80), 0.25)
    iris = mat("Iris dark", (0.06, 0.04, 0.03), 0.15)
    sole = mat("Sandal sole", (0.09, 0.06, 0.04), 0.7)
    strap = mat("Sandal strap", (0.30, 0.17, 0.08), 0.55)
    button = mat("Button pearl", (0.80, 0.78, 0.72), 0.3)
    shoe = mat("School shoe", (0.03, 0.03, 0.03), 0.3)
    sock = mat("School sock", (0.85, 0.85, 0.85), 0.9)
    extra = {}
    for k in ("waistcoat", "shawl", "dupatta", "cap", "bag"):
        if k in p:
            extra[k] = mat(k.capitalize() + " " + name, p[k], 0.85 if k != "bag" else 0.6)

    root = bpy.data.objects.new("Person_" + name, None)
    col.objects.link(root)
    root["pivot"] = [0.0, 0.0, 0.0]

    hip_z, knee_z, waist_z = Z(0.92), Z(0.50), Z(1.02)
    sh_z, el_z, neck_z = Z(1.42), Z(1.13), Z(1.50)
    hem = Z(0.50) if p.get("long") else (Z(0.80) if p.get("shirt") else Z(0.62))
    ph = rnd.uniform(0, TAU)

    # ---------------------------------------------------------- Hips: pelvis + kameez skirt
    def hips(bm):
        folds = drape(0.035, 5, ph, z0=hip_z, z1=hem)
        zs = [hem, hem + Z(0.06), (hem + hip_z) / 2, hip_z - Z(0.05), waist_z]
        rings = []
        for z in zs:
            k = (z - hem) / max(0.01, waist_z - hem)
            rings.append((z, Z(0.228 - 0.05 * k), Z(0.162 - 0.035 * k)))
        loft(bm, rings, seg=48, mi=0, fold=lambda t, z: folds(t, hip_z + hem - z) if z < hip_z else 1.0)
        # hem band in the trim colour (embroidered for the women)
        loft(bm, [(hem - Z(0.004), Z(0.232), Z(0.166)), (hem + Z(0.035), Z(0.230), Z(0.164))], seg=48, mi=1,
             fold=lambda t, z: folds(t, hip_z + hem - z), cap_bottom=False, cap_top=False)
    H = part("Hips", col, [kameez, trim], (0, 0, hip_z), hips, root)

    # ---------------------------------------------------------- Torso
    tm = [kameez, trim, button]
    wi = {}
    for k in ("waistcoat", "shawl", "bag"):
        if k in p:
            wi[k] = len(tm)
            tm.append(extra[k])

    def torso(bm):
        chest = Z(1.27)
        body = [(waist_z, Z(0.165), Z(0.115)), (Z(1.12), Z(0.170), Z(0.118), 0, Z(0.004)),
                (chest, Z(0.182), Z(0.128), 0, Z(0.012)), (Z(1.36), Z(0.190), Z(0.120), 0, Z(0.006)),
                (sh_z, Z(0.186), Z(0.108)), (sh_z + Z(0.035), Z(0.120), Z(0.085)),
                (neck_z - Z(0.02), Z(0.070), Z(0.060))]
        loft(bm, body, seg=40, mi=0, fold=drape(0.01, 4, ph))
        # shoulder caps round the joint into the sleeve
        for sx in (-1, 1):
            ellipsoid(bm, (sx * Z(0.175), 0, sh_z - Z(0.025)), (Z(0.05), Z(0.058), Z(0.045)), mi=0, seg=16, rings=8)
        # band collar and front placket with three buttons
        loft(bm, [(neck_z - Z(0.03), Z(0.074), Z(0.064)), (neck_z + Z(0.005), Z(0.072), Z(0.062))], seg=24, mi=1,
             cap_bottom=False, cap_top=False)
        box(bm, (0, Z(0.124), Z(1.36)), (Z(0.018), Z(0.004), Z(0.07)), mi=1)
        for i in range(3):
            ellipsoid(bm, (0, Z(0.129), Z(1.405) - i * Z(0.045)), (Z(0.006), Z(0.003), Z(0.006)), mi=2, seg=8, rings=4)
        if "waistcoat" in p:
            m = wi["waistcoat"]
            # open V at the front from the chest up; the kameez shows through it
            def vee(t, z):
                if z < Z(1.22):
                    return True
                half = 0.12 + 0.9 * (z - Z(1.22)) / (sh_z - Z(1.22))
                return abs(((t - math.pi / 2 + math.pi) % TAU) - math.pi) > half
            loft(bm, [(waist_z - Z(0.03), Z(0.176), Z(0.128)), (Z(1.12), Z(0.18), Z(0.13), 0, Z(0.005)),
                      (chest, Z(0.192), Z(0.138), 0, Z(0.012)), (Z(1.36), Z(0.199), Z(0.130), 0, Z(0.006)),
                      (sh_z + Z(0.005), Z(0.192), Z(0.116))],
                 seg=32, mi=m, cap_bottom=False, cap_top=False, keep=vee)
            for i in range(5):
                ellipsoid(bm, (Z(0.012), Z(0.137), Z(1.21) - i * Z(0.04)), (Z(0.006), Z(0.004), Z(0.006)), mi=2, seg=8, rings=4)
            for sx in (-1, 1):   # pocket welts
                box(bm, (sx * Z(0.09), Z(0.131), Z(1.08)), (Z(0.045), Z(0.004), Z(0.006)), mi=m)
                box(bm, (sx * Z(0.09), Z(0.141), Z(1.31)), (Z(0.03), Z(0.004), Z(0.005)), mi=m)
        if "shawl" in p:
            m = wi["shawl"]

            def wrap(b):
                loft(b, [(Z(1.17), Z(0.222), Z(0.150)), (Z(1.30), Z(0.232), Z(0.150)), (sh_z + Z(0.01), Z(0.240), Z(0.142)),
                         (neck_z - Z(0.035), Z(0.085), Z(0.075))], seg=32, cap_bottom=False, cap_top=False,
                     fold=drape(0.05, 6, ph + 1.0, z0=sh_z, z1=Z(1.17)))
                # the end thrown back over the left shoulder, hanging down the back
                loft(b, [(Z(0.98), Z(0.10), Z(0.022), -Z(0.07), -Z(0.15)), (Z(1.22), Z(0.11), Z(0.024), -Z(0.08), -Z(0.158)),
                         (sh_z, Z(0.10), Z(0.03), -Z(0.11), -Z(0.13))], seg=16, cap_bottom=False, cap_top=False,
                     fold=drape(0.06, 5, ph))
            shell(bm, wrap, Z(0.008), m)
        if "bag" in p:
            m = wi["bag"]
            box(bm, (0, -Z(0.19), Z(1.22)), (Z(0.14), Z(0.065), Z(0.17)), mi=m, bevel=Z(0.025))
            box(bm, (0, -Z(0.258), Z(1.16)), (Z(0.10), Z(0.022), Z(0.08)), mi=m, bevel=Z(0.012))      # front pocket
            box(bm, (0, -Z(0.282), Z(1.19)), (Z(0.08), Z(0.003), Z(0.004)), mi=1)                       # zip
            for sx in (-1, 1):                                                                          # straps
                limb(bm, [(sx * Z(0.09), -Z(0.14), Z(1.36)), (sx * Z(0.11), -Z(0.02), sh_z + Z(0.03)),
                          (sx * Z(0.12), Z(0.12), Z(1.33)), (sx * Z(0.12), Z(0.13), Z(1.16))],
                     [Z(0.016)] * 4, seg=6, mi=m)
    T = part("Torso", col, tm, (0, 0, waist_z), torso, H)

    # ---------------------------------------------------------- Head
    hc = Vector((0, Z(0.012), Z(1.625)))
    hr = (Z(0.088), Z(0.102), Z(0.118))
    hm = [skin, lips, eye_white, iris, hair, beard, trim]
    cover = None
    if "dupatta" in p:
        cover = len(hm)
        hm.append(extra["dupatta"])
    elif "cap" in p:
        cover = len(hm)
        hm.append(extra["cap"])

    def head_shape(d):
        # narrower jaw and chin, fuller cranium at the back, flatter sides
        x, y, z = 1.0, 1.0, 1.0
        if d.z < -0.1:
            jaw = (-d.z - 0.1) / 0.9
            x -= 0.32 * jaw
            y -= 0.10 * jaw if d.y > 0 else 0.25 * jaw
        if d.y < -0.2 and d.z > -0.2:
            y += 0.06
        if d.y > 0.55 and -0.55 < d.z < -0.15:     # chin forward
            y += 0.05
        x *= 0.97 if abs(d.x) > 0.8 else 1.0
        return Vector((x, y, z))

    def head(bm):
        loft(bm, [(neck_z - Z(0.035), Z(0.052), Z(0.050), 0, Z(-0.004)), (neck_z + Z(0.07), Z(0.050), Z(0.048), 0, 0)],
             seg=16, mi=0, cap_bottom=False, cap_top=False)
        ellipsoid(bm, hc, hr, mi=0, seg=32, rings=22, deform=head_shape)
        fy = hc.y + hr[1] * 0.93
        # nose: bridge and tip, nostrils as small side bulbs
        ellipsoid(bm, (0, fy - Z(0.002), hc.z - Z(0.006)), (Z(0.009), Z(0.012), Z(0.026)), mi=0, seg=12, rings=8)
        ellipsoid(bm, (0, fy + Z(0.008), hc.z - Z(0.03)), (Z(0.013), Z(0.011), Z(0.01)), mi=0, seg=12, rings=8)
        for sx in (-1, 1):
            ellipsoid(bm, (sx * Z(0.011), fy + Z(0.002), hc.z - Z(0.033)), (Z(0.007), Z(0.007), Z(0.006)), mi=0, seg=8, rings=5)
            # eyes: white, dark iris; lids as a thin skin ring above; brows
            ex, ez = sx * Z(0.032), hc.z + Z(0.016)
            ellipsoid(bm, (ex, fy - Z(0.012), ez), (Z(0.0125), Z(0.010), Z(0.0085)), mi=2, seg=12, rings=8)
            ellipsoid(bm, (ex, fy - Z(0.003), ez), (Z(0.0058), Z(0.003), Z(0.0058)), mi=3, seg=10, rings=6)
            ellipsoid(bm, (ex, fy - Z(0.008), ez + Z(0.0075)), (Z(0.015), Z(0.009), Z(0.004)), mi=0, seg=10, rings=6)
            ellipsoid(bm, (ex + sx * Z(0.002), fy - Z(0.004), ez + Z(0.021)), (Z(0.017), Z(0.005), Z(0.0035)),
                      mi=5 if p.get("beard") == "grey" else 4, seg=10, rings=4,
                      rot=Matrix.Rotation(-sx * 0.12, 3, "Y"))
            # ears
            ellipsoid(bm, (sx * (hr[0] * 0.99), hc.y - Z(0.006), hc.z - Z(0.004)), (Z(0.012), Z(0.021), Z(0.031)), mi=0,
                      seg=12, rings=8, rot=Matrix.Rotation(sx * 0.25, 3, "Z"))
            # cheeks
            ellipsoid(bm, (sx * Z(0.042), fy - Z(0.038), hc.z - Z(0.024)), (Z(0.026), Z(0.022), Z(0.024)), mi=0, seg=12, rings=8)
        # lips
        ellipsoid(bm, (0, fy - Z(0.003), hc.z - Z(0.058)), (Z(0.021), Z(0.008), Z(0.0055)), mi=1, seg=14, rings=6)
        ellipsoid(bm, (0, fy - Z(0.004), hc.z - Z(0.068)), (Z(0.018), Z(0.008), Z(0.006)), mi=1, seg=14, rings=6)

        # beard / moustache: a hairy shell over the jaw, lip and chin
        if p.get("beard") in ("full", "grey"):
            def beard_keep(d):
                if d.y < -0.25:
                    return False
                front = d.y > 0.55 and abs(d.x) < 0.5
                return d.z < (-0.42 if front else -0.18)
            shell(bm, lambda b: ellipsoid(b, (hc.x, hc.y + Z(0.002), hc.z - Z(0.004)), (hr[0] * 1.03, hr[1] * 1.035, hr[2] * 1.04),
                                          seg=32, rings=22, deform=head_shape, keep=beard_keep), Z(0.007), 5)
        if p.get("beard") in ("full", "grey", "moustache"):
            ellipsoid(bm, (0, fy + Z(0.001), hc.z - Z(0.046)), (Z(0.026), Z(0.008), Z(0.006)), mi=5, seg=12, rings=6)

        # hair: a textured cap (strand noise), cut at the hairline
        if "dupatta" not in p:
            rn = random.Random(p["seed"] * 7)
            bumps = [(Vector((rn.uniform(-1, 1), rn.uniform(-1, 1), rn.uniform(-0.2, 1))).normalized(), rn.uniform(0.02, 0.05))
                     for _ in range(40)]

            def hair_shape(d):
                sc = head_shape(d)
                b = sum(a * max(0.0, d.dot(v)) ** 18 for v, a in bumps)
                return sc * (1.0 + b)

            def hair_keep(d):
                if d.y > 0.45:
                    return d.z > 0.42          # forehead hairline
                if d.y > -0.2:
                    return d.z > 0.05 if abs(d.x) > 0.6 else d.z > 0.25      # temples, above the ears
                return d.z > -0.42             # back of the head
            shell(bm, lambda b: ellipsoid(b, (hc.x, hc.y - Z(0.004), hc.z + Z(0.006)), (hr[0] * 1.07, hr[1] * 1.06, hr[2] * 1.05),
                                          seg=32, rings=22, deform=hair_shape, keep=hair_keep), Z(0.01), 4)
        if "cap" in p:
            # Jinnah-style cap: a short crown with an embroidered band
            loft(bm, [(hc.z + Z(0.055), Z(0.099), Z(0.111)), (hc.z + Z(0.075), Z(0.1), Z(0.112)),
                      (hc.z + Z(0.118), Z(0.098), Z(0.110)), (hc.z + Z(0.125), Z(0.085), Z(0.097))], seg=32, mi=cover,
                 cap_bottom=False)
            loft(bm, [(hc.z + Z(0.06), Z(0.1015), Z(0.1135)), (hc.z + Z(0.072), Z(0.1015), Z(0.1135))], seg=32, mi=6,
                 cap_bottom=False, cap_top=False)
        if "dupatta" in p:
            folds = drape(0.035, 8, ph, z0=Z(1.60), z1=Z(1.30))

            def hood(b):
                def open_face(t, z):
                    # the face opening at the front, from the chin to the hairline
                    front = abs(((t - math.pi / 2 + math.pi) % TAU) - math.pi) < 0.75
                    return not (front and Z(1.53) < z < Z(1.70))
                loft(b, [(Z(1.25), Z(0.27), Z(0.19), 0, -Z(0.02)), (Z(1.36), Z(0.25), Z(0.17), 0, -Z(0.015)),
                         (Z(1.47), Z(0.155), Z(0.14), 0, -Z(0.012)), (Z(1.55), Z(0.112), Z(0.128), 0, -Z(0.006)),
                         (Z(1.64), Z(0.106), Z(0.126), 0, -Z(0.006)), (Z(1.72), Z(0.098), Z(0.112), 0, -Z(0.01)),
                         (Z(1.762), Z(0.05), Z(0.06), 0, -Z(0.012))],
                     seg=32, cap_bottom=False, keep=open_face, fold=folds)
                # the long end falling down the back
                loft(b, [(Z(0.92), Z(0.16), Z(0.03), 0, -Z(0.17)), (Z(1.1), Z(0.17), Z(0.03), 0, -Z(0.17)),
                         (Z(1.30), Z(0.19), Z(0.04), 0, -Z(0.15))], seg=20, cap_bottom=False, cap_top=False,
                     fold=drape(0.08, 6, ph + 2))
            shell(bm, hood, Z(0.006), cover)
            # border embroidery along the face opening
            loft(bm, [(Z(1.535), Z(0.116), Z(0.131), 0, -Z(0.005)), (Z(1.545), Z(0.116), Z(0.131), 0, -Z(0.005))],
                 seg=32, mi=6, cap_bottom=False, cap_top=False,
                 keep=lambda t, z: abs(((t - math.pi / 2 + math.pi) % TAU) - math.pi) > 0.7)
    Hd = part("Head", col, hm, (0, 0, neck_z), head, T)

    # ---------------------------------------------------------- arms and hands
    for side, sx in (("L", -1), ("R", 1)):
        ax = sx * Z(0.215)

        def upper(bm, ax=ax):
            loft(bm, [(el_z, Z(0.052), Z(0.054)), ((el_z + sh_z) / 2, Z(0.058), Z(0.06)), (sh_z - Z(0.02), Z(0.062), Z(0.064))],
                 seg=24, x=ax, mi=0, fold=drape(0.03, 3, ph + sx))
        U = part("UpperArm_" + side, col, [kameez], (ax, 0, sh_z - Z(0.03)), upper, T)

        def lower(bm, ax=ax, sx=sx):
            wrist = Z(0.905)
            loft(bm, [(wrist + Z(0.03), Z(0.046), Z(0.046)), (wrist + Z(0.10), Z(0.048), Z(0.049)), (el_z + Z(0.01), Z(0.05), Z(0.052))],
                 seg=24, x=ax, mi=0, fold=drape(0.025, 3, ph - sx))
            loft(bm, [(wrist + Z(0.02), Z(0.048), Z(0.048)), (wrist + Z(0.045), Z(0.049), Z(0.049))], seg=20, x=ax, mi=2,
                 cap_bottom=False, cap_top=False)                                         # cuff
            loft(bm, [(wrist - Z(0.012), Z(0.026), Z(0.032)), (wrist + Z(0.035), Z(0.03), Z(0.034))], seg=14, x=ax, mi=1)  # wrist
            # palm (flat side toward the body), four fingers slightly curled, thumb to the front
            px = ax + sx * Z(0.002)
            pz = wrist - Z(0.045)
            ellipsoid(bm, (px, Z(0.004), pz), (Z(0.016), Z(0.037), Z(0.042)), mi=1, seg=14, rings=10)
            for i, (fy, ln) in enumerate(((Z(0.026), 0.066), (Z(0.009), 0.074), (-Z(0.008), 0.07), (-Z(0.024), 0.058))):
                top = Vector((px, fy, pz - Z(0.034)))
                mid = top + Vector((-sx * Z(0.006), Z(0.004), -Z(ln * 0.5)))
                tip = mid + Vector((-sx * Z(0.014), Z(0.006), -Z(ln * 0.45)))
                limb(bm, [top, mid, tip], [Z(0.0085), Z(0.0078), Z(0.0068)], seg=7, mi=1)
            limb(bm, [(px - sx * Z(0.006), Z(0.03), pz + Z(0.012)), (px - sx * Z(0.018), Z(0.046), pz - Z(0.012)),
                      (px - sx * Z(0.026), Z(0.052), pz - Z(0.038))], [Z(0.011), Z(0.0095), Z(0.0078)], seg=7, mi=1)
        part("LowerArm_" + side, col, [kameez, skin, trim], (ax, 0, el_z), lower, U)

        lx = sx * Z(0.095)

        def thigh(bm, lx=lx):
            loft(bm, [(knee_z - Z(0.035), Z(0.084), Z(0.086)), ((knee_z + hip_z) / 2, Z(0.092), Z(0.094)), (hip_z, Z(0.088), Z(0.09))],
                 seg=28, x=lx, mi=0, fold=drape(0.05, 4, ph + 0.5 * sx))
        Th = part("Thigh_" + side, col, [shalwar], (lx, 0, hip_z - Z(0.02)), thigh, H)

        def shin(bm, lx=lx, sx=sx):
            ankle = Z(0.085)
            if p.get("shoes"):
                loft(bm, [(ankle + Z(0.02), Z(0.05), Z(0.052)), (knee_z + Z(0.01), Z(0.074), Z(0.076))],
                     seg=20, x=lx, mi=0, fold=drape(0.02, 6, ph))
                loft(bm, [(Z(0.05), Z(0.038), Z(0.04)), (ankle + Z(0.03), Z(0.04), Z(0.042))], seg=14, x=lx, mi=4)   # sock
                ellipsoid(bm, (lx, Z(0.035), Z(0.04)), (Z(0.048), Z(0.125), Z(0.042)), mi=3, seg=18, rings=10,
                          deform=lambda d: Vector((1, 1, 0.75 if d.z > 0 and d.y > 0.2 else 1)))
                box(bm, (lx, Z(0.035), Z(0.006)), (Z(0.05), Z(0.128), Z(0.007)), mi=1, bevel=Z(0.004))
                return
            # baggy shalwar, gathered at the ankle into a cuff (pancha)
            loft(bm, [(ankle + Z(0.035), Z(0.055), Z(0.057)), (ankle + Z(0.07), Z(0.07), Z(0.072)),
                      ((ankle + knee_z) / 2, Z(0.078), Z(0.080)), (knee_z + Z(0.01), Z(0.072), Z(0.074))],
                 seg=28, x=lx, mi=0, fold=drape(0.05, 4, ph - 0.5 * sx, z0=knee_z, z1=ankle))
            loft(bm, [(ankle + Z(0.012), Z(0.053), Z(0.055)), (ankle + Z(0.04), Z(0.056), Z(0.058))], seg=28, x=lx, mi=0,
                 cap_bottom=False, cap_top=False)
            # bare foot in a chappal: ankle, foot, toes, sole and crossed straps
            loft(bm, [(Z(0.035), Z(0.03), Z(0.034)), (ankle + Z(0.02), Z(0.032), Z(0.035))], seg=14, x=lx, mi=1)
            ellipsoid(bm, (lx, Z(0.04), Z(0.035)), (Z(0.042), Z(0.1), Z(0.026)), mi=1, seg=18, rings=10)
            for i in range(5):
                tx = lx + sx * Z(-0.026 + i * 0.012)
                ellipsoid(bm, (tx, Z(0.135) - abs(i - 1) * Z(0.006), Z(0.018)), (Z(0.0065), Z(0.011), Z(0.0075)), mi=1,
                          seg=8, rings=5)
            box(bm, (lx, Z(0.045), Z(0.006)), (Z(0.052), Z(0.128), Z(0.0065)), mi=2, bevel=Z(0.005))
            for a in (-1, 1):
                limb(bm, [(lx - Z(0.05), Z(0.05) + a * Z(0.03), Z(0.012)), (lx, Z(0.06) - a * Z(0.0), Z(0.05)),
                          (lx + Z(0.05), Z(0.05) - a * Z(0.03), Z(0.012))], [Z(0.007)] * 3, seg=6, mi=3)
            limb(bm, [(lx - Z(0.04), -Z(0.035), Z(0.015)), (lx, -Z(0.062), Z(0.04)), (lx + Z(0.04), -Z(0.035), Z(0.015))],
                 [Z(0.005)] * 3, seg=6, mi=3)                                                   # heel strap
        sm = [shalwar, skin, sole, strap] if not p.get("shoes") else [shalwar, sole, sock, shoe, sock]
        if p.get("shoes"):
            sm = [shalwar, sole, sock, shoe, sock]
        part("Shin_" + side, col, sm, (lx, 0, knee_z), shin, Th)
    return root


def main():
    S.clear_scene()
    names = list(PEOPLE)
    roots = {}
    for n in names:
        col = bpy.data.collections.new(n)
        bpy.context.scene.collection.children.link(col)
        roots[n] = (build_person(n, PEOPLE[n], col), col)

    bpy.context.view_layer.update()
    report = []
    for n, (root, col) in roots.items():
        lod0 = [o for o in col.all_objects if o.type == "MESH" and not o.get("lod1")]
        lod1 = [o for o in col.all_objects if o.type == "MESH" and o.get("lod1")]
        t0 = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lod0)
        t1 = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lod1)
        zs = [(o.matrix_world @ Vector(c)).z for o in lod0 for c in o.bound_box]
        report.append("%-20s LOD0 %6d tris  LOD1 %5d tris  height %.2f m  parts %d" % (n, t0, t1, max(zs), len(lod0)))
        path = os.path.join(REPO, "Assets", "Art", "People", n + ".fbx")
        S.export_fbx(col, path)

    out = os.path.join(REPO, "Verification", "People")
    os.makedirs(out, exist_ok=True)
    # renders show LOD0 only
    for n, (root, col) in roots.items():
        for o in col.all_objects:
            if o.get("lod1"):
                o.hide_render = True
    for i, (n, (root, col)) in enumerate(roots.items()):
        root.location = ((i - (len(roots) - 1) / 2) * 0.75, 0, 0)
    S.studio(target=(0, 0, 0.9), distance=5.2, height=1.4, azimuth=200)      # from the front (+Y)
    S.render(os.path.join(out, "lineup.png"))
    # close-up of the faces
    cam = bpy.context.scene.camera
    cam.data.lens = 50
    x0 = (0 - (len(roots) - 1) / 2) * 0.75                 # the first three figures, faces from the front
    cam.location = Vector((x0 + 0.75, 2.6, 1.6))
    cam.rotation_euler = (Vector((x0 + 0.75, 0, 1.5)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    S.render(os.path.join(out, "faces.png"))
    S.studio(target=(0, 0, 0.9), distance=5.2, height=1.4, azimuth=20)
    for n, (root, col) in roots.items():
        for o in col.all_objects:
            b = o.name.split(".")[0]
            swing = {"Thigh_L": 25, "Thigh_R": -25, "Shin_L": 0, "Shin_R": 30,
                     "UpperArm_L": -20, "UpperArm_R": 20, "LowerArm_L": -15, "LowerArm_R": -15}.get(b)
            if swing is not None:
                o.rotation_euler.x = math.radians(swing)
    S.render(os.path.join(out, "walk_pose.png"))
    blend = os.path.join(REPO, "Blender", "People", "People.blend")
    os.makedirs(os.path.dirname(blend), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
    with open(os.path.join(out, "PeopleBuild.txt"), "w") as fh:
        fh.write("\n".join(report) + "\n")
    sys.stdout.write("PEOPLE\n" + "\n".join(report) + "\n")
    sys.stdout.flush()


main()
