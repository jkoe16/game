"""3D PARTY WORLD — '말랑이' 캐릭터 부위 메시 만들기 (Blender, 명령줄).

  blender --background --factory-startup --python tools/blender/make_character.py
  (출력: unity/Assets/Resources/Characters/Malangi.fbx, 같은 이름의 .blend 는 tools/blender/out/ 에)

CharacterRig.cs 는 부위(Body·Head·HandL·HandR·FootL·FootR)를 따로 움직이는 리지드 리그다.
여기서는 각 부위의 메시만 만든다. 부위마다 원점 = 그 부위의 회전축(CharacterRig.Rest 위치)이라
애니메이션·얼굴·모자 코드는 그대로 쓴다.

좌표: 숫자는 CharacterRig 와 같은 Godot 모델 좌표(+Y 위, +Z 앞)로 적고 B() 로 Blender 좌표로 바꾼다.
아래 FBX 설정 + Unity bakeAxisConversion 에서 Unity = (Blender x, Blender z, Blender y) 로 들어온다
(CharacterModelPlayTests 로 확인). 그래서 Blender 에서는 캐릭터가 +Y 를 본다.

폴리곤 예산 (GDD §10): 캐릭터 3~5k tris. 실행 끝에 부위별 삼각형 수를 출력한다.
"""
import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_FBX = os.path.join(ROOT, "unity", "Assets", "Resources", "Characters", "Malangi.fbx")
OUT_BLEND = os.path.join(ROOT, "tools", "blender", "out", "Malangi.blend")


def B(x, y, z):
    """Godot 모델 좌표 (+Y 위, +Z 앞) -> Blender (+Z 위, +Y 앞). Unity 는 Godot 의 x 를 뒤집은 것 (CharacterRig.G)"""
    return Vector((-x, z, y))


def smoothstep(a, b, t):
    t = max(0.0, min(1.0, (t - a) / (b - a)))
    return t * t * (3 - 2 * t)


def new_object(name, bm):
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    for p in mesh.polygons:
        p.use_smooth = True
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return obj


def uv_sphere(segments, rings, shape):
    """단위 구를 shape(nx, ny, nz) -> Godot 좌표 (x, y, z) 로 옮긴 메시. n 은 단위 구 위의 점 (y 가 위)."""
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=segments, v_segments=rings, radius=1.0)
    for v in bm.verts:
        # create_uvsphere 는 Blender 좌표(z 위). 단위 구의 Godot 좌표로 읽는다 (B 의 역)
        nx, ny, nz = -v.co.x, v.co.z, v.co.y
        v.co = B(*shape(nx, ny, nz))
    return bm


# ---------------------------------------------------------------- 몸통
# 예전: 반지름 0.42 구 × (1, 1, 0.92). 이제 아래가 살짝 넓고 바닥이 납작한 젤리 방울 모양.
BODY_R = 0.42


def body_taper(ny):
    return 1.0 + 0.10 * (-ny)  # 아래(ny=-1)는 10% 넓게, 위는 10% 좁게


def body_shape(nx, ny, nz):
    k = body_taper(ny)
    y = ny * BODY_R
    if y < -0.30:  # 바닥을 부드럽게 눌러 앉은 느낌
        y = -0.30 + (y + 0.30) * 0.55
    return (nx * BODY_R * k, y, nz * BODY_R * 0.92 * k)


def body_front_z(x, y):
    """몸통 앞면의 z (배 패치를 몸에 붙이려고). 바닥 누름 구간 밖(y > -0.30)에서만 쓴다."""
    ny = y / BODY_R
    k = body_taper(ny)
    nx = x / (BODY_R * k)
    s = 1.0 - nx * nx - ny * ny
    return math.sqrt(max(s, 0.0)) * BODY_R * 0.92 * k


def make_body():
    return new_object("Body", uv_sphere(32, 20, body_shape))


def make_belly():
    """배: 몸 앞면에 얇게 붙은 타원 패치 (가장자리가 둥글게 보이도록 극좌표 격자)."""
    cx, cy, rx, ry = 0.0, -0.06, 0.24, 0.22
    lift = 0.006
    rings, segs = 6, 28
    bm = bmesh.new()
    center = bm.verts.new(B(cx, cy, body_front_z(cx, cy) + lift))
    grid = []
    for i in range(1, rings + 1):
        t = i / rings
        row = []
        for j in range(segs):
            a = 2 * math.pi * j / segs
            x, y = cx + math.cos(a) * rx * t, cy + math.sin(a) * ry * t
            # 가장자리로 갈수록 몸에 더 붙여 경계가 떠 보이지 않게
            z = body_front_z(x, y) + lift * (1.0 - 0.7 * t * t)
            row.append(bm.verts.new(B(x, y, z)))
        grid.append(row)
    for j in range(segs):
        bm.faces.new((center, grid[0][(j + 1) % segs], grid[0][j]))
    for i in range(rings - 1):
        for j in range(segs):
            a, b = grid[i][j], grid[i][(j + 1) % segs]
            c, d = grid[i + 1][(j + 1) % segs], grid[i + 1][j]
            bm.faces.new((a, b, c, d))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    # 바깥(캐릭터 앞)을 보게
    front = B(0, 0, 1)
    if sum(f.normal.dot(front) for f in bm.faces) < 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
    return new_object("Belly", bm)


# ---------------------------------------------------------------- 머리
# 예전: 반지름 0.46 구 × (1, 0.92, 0.95). 얼굴(눈·볼·입)과 모자 위치가 이 크기에 맞춰져 있어
# 윗면·앞면은 그대로 두고, 아래쪽만 넓적하게(찹쌀떡) 바꾼다.
HEAD_R = 0.46


def head_shape(nx, ny, nz):
    x, y, z = nx * HEAD_R, ny * HEAD_R * 0.92, nz * HEAD_R * 0.95
    low = smoothstep(-0.1, -0.85, ny)  # 아래쪽일수록 1
    x *= 1.0 + 0.05 * low
    z *= 1.0 + 0.02 * low
    if ny < -0.6:
        y = -0.6 * HEAD_R * 0.92 + (y + 0.6 * HEAD_R * 0.92) * 0.7  # 턱 밑을 살짝 납작하게
    return (x, y, z)


def make_head():
    return new_object("Head", uv_sphere(32, 22, head_shape))


# ---------------------------------------------------------------- 손 (벙어리장갑)
def make_hand():
    """손바닥 덩어리 + 앞쪽 위로 솟은 엄지. 좌우 대칭이라 두 손이 같은 메시를 쓴다."""
    def shape(nx, ny, nz):
        r = 0.13
        x, y, z = nx * r * 0.88, ny * r * 1.02, nz * r * 0.95
        # 엄지: 앞(+z)·위(+y) 방향 혹
        d = Vector((nx, ny, nz)) - Vector((0.0, 0.45, 0.89)).normalized()
        bump = math.exp(-(d.length / 0.55) ** 2)
        k = 1.0 + 0.32 * bump
        return (x * (1.0 + 0.1 * bump), y * k, z * k)

    return uv_sphere(16, 12, shape)


# ---------------------------------------------------------------- 발 (둥근 신발)
def make_foot():
    """예전: 반지름 0.16 구 × (1, 0.6, 1.3). 바닥은 평평하게, 앞코는 살짝 들리고 동그랗게."""
    def shape(nx, ny, nz):
        r = 0.16
        x, y, z = nx * r, ny * r * 0.6, nz * r * 1.3
        front = smoothstep(0.0, 1.0, nz)
        x *= 1.0 + 0.10 * front          # 앞코가 조금 넓게
        y += 0.012 * front * (1.0 - abs(ny))  # 앞코가 살짝 들림
        if y < -0.075:                   # 평평한 밑창
            y = -0.075 + (y + 0.075) * 0.25
        return (x, y, z)

    return uv_sphere(20, 14, shape)


# ---------------------------------------------------------------- 내보내기
def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    make_body()
    make_belly()
    make_head()
    new_object("Hand", make_hand())
    new_object("Foot", make_foot())

    total = 0
    for obj in bpy.data.objects:
        tris = sum(len(p.vertices) - 2 for p in obj.data.polygons)
        total += tris
        dims = obj.dimensions
        print(f"[malangi] {obj.name:6s} tris={tris:5d}  size(x,y,z)=({dims.x:.3f}, {dims.y:.3f}, {dims.z:.3f})")
    # 손·발은 두 개씩 쓰인다
    for name in ("Hand", "Foot"):
        o = bpy.data.objects[name]
        total += sum(len(p.vertices) - 2 for p in o.data.polygons)
    print(f"[malangi] character total tris = {total}")
    if not 3000 <= total <= 5000:
        print("[malangi] 경고: 폴리곤 예산(3~5k) 밖", file=sys.stderr)

    os.makedirs(os.path.dirname(OUT_FBX), exist_ok=True)
    os.makedirs(os.path.dirname(OUT_BLEND), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=OUT_FBX,
        use_selection=False,
        object_types={"MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=True,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="STRIP",
    )
    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    print("[malangi] wrote", OUT_FBX)


main()
