"""Margalla Drive pedestrians: fictional low-poly people in everyday Islamabad dress.

    blender -b --python Tools/people/build_people.py

Each person is a set of separate parts, each with its origin on its joint, so Unity can walk them
by swinging the joints (no skeleton or skinning):

    Person_<Name>                 empty at the feet, +Y forward
      Hips                        pelvis + the kameez skirt (static while walking)
        Torso                     chest, kameez top, waistcoat / shawl
          Head                    head, hair or cap, dupatta for the women
          UpperArm_L/R > LowerArm_L/R (forearm + hand)
        Thigh_L/R > Shin_L/R      shalwar trouser leg + foot

Writes Assets/Art/People/<Name>.fbx, Blender/People/People.blend, and two checks:
Verification/People/lineup.png and walk_pose.png (joints swung, to prove the pivots are right).
"""
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "Tools", "vehicles"))
import vkit_materials as M  # noqa: E402
import vkit_stage as S  # noqa: E402

SEG = 10


def mat(name, rgb, rough=0.8):
    return M.simple(name, rgb, roughness=rough)


def tube(bm, rings, seg=SEG, cap_bottom=True, cap_top=True, mi=0, x=0.0, y=0.0):
    """Loft of elliptical rings [(z, rx, ry)], bottom to top, around (x, y)."""
    loops = []
    for z, rx, ry in rings:
        loops.append([bm.verts.new((x + rx * math.cos(2 * math.pi * k / seg),
                                    y + ry * math.sin(2 * math.pi * k / seg), z)) for k in range(seg)])
    for a, b in zip(loops, loops[1:]):
        for k in range(seg):
            f = bm.faces.new((a[k], a[(k + 1) % seg], b[(k + 1) % seg], b[k]))
            f.material_index = mi
    if cap_bottom:
        bm.faces.new(list(reversed(loops[0]))).material_index = mi
    if cap_top:
        bm.faces.new(loops[-1]).material_index = mi


def blob(bm, c, r, mi=0, seg=10, rings=6):
    res = bmesh.ops.create_uvsphere(bm, u_segments=seg, v_segments=rings, radius=1.0)
    for v in res["verts"]:
        v.co = Vector((c[0] + v.co.x * r[0], c[1] + v.co.y * r[1], c[2] + v.co.z * r[2]))
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = mi


def box(bm, c, size, mi=0):
    res = bmesh.ops.create_cube(bm, size=1.0)
    for v in res["verts"]:
        v.co = Vector((c[0] + v.co.x * size[0], c[1] + v.co.y * size[1], c[2] + v.co.z * size[2]))
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = mi


def part(name, col, mats, pivot, build, parent=None):
    """Mesh built in figure space by build(bm); origin moved to the joint pivot."""
    bm = bmesh.new()
    build(bm)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    me.transform(Matrix.Translation(-Vector(pivot)))
    for m in mats:
        me.materials.append(m)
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
    for p in me.polygons:
        p.use_smooth = True
    return ob


# ------------------------------------------------------------------ people
# s = scale, skin, kameez (tunic), shalwar (trousers), extra: waistcoat / shawl / dupatta / cap / bag
PEOPLE = {
    "Man_WhiteWaistcoat": dict(s=1.00, skin=(0.42, 0.27, 0.18), kameez=(0.86, 0.85, 0.80), shalwar=(0.86, 0.85, 0.80),
                               waistcoat=(0.08, 0.08, 0.09), cap=(0.85, 0.83, 0.76), hair=(0.05, 0.04, 0.04)),
    "Man_SkyBlue":        dict(s=0.98, skin=(0.50, 0.33, 0.22), kameez=(0.46, 0.62, 0.74), shalwar=(0.46, 0.62, 0.74),
                               hair=(0.06, 0.05, 0.04)),
    "Man_BeigeShawl":     dict(s=1.02, skin=(0.36, 0.23, 0.15), kameez=(0.72, 0.64, 0.50), shalwar=(0.72, 0.64, 0.50),
                               shawl=(0.33, 0.22, 0.15), hair=(0.30, 0.29, 0.28)),
    "Woman_Maroon":       dict(s=0.94, skin=(0.55, 0.37, 0.26), kameez=(0.45, 0.07, 0.12), shalwar=(0.80, 0.74, 0.62),
                               dupatta=(0.88, 0.82, 0.70), long=True),
    "Woman_Navy":         dict(s=0.93, skin=(0.47, 0.30, 0.20), kameez=(0.12, 0.17, 0.33), shalwar=(0.12, 0.17, 0.33),
                               dupatta=(0.92, 0.92, 0.90), long=True),
    "Schoolboy":          dict(s=0.78, skin=(0.48, 0.31, 0.21), kameez=(0.93, 0.93, 0.92), shalwar=(0.45, 0.46, 0.48),
                               bag=(0.10, 0.22, 0.45), hair=(0.05, 0.04, 0.04), shirt=True),
}


def build_person(name, p, col):
    s = p["s"]
    Z = lambda v: v * s                                       # noqa: E731
    skin = mat("Skin " + name, p["skin"], 0.6)
    kameez = mat("Kameez " + name, p["kameez"])
    shalwar = mat("Shalwar " + name, p["shalwar"])
    shoe = mat("Sandal dark", (0.10, 0.07, 0.05), 0.7)
    hair = mat("Hair " + name, p.get("hair", (0.05, 0.04, 0.04)), 0.9)
    extra = None
    for k in ("waistcoat", "shawl", "dupatta", "cap", "bag"):
        if k in p:
            extra = extra or {}
            extra[k] = mat(k.capitalize() + " " + name, p[k])

    root = bpy.data.objects.new("Person_" + name, None)
    col.objects.link(root)
    root["pivot"] = [0.0, 0.0, 0.0]

    hip_z, knee_z, waist_z = Z(0.92), Z(0.50), Z(1.02)
    sh_z, el_z, neck_z = Z(1.42), Z(1.13), Z(1.50)
    hem = Z(0.50) if p.get("long") else (Z(0.80) if p.get("shirt") else Z(0.62))

    # Hips: pelvis + kameez skirt (static), widening slightly to the hem
    def hips(bm):
        tube(bm, [(hem, Z(0.21), Z(0.15)), (hip_z - Z(0.05), Z(0.19), Z(0.13)), (waist_z, Z(0.17), Z(0.12))], mi=0)
    H = part("Hips", col, [kameez], (0, 0, hip_z), hips, root)

    # Torso: kameez top, optional waistcoat / shawl
    def torso(bm):
        tube(bm, [(waist_z, Z(0.165), Z(0.115)), (Z(1.25), Z(0.18), Z(0.12)), (sh_z, Z(0.19), Z(0.115)),
                  (neck_z - Z(0.02), Z(0.07), Z(0.06))], mi=0)
        if "waistcoat" in p:
            tube(bm, [(waist_z + Z(0.02), Z(0.172), Z(0.122)), (sh_z - Z(0.04), Z(0.193), Z(0.123))],
                 cap_bottom=False, cap_top=False, mi=1)
        if "shawl" in p:
            tube(bm, [(Z(1.18), Z(0.215), Z(0.14)), (sh_z + Z(0.01), Z(0.235), Z(0.14)), (neck_z, Z(0.09), Z(0.08))],
                 cap_bottom=False, mi=1)
        if "bag" in p:
            box(bm, (0, -Z(0.17), Z(1.22)), (Z(0.14), Z(0.06), Z(0.17)), mi=1)
    tm = [kameez] + ([extra[k] for k in ("waistcoat", "shawl", "bag") if k in p][:1])
    T = part("Torso", col, tm, (0, 0, waist_z), torso, H)

    # Head: head, hair or cap, dupatta over head and shoulders for the women
    def head(bm):
        tube(bm, [(neck_z - Z(0.03), Z(0.05), Z(0.05)), (neck_z + Z(0.06), Z(0.05), Z(0.05))], mi=0)
        blob(bm, (0, Z(0.01), Z(1.62)), (Z(0.095), Z(0.105), Z(0.12)), mi=0)
        if "dupatta" in p:
            # hood round the head, falling over the shoulders and back
            tube(bm, [(Z(1.36), Z(0.24), Z(0.16)), (Z(1.47), Z(0.15), Z(0.13)),
                      (Z(1.62), Z(0.112), Z(0.122)), (Z(1.72), Z(0.10), Z(0.11)), (Z(1.755), Z(0.05), Z(0.06))],
                 cap_bottom=False, mi=1, y=-Z(0.012))
        elif "cap" in p:
            tube(bm, [(Z(1.68), Z(0.1), Z(0.11)), (Z(1.75), Z(0.1), Z(0.11))], mi=1)
        else:
            blob(bm, (0, -Z(0.01), Z(1.655)), (Z(0.1), Z(0.11), Z(0.095)), mi=1)   # hair cap
    hm = [skin] + ([extra["dupatta"]] if "dupatta" in p else [extra["cap"]] if "cap" in p else [hair])
    Hd = part("Head", col, hm, (0, 0, neck_z), head, T)

    for side, sx in (("L", -1), ("R", 1)):
        ax = sx * Z(0.215)

        def upper(bm, ax=ax):
            tube(bm, [(el_z, Z(0.05), Z(0.05)), (sh_z - Z(0.02), Z(0.06), Z(0.06))], x=ax, mi=0)
        U = part("UpperArm_" + side, col, [kameez], (ax, 0, sh_z - Z(0.03)), upper, T)

        def lower(bm, ax=ax):
            tube(bm, [(Z(0.90), Z(0.04), Z(0.04)), (el_z + Z(0.01), Z(0.048), Z(0.048))], x=ax, mi=0)
            blob(bm, (ax, Z(0.01), Z(0.85)), (Z(0.035), Z(0.03), Z(0.055)), mi=1)
        part("LowerArm_" + side, col, [kameez, skin], (ax, 0, el_z), lower, U)

        lx = sx * Z(0.095)

        def thigh(bm, lx=lx):
            tube(bm, [(knee_z, Z(0.075), Z(0.075)), (hip_z, Z(0.095), Z(0.095))], x=lx, mi=0)
        Th = part("Thigh_" + side, col, [shalwar], (lx, 0, hip_z - Z(0.02)), thigh, H)

        def shin(bm, lx=lx):
            tube(bm, [(Z(0.07), Z(0.055), Z(0.055)), (knee_z + Z(0.01), Z(0.07), Z(0.07))], x=lx, mi=0)
            box(bm, (lx, Z(0.04), Z(0.035)), (Z(0.05), Z(0.12), Z(0.035)), mi=1)
        part("Shin_" + side, col, [shalwar, shoe], (lx, 0, knee_z), shin, Th)
    return root


def main():
    S.clear_scene()
    names = list(PEOPLE)
    roots = {}
    for i, n in enumerate(names):
        col = bpy.data.collections.new(n)
        bpy.context.scene.collection.children.link(col)
        roots[n] = (build_person(n, PEOPLE[n], col), col)

    bpy.context.view_layer.update()
    report = []
    for n, (root, col) in roots.items():
        tris = S.tri_count(col)
        zs = [(o.matrix_world @ Vector(c)).z for o in col.all_objects if o.type == "MESH" for c in o.bound_box]
        parts = sorted(o.name.split(".")[0] for o in col.all_objects if o.type == "MESH")
        report.append("%-20s tris %5d  height %.2f m  parts %d" % (n, tris, max(zs), len(parts)))
        path = os.path.join(REPO, "Assets", "Art", "People", n + ".fbx")
        S.export_fbx(col, path)

    # Blender suffixes repeated part names (.001 ...); Unity finds the joints by the name before the dot.
    # Lineup render, and a walking pose to check that the joints pivot in the right places.
    for i, (n, (root, col)) in enumerate(roots.items()):
        root.location = ((i - (len(roots) - 1) / 2) * 0.75, 0, 0)
    S.studio(target=(0, 0, 0.9), distance=5.2, height=1.4, azimuth=20)
    out = os.path.join(REPO, "Verification", "People")
    os.makedirs(out, exist_ok=True)
    S.render(os.path.join(out, "lineup.png"))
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
    sys.stdout.write("PEOPLE\n" + "\n".join(report) + "\n")
    sys.stdout.flush()


main()
