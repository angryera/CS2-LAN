"""Prepare a posed CS2 arms/weapon pair from Source2Viewer glTF exports.

Source2Viewer exports viewmodel animations as separate glTF files containing
placeholder meshes and two skeletons. This tool samples one such clip and puts
its local bone transforms on the corresponding exported arm and weapon meshes.
It deliberately produces static poses. Optional source action clips are copied
alongside the posed meshes for future skeletal playback; they are not attached
to the baked meshes.

Example:
    python Tools/Prepare-CS2Viewmodels.py \
        --arms path/to/weapon_arms.gltf \
        --weapon path/to/weapon_rif_ak47.gltf \
        --clip path/to/idle_ak.gltf \
        --out UnityProject/Assets/Resources/Viewmodels/AK47
"""

from __future__ import annotations

import argparse
import copy
import json
import math
import shutil
import struct
from pathlib import Path
from urllib.parse import unquote


COMPONENT_FORMAT = {
    5120: "b",  # BYTE
    5121: "B",  # UNSIGNED_BYTE
    5122: "h",  # SHORT
    5123: "H",  # UNSIGNED_SHORT
    5125: "I",  # UNSIGNED_INT
    5126: "f",  # FLOAT
}
COMPONENT_COUNT = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}
TEXTURE_SLOTS = {
    "baseColorTexture", "metallicRoughnessTexture", "normalTexture",
    "occlusionTexture", "emissiveTexture", "clearcoatTexture",
    "clearcoatRoughnessTexture", "clearcoatNormalTexture", "sheenColorTexture",
    "sheenRoughnessTexture", "transmissionTexture", "thicknessTexture",
    "specularTexture", "specularColorTexture", "iridescenceTexture",
    "iridescenceThicknessTexture", "anisotropyTexture",
}


class PrepareError(Exception):
    pass


def read_gltf(path: Path) -> dict:
    if not path.is_file():
        raise PrepareError(f"glTF file does not exist: {path}")
    doc = json.loads(path.read_text(encoding="utf-8"))
    if doc.get("asset", {}).get("version") != "2.0":
        raise PrepareError(f"Expected glTF 2.0: {path}")
    return doc


def local_file(gltf_path: Path, uri: str) -> Path:
    if not uri or uri.startswith("data:"):
        raise PrepareError(f"Expected a local file URI in {gltf_path}: {uri!r}")
    relative = Path(unquote(uri.replace("\\", "/")))
    if relative.is_absolute() or ".." in relative.parts or ":" in relative.as_posix():
        raise PrepareError(f"Unsafe glTF file URI in {gltf_path}: {uri!r}")
    target = (gltf_path.parent / relative).resolve()
    if not target.is_relative_to(gltf_path.parent.resolve()):
        raise PrepareError(f"glTF file URI escapes its source folder: {uri!r}")
    if not target.is_file():
        raise PrepareError(f"Missing referenced file: {target}")
    return target


class AccessorReader:
    def __init__(self, doc: dict, gltf_path: Path):
        self.doc = doc
        self.buffers = [local_file(gltf_path, item["uri"]).read_bytes()
                        for item in doc.get("buffers", [])]

    def read(self, accessor_index: int) -> list[tuple[float, ...]]:
        accessor = self.doc["accessors"][accessor_index]
        if "sparse" in accessor:
            raise PrepareError("Sparse animation accessors are unsupported")
        view = self.doc["bufferViews"][accessor["bufferView"]]
        component_type = accessor["componentType"]
        if component_type not in COMPONENT_FORMAT or accessor["type"] not in COMPONENT_COUNT:
            raise PrepareError(f"Unsupported animation accessor: {accessor}")
        count = COMPONENT_COUNT[accessor["type"]]
        fmt = "<" + COMPONENT_FORMAT[component_type] * count
        size = struct.calcsize(fmt)
        stride = view.get("byteStride", size)
        if stride < size:
            raise PrepareError("Animation accessor byteStride is too small")
        start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
        raw = self.buffers[view["buffer"]]
        if accessor["count"] and start + (accessor["count"] - 1) * stride + size > len(raw):
            raise PrepareError("Animation accessor exceeds its buffer")
        return [struct.unpack_from(fmt, raw, start + i * stride)
                for i in range(accessor["count"])]


def quaternion_slerp(a: tuple, b: tuple, weight: float) -> list[float]:
    dot = sum(x * y for x, y in zip(a, b))
    if dot < 0:
        b = tuple(-x for x in b)
        dot = -dot
    if dot > 0.9995:
        result = [x + (y - x) * weight for x, y in zip(a, b)]
    else:
        angle = math.acos(max(-1, min(1, dot)))
        sine = math.sin(angle)
        left = math.sin((1 - weight) * angle) / sine
        right = math.sin(weight * angle) / sine
        result = [left * x + right * y for x, y in zip(a, b)]
    length = math.sqrt(sum(x * x for x in result))
    return [x / length for x in result]


def sample_channel(reader: AccessorReader, sampler: dict, time: float,
                   path: str) -> list[float]:
    times = [value[0] for value in reader.read(sampler["input"])]
    values = reader.read(sampler["output"])
    if not times or len(times) != len(values):
        raise PrepareError("Animation input/output accessor length mismatch")
    interpolation = sampler.get("interpolation", "LINEAR")
    if interpolation not in {"LINEAR", "STEP"}:
        raise PrepareError(f"Unsupported animation interpolation: {interpolation}")
    if time <= times[0]:
        return list(values[0])
    if time >= times[-1]:
        return list(values[-1])
    for i in range(1, len(times)):
        if time <= times[i]:
            if interpolation == "STEP" or times[i] == times[i - 1]:
                return list(values[i - 1])
            weight = (time - times[i - 1]) / (times[i] - times[i - 1])
            if path == "rotation":
                return quaternion_slerp(values[i - 1], values[i], weight)
            return [x + (y - x) * weight
                    for x, y in zip(values[i - 1], values[i])]
    raise PrepareError("Animation keyframe search failed")


def sample_pose(clip: dict, clip_path: Path, time: float) -> dict[str, dict]:
    animations = clip.get("animations", [])
    if len(animations) != 1:
        raise PrepareError(f"Expected one animation in {clip_path}, found {len(animations)}")
    animation = animations[0]
    reader = AccessorReader(clip, clip_path)
    pose: dict[str, dict] = {}
    for channel in animation.get("channels", []):
        target = channel["target"]
        name = clip["nodes"][target["node"]].get("name")
        component = target["path"]
        if not name or component not in {"translation", "rotation", "scale"}:
            continue
        values = sample_channel(reader, animation["samplers"][channel["sampler"]],
                                time, component)
        existing = pose.setdefault(name, {})
        if component in existing:
            raise PrepareError(f"Duplicate animation track for {name}.{component}")
        existing[component] = values
    return pose


def arm_joint_names(clip: dict) -> set[str]:
    for skin in clip.get("skins", []):
        names = {clip["nodes"][index].get("name") for index in skin["joints"]}
        if {"root_motion", "hand_L", "hand_R"} <= names:
            return {name for name in names if name}
    raise PrepareError("Clip has no recognizable first-person arm skeleton")


def apply_pose(doc: dict, pose: dict[str, dict]) -> set[str]:
    names: dict[str, dict] = {}
    for node in doc.get("nodes", []):
        name = node.get("name")
        if name in pose:
            if name in names:
                raise PrepareError(f"Duplicate model node name: {name}")
            names[name] = node
    for name, node in names.items():
        if "matrix" in node:
            del node["matrix"]
        for component, value in pose[name].items():
            node[component] = value
    doc.pop("animations", None)
    return set(names)


def compact(items: list, used: set[int]) -> tuple[list, dict[int, int]]:
    ordered = sorted(used)
    return [items[index] for index in ordered], {
        old: new for new, old in enumerate(ordered)
    }


def referenced_texture_indices(value) -> set[int]:
    result: set[int] = set()
    if isinstance(value, dict):
        for key, nested in value.items():
            if key in TEXTURE_SLOTS and isinstance(nested, dict) and "index" in nested:
                result.add(nested["index"])
            else:
                result.update(referenced_texture_indices(nested))
    elif isinstance(value, list):
        for nested in value:
            result.update(referenced_texture_indices(nested))
    return result


def remap_texture_indices(value, mapping: dict[int, int]) -> None:
    if isinstance(value, dict):
        for key, nested in value.items():
            if key in TEXTURE_SLOTS and isinstance(nested, dict) and "index" in nested:
                nested["index"] = mapping[nested["index"]]
            else:
                remap_texture_indices(nested, mapping)
    elif isinstance(value, list):
        for nested in value:
            remap_texture_indices(nested, mapping)


def preserve_character_ao_strength(doc: dict) -> int:
    """Carry Source 2 character AO masking into the glTF PBR fallback.

    Source2Viewer writes the AO map but leaves glTF's occlusion strength at
    its default of 1. The CS2 character VMAT explicitly masks the AO at 0.4,
    so using full strength makes glove creases and skin folds too dark.
    """
    updated = 0
    for material in doc.get("materials", []):
        vmat = material.get("extras", {}).get("vmat", {})
        if vmat.get("ShaderName") != "csgo_character.vfx":
            continue
        occlusion = material.get("occlusionTexture")
        strength = vmat.get("FloatParams", {}).get("g_flAmbientOcclusionMasking")
        if occlusion is None or not isinstance(strength, (int, float)):
            continue
        if not math.isfinite(strength) or not 0 <= strength <= 1:
            raise PrepareError(f"Invalid character AO strength: {strength!r}")
        occlusion["strength"] = strength
        updated += 1
    return updated


def filter_auxiliary_meshes(doc: dict) -> bool:
    nodes = doc.get("nodes", [])
    mesh_nodes = [i for i, node in enumerate(nodes) if "mesh" in node]
    has_hd = any("body_hd" in nodes[i].get("name", "").lower()
                 for i in mesh_nodes)
    if not has_hd:
        return False
    # Dual Berettas also exports a tiny equipment holster mesh. It is meant
    # for the world model and stretches across the first-person camera when
    # attached to the viewmodel skeleton. Both pistols are in body_hd.
    auxiliary = {i for i in mesh_nodes
                 if ("body_legacy" in nodes[i].get("name", "").lower()
                     or nodes[i].get("name", "").lower().endswith(".eholster"))}
    if not auxiliary:
        return False
    for scene in doc.get("scenes", []):
        scene["nodes"] = [i for i in scene.get("nodes", []) if i not in auxiliary]
    for index, node in enumerate(nodes):
        if "children" in node:
            node["children"] = [i for i in node["children"] if i not in auxiliary]
        if index in auxiliary:
            node.pop("mesh", None)
            node.pop("skin", None)

    # glTFast loads definitions before scene instantiation. Prune unreferenced
    # mesh/material/texture/image definitions so removed materials do not keep
    # missing textures in the import.
    used_meshes = {node["mesh"] for node in nodes if "mesh" in node}
    doc["meshes"], mesh_map = compact(doc.get("meshes", []), used_meshes)
    for node in nodes:
        if "mesh" in node:
            node["mesh"] = mesh_map[node["mesh"]]

    used_skins = {node["skin"] for node in nodes if "skin" in node}
    doc["skins"], skin_map = compact(doc.get("skins", []), used_skins)
    for node in nodes:
        if "skin" in node:
            node["skin"] = skin_map[node["skin"]]

    primitives = [primitive for mesh in doc["meshes"]
                  for primitive in mesh.get("primitives", [])]
    used_materials = {primitive["material"] for primitive in primitives
                      if "material" in primitive}
    doc["materials"], material_map = compact(doc.get("materials", []), used_materials)
    for primitive in primitives:
        if "material" in primitive:
            primitive["material"] = material_map[primitive["material"]]

    used_textures = set().union(*(referenced_texture_indices(material)
                                  for material in doc["materials"]))
    doc["textures"], texture_map = compact(doc.get("textures", []), used_textures)
    for material in doc["materials"]:
        remap_texture_indices(material, texture_map)
    used_images = {texture["source"] for texture in doc["textures"]
                   if "source" in texture}
    doc["images"], image_map = compact(doc.get("images", []), used_images)
    for texture in doc["textures"]:
        if "source" in texture:
            texture["source"] = image_map[texture["source"]]
    return True


def multiply_matrices(left: list[float], right: list[float]) -> list[float]:
    """Multiply column-major glTF matrices."""
    return [sum(left[k * 4 + row] * right[column * 4 + k]
                for k in range(4))
            for column in range(4) for row in range(4)]


def node_matrix(node: dict) -> list[float]:
    if "matrix" in node:
        return node["matrix"]
    x, y, z, w = node.get("rotation", [0, 0, 0, 1])
    sx, sy, sz = node.get("scale", [1, 1, 1])
    tx, ty, tz = node.get("translation", [0, 0, 0])
    return [
        (1 - 2 * (y * y + z * z)) * sx, 2 * (x * y + z * w) * sx,
        2 * (x * z - y * w) * sx, 0,
        2 * (x * y - z * w) * sy, (1 - 2 * (x * x + z * z)) * sy,
        2 * (y * z + x * w) * sy, 0,
        2 * (x * z + y * w) * sz, 2 * (y * z - x * w) * sz,
        (1 - 2 * (x * x + y * y)) * sz, 0,
        tx, ty, tz, 1,
    ]


def inverse_affine(matrix: list[float]) -> list[float]:
    a, b, c = matrix[0], matrix[4], matrix[8]
    d, e, f = matrix[1], matrix[5], matrix[9]
    g, h, i = matrix[2], matrix[6], matrix[10]
    inverse = [
        e * i - f * h, c * h - b * i, b * f - c * e,
        f * g - d * i, a * i - c * g, c * d - a * f,
        d * h - e * g, b * g - a * h, a * e - b * d,
    ]
    determinant = a * inverse[0] + b * inverse[3] + c * inverse[6]
    if abs(determinant) < 1e-10:
        raise PrepareError("Cannot invert a singular model transform")
    inverse = [value / determinant for value in inverse]
    tx, ty, tz = matrix[12:15]
    itx = -(inverse[0] * tx + inverse[1] * ty + inverse[2] * tz)
    ity = -(inverse[3] * tx + inverse[4] * ty + inverse[5] * tz)
    itz = -(inverse[6] * tx + inverse[7] * ty + inverse[8] * tz)
    return [
        inverse[0], inverse[3], inverse[6], 0,
        inverse[1], inverse[4], inverse[7], 0,
        inverse[2], inverse[5], inverse[8], 0,
        itx, ity, itz, 1,
    ]


def world_matrices(doc: dict) -> list[list[float]]:
    nodes = doc["nodes"]
    parents: dict[int, int] = {}
    for index, node in enumerate(nodes):
        for child in node.get("children", []):
            if child in parents:
                raise PrepareError(f"Node {child} has multiple parents")
            parents[child] = index
    cache: dict[int, list[float]] = {}

    def world(index: int) -> list[float]:
        if index not in cache:
            local = node_matrix(nodes[index])
            cache[index] = (multiply_matrices(world(parents[index]), local)
                            if index in parents else local)
        return cache[index]

    return [world(index) for index in range(len(nodes))]


def transform_point(matrix: list[float], point: tuple) -> list[float]:
    x, y, z = point
    return [matrix[0] * x + matrix[4] * y + matrix[8] * z + matrix[12],
            matrix[1] * x + matrix[5] * y + matrix[9] * z + matrix[13],
            matrix[2] * x + matrix[6] * y + matrix[10] * z + matrix[14]]


def transform_direction(matrix: list[float], direction: tuple) -> list[float]:
    x, y, z = direction
    return [matrix[0] * x + matrix[4] * y + matrix[8] * z,
            matrix[1] * x + matrix[5] * y + matrix[9] * z,
            matrix[2] * x + matrix[6] * y + matrix[10] * z]


def unit(vector: list[float]) -> list[float]:
    length = math.sqrt(sum(value * value for value in vector))
    return [value / length for value in vector] if length > 1e-10 else [0, 0, 1]


def append_float_accessor(doc: dict, binary: bytearray, values: list[list[float]],
                          accessor_type: str, include_bounds: bool) -> int:
    while len(binary) % 4:
        binary.append(0)
    offset = len(binary)
    width = COMPONENT_COUNT[accessor_type]
    fmt = "<" + "f" * width
    minimum = [math.inf] * width
    maximum = [-math.inf] * width
    for value in values:
        packed = struct.pack(fmt, *value)
        binary.extend(packed)
        if include_bounds:
            for component, stored in enumerate(struct.unpack(fmt, packed)):
                minimum[component] = min(minimum[component], stored)
                maximum[component] = max(maximum[component], stored)
    view_index = len(doc["bufferViews"])
    doc["bufferViews"].append({
        "buffer": 0, "byteOffset": offset,
        "byteLength": len(binary) - offset, "target": 34962,
    })
    accessor = {
        "bufferView": view_index, "componentType": 5126,
        "count": len(values), "type": accessor_type,
    }
    if include_bounds:
        accessor["min"] = minimum
        accessor["max"] = maximum
    accessor_index = len(doc["accessors"])
    doc["accessors"].append(accessor)
    return accessor_index


def bake_static_mesh(doc: dict, source: Path) -> bytes:
    """Bake the sampled skin pose into unskinned vertex attributes.

    Source2Viewer's exports can have multiple skinned meshes (the Dual
    Berettas include an extra holster mesh). Keep skeleton nodes, including
    `wpn` and `weapon`, so Unity can align the two static models.
    """
    mesh_nodes = [index for index, node in enumerate(doc["nodes"])
                  if "mesh" in node]
    if not mesh_nodes:
        raise PrepareError("Expected at least one active render mesh node")
    if len(doc.get("buffers", [])) != 1:
        raise PrepareError("Expected one Source2Viewer model binary buffer")
    reader = AccessorReader(doc, source)
    binary = bytearray(reader.buffers[0])
    matrices = world_matrices(doc)
    for mesh_node_index in mesh_nodes:
        mesh_node = doc["nodes"][mesh_node_index]
        if "skin" not in mesh_node:
            raise PrepareError("The render mesh has no skin to bake")
        mesh_inverse = inverse_affine(matrices[mesh_node_index])
        skin = doc["skins"][mesh_node["skin"]]
        inverse_binds = reader.read(skin["inverseBindMatrices"])
        if len(inverse_binds) != len(skin["joints"]):
            raise PrepareError("Skin joint/inverse bind matrix count mismatch")
        joint_matrices = [multiply_matrices(matrices[joint], list(inverse_binds[i]))
                          for i, joint in enumerate(skin["joints"])]
        mesh = doc["meshes"][mesh_node["mesh"]]
        for primitive in mesh.get("primitives", []):
            if primitive.get("targets"):
                raise PrepareError("Morph targets are unsupported for static pose baking")
            attributes = primitive["attributes"]
            if "JOINTS_1" in attributes or "WEIGHTS_1" in attributes:
                raise PrepareError("More than four bone influences are unsupported")
            required = {"POSITION", "NORMAL", "TANGENT", "JOINTS_0", "WEIGHTS_0"}
            if not required <= attributes.keys():
                raise PrepareError("Skinned primitive lacks position, normal, tangent, joints, or weights")
            positions = reader.read(attributes["POSITION"])
            normals = reader.read(attributes["NORMAL"])
            tangents = reader.read(attributes["TANGENT"])
            joints = reader.read(attributes["JOINTS_0"])
            weights = reader.read(attributes["WEIGHTS_0"])
            count = len(positions)
            if any(len(values) != count for values in (normals, tangents, joints, weights)):
                raise PrepareError("Skinned vertex attribute counts do not match")
            baked_positions = []
            baked_normals = []
            baked_tangents = []
            for position, normal, tangent, vertex_joints, vertex_weights in zip(
                    positions, normals, tangents, joints, weights):
                total = sum(vertex_weights)
                if total <= 1e-10:
                    raise PrepareError("Vertex has no bone weight")
                skin_matrix = [0.0] * 16
                for joint_index, weight in zip(vertex_joints, vertex_weights):
                    if weight <= 0:
                        continue
                    if joint_index >= len(joint_matrices):
                        raise PrepareError(f"Vertex references invalid skin joint {joint_index}")
                    bone = joint_matrices[joint_index]
                    factor = weight / total
                    for component in range(16):
                        skin_matrix[component] += factor * bone[component]
                local_skin = multiply_matrices(mesh_inverse, skin_matrix)
                baked_positions.append(transform_point(local_skin, position))
                try:
                    inverse_skin = inverse_affine(local_skin)
                    nx, ny, nz = normal[:3]
                    baked_normal = unit([
                        inverse_skin[0] * nx + inverse_skin[1] * ny + inverse_skin[2] * nz,
                        inverse_skin[4] * nx + inverse_skin[5] * ny + inverse_skin[6] * nz,
                        inverse_skin[8] * nx + inverse_skin[9] * ny + inverse_skin[10] * nz,
                    ])
                except PrepareError:
                    baked_normal = unit(transform_direction(local_skin, normal[:3]))
                baked_normals.append(baked_normal)
                baked_tangent = transform_direction(local_skin, tangent[:3])
                projection = sum(x * y for x, y in zip(baked_tangent, baked_normal))
                baked_tangent = unit([x - projection * y
                                      for x, y in zip(baked_tangent, baked_normal)])
                baked_tangents.append(baked_tangent + [tangent[3]])
            attributes["POSITION"] = append_float_accessor(doc, binary, baked_positions, "VEC3", True)
            attributes["NORMAL"] = append_float_accessor(doc, binary, baked_normals, "VEC3", False)
            attributes["TANGENT"] = append_float_accessor(doc, binary, baked_tangents, "VEC4", False)
            attributes.pop("JOINTS_0")
            attributes.pop("WEIGHTS_0")
    for node in doc["nodes"]:
        node.pop("skin", None)
    doc.pop("skins", None)
    doc["buffers"][0]["byteLength"] = len(binary)
    return bytes(binary)


def write_model(doc: dict, source: Path, output_dir: Path, stem: str,
                baked_binary: bytes) -> None:
    output_dir.mkdir(parents=True, exist_ok=True)
    for i, buffer in enumerate(doc.get("buffers", [])):
        filename = f"{stem}.bin" if i == 0 else f"{stem}_{i}.bin"
        if i == 0:
            (output_dir / filename).write_bytes(baked_binary)
        else:
            source_file = local_file(source, buffer["uri"])
            shutil.copyfile(source_file, output_dir / filename)
        buffer["uri"] = filename
    for image in doc.get("images", []):
        uri = image.get("uri")
        if uri is None or uri.startswith("data:"):
            continue
        source_file = local_file(source, uri)
        destination = output_dir / Path(unquote(uri.replace("\\", "/")))
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source_file, destination)
    (output_dir / f"{stem}.gltf").write_text(
        json.dumps(doc, ensure_ascii=False, separators=(",", ":")),
        encoding="utf-8",
    )


def copy_action_clips(actions: dict[str, Path], output_root: Path) -> None:
    manifest: dict[str, str] = {}
    for action, source in actions.items():
        doc = copy.deepcopy(read_gltf(source))
        if not doc.get("animations"):
            raise PrepareError(f"Action clip has no animation: {source}")
        destination = output_root / "clips" / action
        destination.mkdir(parents=True, exist_ok=True)
        for index, buffer in enumerate(doc.get("buffers", [])):
            source_file = local_file(source, buffer["uri"])
            filename = f"clip_{index}.bin"
            shutil.copyfile(source_file, destination / filename)
            buffer["uri"] = filename
        for index, image in enumerate(doc.get("images", [])):
            uri = image.get("uri")
            if not uri or uri.startswith("data:"):
                continue
            source_file = local_file(source, uri)
            filename = f"image_{index}{source_file.suffix}"
            shutil.copyfile(source_file, destination / filename)
            image["uri"] = filename
        (destination / "clip.gltf").write_text(
            json.dumps(doc, ensure_ascii=False, separators=(",", ":")),
            encoding="utf-8",
        )
        manifest[action] = f"{action}/clip.gltf"
    (output_root / "clips" / "manifest.json").write_text(
        json.dumps({"format": 1, "skeletalPlaybackReady": False,
                    "actions": manifest}, indent=2) + "\n",
        encoding="utf-8",
    )


def prepare(arms_path: Path, weapon_path: Path, clip_path: Path,
            output_root: Path, time: float,
            actions: dict[str, Path] | None = None) -> None:
    arms = copy.deepcopy(read_gltf(arms_path))
    weapon = copy.deepcopy(read_gltf(weapon_path))
    clip = read_gltf(clip_path)
    pose = sample_pose(clip, clip_path, time)
    required_arm_bones = arm_joint_names(clip)
    model_arm_names = {node.get("name") for node in arms.get("nodes", [])}
    missing_arm_bones = required_arm_bones - model_arm_names
    if missing_arm_bones:
        raise PrepareError("Arm model lacks clip bones: " + ", ".join(sorted(missing_arm_bones)))
    preserve_character_ao_strength(arms)
    arm_matches = apply_pose(arms, pose)
    weapon_matches = apply_pose(weapon, pose)
    # Most firearms have weapon_offset; the molotov's official skeleton does
    # not. The shared weapon bone is the attachment required by the viewer.
    if "weapon" not in weapon_matches:
        raise PrepareError("Weapon model does not match the clip weapon skeleton")
    removed_auxiliary = filter_auxiliary_meshes(weapon)
    arm_binary = bake_static_mesh(arms, arms_path)
    weapon_binary = bake_static_mesh(weapon, weapon_path)

    # Check every post-filter reference before creating output folders.
    for source, doc in ((arms_path, arms), (weapon_path, weapon)):
        for buffer in doc.get("buffers", []):
            local_file(source, buffer["uri"])
        for image in doc.get("images", []):
            uri = image.get("uri")
            if uri and not uri.startswith("data:"):
                local_file(source, uri)

    write_model(arms, arms_path, output_root / "arms", "arms", arm_binary)
    write_model(weapon, weapon_path, output_root / "weapon", "weapon", weapon_binary)
    if actions:
        copy_action_clips(actions, output_root)
    clip_weapon_bones = {name for name in pose if name not in required_arm_bones}
    missing_weapon_bones = sorted(clip_weapon_bones - weapon_matches)
    print(f"Prepared {output_root}")
    print(f"Pose: {clip.get('animations', [{}])[0].get('name', clip_path.stem)} at {time:g}s")
    print(f"Arm clip bones matched: {len(required_arm_bones)}/{len(required_arm_bones)}")
    print(f"Weapon clip bones matched: {len(weapon_matches)}; unmatched: {', '.join(missing_weapon_bones) or 'none'}")
    print(f"Removed auxiliary weapon mesh: {removed_auxiliary}")
    print(f"Images copied: {len(arms.get('images', []))} arm, {len(weapon.get('images', []))} weapon")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--arms", type=Path, required=True, help="Source2Viewer weapon_arms.gltf")
    parser.add_argument("--weapon", type=Path, required=True, help="Source2Viewer weapon model glTF")
    parser.add_argument("--clip", type=Path, required=True, help="Source2Viewer viewmodel clip glTF")
    parser.add_argument("--out", type=Path, required=True, help="Stable output root")
    parser.add_argument("--time", type=float, default=0.0, help="Pose sample time in seconds (default: 0)")
    parser.add_argument("--action", action="append", default=[],
                        metavar="NAME=GLTF", help="Copy one source skeletal action clip")
    args = parser.parse_args()
    if not math.isfinite(args.time) or args.time < 0:
        parser.error("--time must be a finite nonnegative number")
    actions: dict[str, Path] = {}
    for value in args.action:
        name, separator, source = value.partition("=")
        if not separator or not name.isidentifier() or not source or name in actions:
            parser.error("--action requires a unique NAME=GLTF pair")
        actions[name] = Path(source).resolve()
    try:
        prepare(args.arms.resolve(), args.weapon.resolve(), args.clip.resolve(),
                args.out.resolve(), args.time, actions)
    except (PrepareError, KeyError, IndexError, ValueError, OSError) as exc:
        parser.exit(1, f"error: {exc}\n")


if __name__ == "__main__":
    main()
