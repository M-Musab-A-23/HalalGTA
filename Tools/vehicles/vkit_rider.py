"""Seated driver / rider figure for open vehicles (rickshaw, motorbike).

Same plain segmented style as the pedestrians: shalwar kameez, no facial detail.
Forward = +Y, up = +Z, metres."""
import math
import bmesh
from mathutils import Matrix, Vector
import vkit_materials
import vkit_parts as P


def _limb(bm, a, b, r1, r2, mat, segments=12):
    """Tapered limb from a to b with rounded ends."""
    a, b = Vector(a), Vector(b)
    d = b - a
    rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
    res = bmesh.ops.create_cone(bm, cap_ends=True, segments=segments, radius1=r1, radius2=r2, depth=d.length)
    bmesh.ops.transform(bm, matrix=Matrix.Translation((a + b) / 2) @ rot, verts=res["verts"])
    faces = {f for v in res["verts"] for f in v.link_faces}
    for c, r in ((a, r1), (b, r2)):
        s = bmesh.ops.create_uvsphere(bm, u_segments=segments, v_segments=6, radius=r)
        bmesh.ops.translate(bm, vec=c, verts=s["verts"])
        faces |= {f for v in s["verts"] for f in v.link_faces}
    for f in faces:
        f.material_index = mat


def _ball(bm, c, size, mat, segments=16):
    s = bmesh.ops.create_uvsphere(bm, u_segments=segments, v_segments=10, radius=1.0)
    bmesh.ops.transform(bm, matrix=Matrix.Translation(Vector(c)) @ Matrix.Diagonal((*size, 1.0)), verts=s["verts"])
    for f in {f for v in s["verts"] for f in v.link_faces}:
        f.material_index = mat


def seated(name, collection, hip, hands, feet, lean=8.0, cloth=(0.55, 0.52, 0.44), helmet=None):
    """hip: centre of the pelvis; hands / feet: position on the right side (x > 0), mirrored to the
    left. lean: forward lean of the back in degrees. helmet: RGB, or None for a prayer cap."""
    skin = vkit_materials.simple("Rider skin", (0.42, 0.26, 0.17), 0.0, 0.6)
    cl = vkit_materials.simple("Rider cloth " + name, cloth, 0.0, 0.85)
    shoe = vkit_materials.simple("Rider shoes", (0.05, 0.035, 0.025), 0.0, 0.6)
    top = vkit_materials.simple("Rider helmet" if helmet else "Rider cap", helmet or (0.85, 0.84, 0.8), 0.0, 0.25 if helmet else 0.9)
    bm = bmesh.new()
    hip, hands, feet = Vector(hip), Vector(hands), Vector(feet)
    a = math.radians(lean)
    up = Vector((0, math.sin(a), math.cos(a)))
    chest = hip + up * 0.42
    neck = hip + up * 0.52
    head = neck + Vector((0, 0.015, 0.15))
    _limb(bm, hip, chest, 0.155, 0.15, 1, 16)
    _limb(bm, neck, neck + Vector((0, 0.005, 0.08)), 0.055, 0.05, 0)
    _ball(bm, head, (0.078, 0.095, 0.115), 0)
    if helmet:
        _ball(bm, head + Vector((0, -0.01, 0.025)), (0.125, 0.145, 0.135), 3)
        c = head + Vector((0, -0.01, 0.025))
        for f in bm.faces:                                  # dark visor band across the front
            d = f.calc_center_median() - c
            if f.material_index == 3 and d.y > 0.06 and -0.07 < d.z < 0.045:
                f.material_index = 2
    else:
        _ball(bm, head + Vector((0, -0.01, 0.06)), (0.086, 0.1, 0.075), 3)
    for sx in (-1, 1):
        shoulder = chest + Vector((sx * 0.17, 0, 0.03))
        hand = Vector((sx * abs(hands.x), hands.y, hands.z))
        reach = hand - shoulder
        # two 0.29 m arm segments: the elbow drops below the straight line by what is left over
        half = min(reach.length / 2, 0.285)
        sag = math.sqrt(max(0.0, 0.29 ** 2 - half ** 2))
        elbow = (shoulder + hand) / 2 + Vector((sx * 0.5, 0, -1)).normalized() * sag
        _limb(bm, shoulder, elbow, 0.055, 0.045, 1)
        _limb(bm, elbow, hand, 0.043, 0.033, 1)
        _ball(bm, hand, (0.04, 0.05, 0.035), 0, 10)
        h = hip + Vector((sx * 0.09, 0.02, -0.02))
        foot = Vector((sx * abs(feet.x), feet.y, feet.z))
        leg = foot + Vector((0, -0.05, 0.05)) - h
        half = min(leg.length / 2, 0.43)
        rise = math.sqrt(max(0.0, 0.44 ** 2 - half ** 2))
        n = Vector((0, -leg.z, leg.y)).normalized()          # perpendicular to the leg, knees forward and up
        if n.y < 0:
            n = -n
        knee = h + leg / 2 + n * rise + Vector((sx * 0.03, 0, 0))
        _limb(bm, h, knee, 0.085, 0.065, 1)
        _limb(bm, knee, foot + Vector((0, -0.05, 0.05)), 0.065, 0.05, 1)
        P.add_box(bm, foot + Vector((0, 0.03, 0.03)), (0.085, 0.24, 0.07), 2)
    obj = P.new_object(name, bm, collection, [skin, cl, shoe, top])
    P.smooth(obj, 50)
    return obj
