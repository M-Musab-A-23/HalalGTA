"""Shared physically based materials for all HalalGTA vehicles."""
import bpy


def _principled(mat):
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    return nodes.get("Principled BSDF"), nodes, mat.node_tree.links


def _get(name):
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name)
        return mat, True
    return mat, False


def car_paint(name, rgb, metallic=0.55, flake=True):
    """Two-layer automotive paint: metallic base with clear coat and fine flakes."""
    mat, new = _get(name)
    if not new:
        return mat
    bsdf, nodes, links = _principled(mat)
    mat.diffuse_color = (*rgb, 1)
    bsdf.inputs["Base Color"].default_value = (*rgb, 1)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = 0.32
    bsdf.inputs["Coat Weight"].default_value = 1.0
    bsdf.inputs["Coat Roughness"].default_value = 0.03
    mat.use_backface_culling = True      # matches the single-sided shading used in game
    if flake:
        noise = nodes.new("ShaderNodeTexNoise")
        noise.inputs["Scale"].default_value = 900.0
        noise.inputs["Detail"].default_value = 2.0
        ramp = nodes.new("ShaderNodeMapRange")
        ramp.inputs["To Min"].default_value = 0.22
        ramp.inputs["To Max"].default_value = 0.42
        links.new(noise.outputs["Fac"], ramp.inputs["Value"])
        links.new(ramp.outputs["Result"], bsdf.inputs["Roughness"])
    return mat


def simple(name, rgb, metallic=0.0, roughness=0.5, alpha=1.0,
           transmission=0.0, emission=None, strength=0.0, ior=1.45):
    mat, new = _get(name)
    if not new:
        return mat
    bsdf, nodes, links = _principled(mat)
    mat.diffuse_color = (*rgb, alpha)
    bsdf.inputs["Base Color"].default_value = (*rgb, 1)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["IOR"].default_value = ior
    bsdf.inputs["Transmission Weight"].default_value = transmission
    if alpha < 1.0:
        bsdf.inputs["Alpha"].default_value = alpha
        mat.surface_render_method = "BLENDED"
    if emission:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1)
        bsdf.inputs["Emission Strength"].default_value = strength
    return mat


def library():
    """Create (once) and return every shared material, keyed by role."""
    return {
        "glass": simple("Glass clear", (0.85, 0.9, 0.92), 0.0, 0.02, 0.25, 1.0, ior=1.52),
        "glass_tint": simple("Glass tinted", (0.05, 0.07, 0.08), 0.0, 0.03, 0.55, 1.0, ior=1.52),
        "lens": simple("Lamp lens", (0.95, 0.97, 1.0), 0.0, 0.01, 0.2, 1.0, ior=1.49),
        "lens_red": simple("Lamp lens red", (0.55, 0.01, 0.01), 0.0, 0.05, 0.75, 0.6, ior=1.49),
        "lens_amber": simple("Lamp lens amber", (0.9, 0.38, 0.02), 0.0, 0.05, 0.7, 0.6, ior=1.49),
        "chrome": simple("Chrome", (0.95, 0.95, 0.95), 1.0, 0.04),
        "reflector": simple("Lamp reflector", (0.9, 0.9, 0.92), 1.0, 0.08),
        "alloy": simple("Wheel alloy", (0.62, 0.64, 0.66), 1.0, 0.24),
        "alloy_dark": simple("Wheel alloy dark", (0.12, 0.12, 0.13), 1.0, 0.3),
        "steel_wheel": simple("Steel wheel", (0.08, 0.08, 0.085), 0.6, 0.45),
        "brake_disc": simple("Brake disc", (0.45, 0.44, 0.42), 1.0, 0.35),
        "caliper": simple("Brake caliper", (0.15, 0.15, 0.16), 0.4, 0.45),
        "rubber": simple("Tyre rubber", (0.025, 0.025, 0.027), 0.0, 0.82),
        "rubber_side": simple("Tyre sidewall", (0.03, 0.03, 0.032), 0.0, 0.7),
        "trim": simple("Black plastic trim", (0.03, 0.03, 0.032), 0.0, 0.62),
        "trim_gloss": simple("Gloss black trim", (0.01, 0.01, 0.012), 0.0, 0.12),
        "interior": simple("Interior fabric", (0.09, 0.085, 0.08), 0.0, 0.9),
        "interior_plastic": simple("Interior plastic", (0.06, 0.06, 0.065), 0.0, 0.55),
        "rubber_seal": simple("Door seal", (0.012, 0.012, 0.012), 0.0, 0.8),
        "plate": simple("Number plate", (0.92, 0.92, 0.9), 0.0, 0.35),
        "led_white": simple("LED white", (1, 1, 1), 0.0, 0.2, emission=(1.0, 0.97, 0.9), strength=0.0),
        "led_red": simple("LED red", (0.6, 0.02, 0.02), 0.0, 0.3, emission=(1.0, 0.02, 0.01), strength=0.0),
        "led_amber": simple("LED amber", (0.9, 0.4, 0.02), 0.0, 0.3, emission=(1.0, 0.45, 0.0), strength=0.0),
        "exhaust": simple("Exhaust steel", (0.5, 0.48, 0.45), 1.0, 0.3),
        "underbody": simple("Underbody", (0.02, 0.02, 0.02), 0.0, 0.9),
    }
