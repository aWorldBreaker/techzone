"""Build TechZone's dimension-based PC models with Blender in background mode."""
import json
import math
from pathlib import Path

import bpy
from mathutils import Vector


ROOT = Path(__file__).resolve().parents[1]
MODELS = ROOT / 'wwwroot' / 'models' / 'pc'
IMAGES = ROOT / 'wwwroot' / 'images' / 'pc'
MODELS.mkdir(parents=True, exist_ok=True)
IMAGES.mkdir(parents=True, exist_ok=True)
PARTS = json.loads((ROOT / 'Data' / 'PcBuilder' / 'catalog.demo.json').read_text(encoding='utf-8'))['parts']


def metres(values):
    return tuple(value / 1000 for value in values)


def paint(name, color, metal=0, roughness=.56):
    material = bpy.data.materials.new(name)
    material.diffuse_color = (*color, 1)
    material.use_nodes = True
    surface = material.node_tree.nodes.get('Principled BSDF')
    surface.inputs['Base Color'].default_value = (*color, 1)
    surface.inputs['Metallic'].default_value = metal
    surface.inputs['Roughness'].default_value = roughness
    return material


def mesh(name, at, material, group):
    item = bpy.context.object
    item.name = name
    item.parent = group
    item.location = metres(at)
    item.data.materials.append(material)
    return item


def box(name, at, size, material, group, bevel=0):
    bpy.ops.mesh.primitive_cube_add(size=1)
    item = mesh(name, at, material, group)
    item.scale = metres(size)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True, properties=False)
    if bevel:
        edge = item.modifiers.new('Rounded edges', 'BEVEL')
        edge.width = bevel / 1000
        edge.segments = 2
        item.modifiers.new('Weighted normals', 'WEIGHTED_NORMAL')
    return item


def disk(name, at, radius, depth, material, group, axis='z', vertices=28):
    angles = {'x': (0, math.pi / 2, 0), 'y': (math.pi / 2, 0, 0), 'z': (0, 0, 0)}
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius / 1000, depth=depth / 1000,
                                       rotation=angles[axis])
    return mesh(name, at, material, group)


def empty(name, at=(0, 0, 0), group=None):
    item = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(item)
    item.parent = group
    item.location = metres(at)
    return item


def fan(group, radius):
    disk('Fan inlet', (0, 0, 0), radius, 2, dark, group)
    disk('Fan hub', (0, 0, 0), radius * .23, 8, steel, group)
    for blade in range(9):
        angle = math.tau * blade / 9
        span = radius * .55
        item = box('Fan blade', (math.cos(angle) * span, math.sin(angle) * span, 0),
                   (radius * .66, radius * .19, 6), steel, group, 1)
        item.rotation_euler.z = angle + .25


def chassis(group, spec, north):
    length, width, height = (spec[f'{key}Mm'] for key in ('length', 'width', 'height'))
    rear, front, side = -length / 2, length / 2, width / 2
    deck = 91 if north else 82
    gpu_origin = (rear + 18, 56, deck + 71)
    board_origin = (rear + 148, 74, height - 156)
    box('Rear panel', (rear + 2, 0, height / 2), (4, width, height - 22), metal, group, 1.5)
    box('Motherboard tray', (0, side - 4, height / 2), (length, 4, height), metal, group, 1.5)
    box('Floor', (0, 0, 11), (length - 8, width, 6), metal, group, 2)
    box('Top panel', (0, 0, height - 3), (length, width, 6), metal, group, 2)
    for z in (22, height - 18):
        box('Side mounting rail', (0, -side + 6, z), (length - 14, 10, 14), steel, group, 1)
        for x in (rear + 18, front - 18):
            disk('Panel screw', (x, -side + 1, z), 3, 2, silver, group, 'y', 12)
    box('PSU shroud', (17, 51, deck), (length - 36, width - 107, 5), steel, group, 1)
    for x in (rear + 35, front - 35):
        for y in (-side + 36, side - 36):
            disk('Case foot', (x, y, 6), 15, 12, rubber, group)
    for y in (-side + 3, side - 3):
        box('Front post', (front - 14, y, height / 2), (27, 6, height), steel, group, 1)
    box('Front grille', (front - 3, 0, height / 2), (4, width - 10, height - 16), dark, group)
    if north:
        for index in range(13):
            box('Walnut slat', (front - 1, -90 + 15 * index, height / 2), (5, 7, height - 28), wood, group, 1)
    else:
        for index in range(24):
            box('Mesh front rib', (front - 1, 0, 18 + index * 15), (5, width - 16, 2), steel, group)
    for index in range(int(spec['expansionSlots'])):
        box('Expansion slot', (rear + 6, 17, deck + 17 + index * 17), (4, 122, 7), steel, group, 1)
    box('Shroud side', (-30, -4, deck - 35), (length * .48, 2, 65), steel, group, 1)
    for index in range(7):
        z = deck - 14 - 7 * index
        box('Shroud vent', (-30, -5, z), (length * .45, 2, 2), metal, group)
    fans = empty('stock_front_fans', group=group)
    fan_size = 67 if north else 57
    for z in (height * .34, height * .67):
        assembly = empty('Front fan', (gpu_origin[0] + spec['gpuLimitMm'] + 7, 0, z), fans)
        assembly.rotation_euler.y = -math.pi / 2
        fan(assembly, fan_size)
    rear_fan = empty('Rear fan', (rear + 9, 10, height - 96), group)
    rear_fan.rotation_euler.y = math.pi / 2
    fan(rear_fan, 53)
    panel = empty('side_panel', group=group)
    for z in (20, height - 20):
        box('Glass frame', (0, -side + 2, z), (length - 26, 4, 9), steel, panel)
    for x in (rear + 14, front - 14):
        box('Glass frame', (x, -side + 2, height / 2), (8, 4, height - 41), steel, panel)
    box('Tempered glass', (0, -side + 3, height / 2), (length - 30, 2, height - 42), glass, panel)
    bx, by, bz = board_origin
    anchors = {
        'mount_board': board_origin, 'mount_cpu': (bx - 18, by - 8, bz + 35),
        'mount_memory': (bx + 58, by - 5, bz + 22), 'mount_storage': (bx + 20, by - 7, bz - 33),
        'mount_gpu': gpu_origin, 'mount_psu': (rear + 83, 0, 53),
        'mount_cooler': (bx - 18, by - 11, bz + 35),
        'mount_radiator': (gpu_origin[0] + spec.get('gpuFront360LimitMm', spec['gpuLimitMm']), 0, height / 2),
    }
    for name, at in anchors.items():
        empty(name, at, group)


def motherboard(group):
    box('mATX PCB', (0, 0, 0), (244, 2, 244), pcb, group, 1)
    box('I/O shroud', (-98, -11, 62), (41, 22, 101), silver, group, 3)
    box('VRM heatsink', (-20, -7, 93), (101, 13, 25), steel, group, 2)
    box('CPU socket', (-18, -4, 35), (49, 8, 49), dark, group, 1)
    box('M.2 heatsink', (12, -5, -34), (95, 8, 24), silver, group, 1)
    box('Chipset heatsink', (72, -8, -84), (59, 14, 48), silver, group, 2)
    for n in range(4):
        box('DDR5 slot', (48 + n * 9, -4, 22), (5, 6, 140), dark, group, .4)
    for z in (-57, -103):
        box('PCIe slot', (-27, -6, z), (104, 8, 7), silver, group, 1)
    for x in (-67, -39, -11, 17, 45):
        box('VRM component', (x, -5, 75), (13, 7, 10), rubber, group, .7)
    for x in range(-66, 97, 18):
        box('Board capacitor', (x, -3, 54), (5, 4, 4), silver, group)
    for x in (31, 58, 85):
        box('SATA connector', (x, -5, -108), (14, 8, 6), rubber, group, 1)
    box('24-pin header', (114, -6, 12), (9, 11, 47), rubber, group, 1)
    box('EPS header', (-51, -5, 114), (24, 9, 10), rubber, group, 1)
    for x, z in ((-110, 111), (110, 111), (-110, -110), (110, -110)):
        disk('Standoff', (x, -2, z), 3.6, 3, silver, group, 'y', 12)


def graphics(group, spec, long):
    length, width, thick = (spec[f'{key}Mm'] for key in ('length', 'width', 'height'))
    box('GPU backplate', (length / 2, -width / 2, -2), (length, width, 4), dark if not long else silver, group, 2)
    box('GPU heatsink', (length / 2, -width / 2, -thick * .48), (length - 10, width - 13, thick * .85), steel, group, 5)
    box('GPU shroud', (length / 2, -width / 2, -thick * .77), (length - 2, width, thick * .41), rubber, group, 6)
    box('Rear I/O bracket', (1, -width / 2, -thick / 2), (2, width, thick), silver, group, 1)
    box('Side trim', (length / 2, -width + 1, -12), (length - 18, 2, 4), accent if long else silver, group, 1)
    box('PCIe edge connector', (67, 1.5, -4), (76, 7, 2), copper, group)
    for x in (15, length - 15):
        box('Shroud corner', (x, -width + 2, -thick / 2), (22, 4, thick * .66), metal, group, 2)
    for x in range(14, int(length) - 8, 9):
        box('Cooling fin', (x, -width + 2, -24), (2, 3, 16), silver, group)
    count = 3 if long else 2
    for index in range(count):
        assembly = empty('GPU fan', (length * (index + .5) / count, -width / 2, -thick + 4), group)
        fan(assembly, min(45, length / count * .43))


def cooler(group, spec, water):
    if water:
        pump = empty('pump', group=group)
        disk('Pump housing', (0, -20, 0), 32, 35, metal, pump, 'y')
        disk('Pump cap', (0, -39, 0), 26, 3, steel, pump, 'y')
        radiator = empty('radiator', (102, 0, 0), group)
        thickness = spec['heightMm']
        box('Radiator fins', (thickness / 2, 0, 0), (thickness, spec['widthMm'], spec['lengthMm']), steel, radiator, 2)
        for z in (-120, 0, 120):
            assembly = empty('Radiator fan', (thickness + 12.5, 0, z), radiator)
            assembly.rotation_euler.y = math.pi / 2
            for edge in (-58, 58):
                box('Fan frame', (edge, 0, 0), (4, 112, 25), rubber, assembly, .5)
                box('Fan frame', (0, edge, 0), (120, 4, 25), rubber, assembly, .5)
            fan(assembly, 55)
    else:
        box('CPU contact plate', (0, -2, 0), (38, 4, 38), copper, group, .5)
        for depth in range(14, 145, 7):
            box('Tower fin', (0, -depth, 0), (74, 3, 125), steel, group, 2)
        box('Heatsink cover', (0, 2 - spec['heightMm'], 0), (74, 4, 125), metal, group, 1)
        head = empty('Tower fan', (33, -85, 0), group)
        head.rotation_euler.y = math.pi / 2
        fan(head, 54)


def create(group, part):
    key, spec = part['code'], part['specs']
    if part['slot'] == 'case':
        chassis(group, spec, key == 'north')
    elif part['slot'] == 'gpu':
        graphics(group, spec, key == 'nitro-7800')
    elif part['slot'] == 'cooler':
        cooler(group, spec, key == 'lf-360')
    elif key == 'b650m':
        motherboard(group)
    elif key == 'r5-7600':
        box('CPU substrate', (0, 0, 0), (40, 2, 40), pcb, group, 1)
        box('Heat spreader', (0, -2, 0), (35, 2, 35), silver, group, 3)
    elif key == 'fury-32':
        for x in (0, 18):
            box('DDR5 module', (x, -17.45, 0), (6.62, 34.9, 133.35), metal, group, 2)
            box('DDR5 trim', (x, -33, 0), (5, 2, 113), silver, group, .5)
    elif key == '980-pro':
        box('M.2 PCB', (0, 0, 0), (80.15, 1, 22.15), pcb, group, .5)
        box('M.2 label', (-1, -1.3, 0), (66, 1, 20), dark, group, .5)
        box('Gold edge', (37, -.7, 0), (5, .5, 20), copper, group)
    elif key == 'rm850e':
        box('ATX power supply', (0, 0, 0), (140, 150, 86), metal, group, 4)
        assembly = empty('PSU fan', (0, 0, 39), group)
        assembly.rotation_euler.x = math.pi
        fan(assembly, 53)
        for y in range(-56, 57, 16):
            box('Modular connector', (68.55, y, 14), (3, 12, 9), dark, group, 1)


def thumbnail(group, key):
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_WORKBENCH'
    display = scene.display.shading
    display.light = 'STUDIO'
    display.color_type = 'MATERIAL'
    display.show_shadows = True
    display.show_cavity = True
    display.cavity_type = 'BOTH'
    scene.render.film_transparent = True
    scene.render.resolution_x, scene.render.resolution_y = 480, 360
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'WEBP'
    scene.render.image_settings.color_mode = 'RGBA'
    scene.render.filepath = str(IMAGES / (key + '.webp'))
    bpy.context.view_layer.update()
    points = [item.matrix_world @ Vector(point) for item in group.children_recursive if item.type == 'MESH' for point in item.bound_box]
    lows = Vector(tuple(min(point[index] for point in points) for index in range(3)))
    highs = Vector(tuple(max(point[index] for point in points) for index in range(3)))
    target = (lows + highs) / 2
    bounds = (highs - lows).length
    bpy.ops.object.camera_add(location=target + Vector((.9, -1.7, .9)).normalized() * bounds * 1.65)
    camera = bpy.context.object
    camera.rotation_euler = (target - camera.location).to_track_quat('-Z', 'Y').to_euler()
    camera.data.type = 'ORTHO'
    camera.data.ortho_scale = bounds * 1.08
    camera.data.clip_start = .0001
    scene.camera = camera
    bpy.ops.render.render(write_still=True)


for part in PARTS:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    metal = paint('Powder coated black', (.045, .054, .062), .62)
    steel = paint('Graphite steel', (.11, .13, .145), .67)
    silver = paint('Brushed aluminium', (.30, .34, .36), .74, .38)
    dark = paint('Carbon black', (.009, .013, .018), .1)
    rubber = paint('Moulded graphite', (.027, .033, .039), .22)
    pcb = paint('Circuit board', (.022, .046, .042), .23)
    wood = paint('Dark walnut', (.22, .115, .045), 0, .67)
    copper = paint('Copper contacts', (.45, .26, .08), .77)
    accent = paint('Light bar', (.11, .38, .28), .2)
    glass = paint('Tinted glass', (.063, .094, .115), .1, .15)
    surface = glass.node_tree.nodes.get('Principled BSDF')
    surface.inputs['Alpha'].default_value = .21
    group = empty(part['asset'])
    create(group, part)
    bpy.ops.export_scene.gltf(filepath=str(MODELS / (part['asset'] + '.glb')), export_format='GLB',
                              export_apply=True, export_animations=False)
    thumbnail(group, part['asset'])
