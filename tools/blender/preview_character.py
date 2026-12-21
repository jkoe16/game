"""make_character.py 결과를 리그 기본 자세로 세워 미리보기 PNG 를 그린다 (확인용).

  blender --background --factory-startup tools/blender/out/Malangi.blend --python tools/blender/preview_character.py -- out.png
"""
import math
import sys

import bpy
from mathutils import Vector

out = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "//preview.png"


def B(x, y, z):
    return Vector((-x, z, y))  # make_character.B 와 같게 (캐릭터가 Blender +Y 를 본다)


# CharacterRig.Rest (Godot 좌표) — 손·발은 같은 메시를 두 번 쓴다
src = {o.name: o for o in bpy.data.objects}
place = [("Body", (0, 0.52, 0)), ("Belly", (0, 0.52, 0)), ("Head", (0, 1.12, 0)),
         ("Hand", (0.5, 0.55, 0.05)), ("Hand", (-0.5, 0.55, 0.05)),
         ("Foot", (0.2, 0.1, 0.02)), ("Foot", (-0.2, 0.1, 0.02))]
colors = {"Body": (0.55, 0.78, 1.0, 1), "Belly": (0.8, 0.9, 1.0, 1), "Head": (0.55, 0.78, 1.0, 1),
          "Hand": (0.55, 0.78, 1.0, 1), "Foot": (0.45, 0.66, 0.88, 1)}
used = set()
for name, pos in place:
    o = src[name]
    if name in used:
        o = o.copy()
        bpy.context.collection.objects.link(o)
    used.add(name)
    o.location = B(*pos)
    o.color = colors[name]

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "OBJECT"
scene.display.shading.show_cavity = True
scene.render.resolution_x, scene.render.resolution_y = 1200, 600
scene.render.filepath = out

world = bpy.data.worlds.new("w")
scene.world = world

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = 4.6
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

# 세 방향: 앞, 옆, 3/4 — 캐릭터를 옮겨 한 장에
objs = [o for o in scene.objects if o.type == "MESH"]
base = [(o, o.location.copy()) for o in objs]
views = [(-1.4, 0), (0.0, 90), (1.4, 35)]
for i, (dx, yaw) in enumerate(views):
    rot = math.radians(yaw)
    for o, p in base:
        if i > 0:
            o = o.copy()
            scene.collection.objects.link(o)
        o.location = Vector((p.x * math.cos(rot) - p.y * math.sin(rot) + dx, p.x * math.sin(rot) + p.y * math.cos(rot), p.z))
        o.rotation_euler = (0, 0, rot)
cam.location = Vector((0, 10, 0.75))  # 캐릭터 앞(+Y)에서 본다
cam.rotation_euler = (math.radians(90), 0, math.radians(180))
bpy.ops.render.render(write_still=True)
print("[preview] wrote", out)
