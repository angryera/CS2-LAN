"""Merge Source2Viewer skinned viewmodels and action clips for glTFast.

The existing Prepare-CS2Viewmodels.py bakes one idle frame into static meshes.
This companion keeps both original skins, attaches the weapon skeleton to the
hand socket, and retargets each official action clip by node name. Its output
is optional; the game keeps using the posed viewmodel if it is absent.

Example (stage/source-manifest.json is written by Export-CS2Viewmodels.ps1):
    python Tools/Prepare-CS2AnimatedViewmodels.py \
        --stage .local/viewmodel-exports/<run> --key knife \
        --out .local/animated-viewmodels

The resulting file is <out>/knife/animated/animated.gltf. `--key all` builds
every weapon present in the manifest, reporting failures without losing the
other successful weapons. Copy only validated outputs to Resources.
"""

from __future__ import annotations

import argparse
import copy
import importlib.util
import json
import math
import os
import shutil
import sys
import filecmp
from pathlib import Path


def load_preparer():
    path = Path(__file__).with_name("Prepare-CS2Viewmodels.py")
    spec = importlib.util.spec_from_file_location("cs2_posed_preparer", path)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    spec.loader.exec_module(module)
    return module


prep = load_preparer()


def single_named_node(doc: dict, name: str) -> int:
    matches = [index for index, node in enumerate(doc["nodes"])
               if node.get("name") == name]
    if len(matches) != 1:
        raise prep.PrepareError(f"Expected one {name!r} node, found {len(matches)}")
    return matches[0]


def stage_file(stage: Path, relative: str) -> Path:
    path = (stage / relative).resolve()
    if not path.is_relative_to(stage.resolve()) or not path.is_file():
        raise prep.PrepareError(f"Missing or unsafe stage file: {relative}")
    return path


def copy_dependencies(doc: dict, source_path: Path, output: Path,
                      prefix: str, images: bool = True,
                      reuse_dir: Path | None = None) -> None:
    """Make a glTF self-contained within its output directory."""
    def place(source: Path, name: str) -> str:
        if reuse_dir is None:
            shutil.copyfile(source, output / name)
            return name
        existing = reuse_dir / name
        if not existing.is_file() or not filecmp.cmp(source, existing, shallow=False):
            raise prep.PrepareError(
                f"Shared viewmodel dependency differs from source: {existing}")
        return Path(os.path.relpath(existing, output)).as_posix()

    for index, buffer in enumerate(doc.get("buffers", [])):
        source = prep.local_file(source_path, buffer["uri"])
        name = f"{prefix}_{index}.bin"
        buffer["uri"] = place(source, name)
    if images:
        for index, entry in enumerate(doc.get("images", [])):
            if "uri" in entry and not entry["uri"].startswith("data:"):
                source = prep.local_file(source_path, entry["uri"])
                name = f"{prefix}_image_{index}{source.suffix}"
                entry["uri"] = place(source, name)


def merge_weapon(arms: dict, weapon: dict) -> tuple[dict, int, int]:
    """Append the skinned weapon definitions, then mount its joints on wpn."""
    kinds = ("buffers", "bufferViews", "accessors", "images", "samplers",
             "textures", "materials", "meshes", "skins", "nodes")
    offset = {kind: len(arms.get(kind, [])) for kind in kinds}

    for view in weapon.get("bufferViews", []):
        view["buffer"] += offset["buffers"]
    for accessor in weapon.get("accessors", []):
        if "bufferView" in accessor:
            accessor["bufferView"] += offset["bufferViews"]
        if "sparse" in accessor:
            raise prep.PrepareError("Sparse weapon accessors are unsupported")
    for texture in weapon.get("textures", []):
        if "source" in texture:
            texture["source"] += offset["images"]
        if "sampler" in texture:
            texture["sampler"] += offset["samplers"]
    texture_map = {i: i + offset["textures"]
                   for i in range(len(weapon.get("textures", [])))}
    for material in weapon.get("materials", []):
        prep.remap_texture_indices(material, texture_map)
    for mesh in weapon.get("meshes", []):
        for primitive in mesh.get("primitives", []):
            if "indices" in primitive:
                primitive["indices"] += offset["accessors"]
            if "material" in primitive:
                primitive["material"] += offset["materials"]
            for semantic in primitive.get("attributes", {}):
                primitive["attributes"][semantic] += offset["accessors"]
            for target in primitive.get("targets", []):
                for semantic in target:
                    target[semantic] += offset["accessors"]
    for skin in weapon.get("skins", []):
        skin["joints"] = [index + offset["nodes"] for index in skin["joints"]]
        if "skeleton" in skin:
            skin["skeleton"] += offset["nodes"]
        if "inverseBindMatrices" in skin:
            skin["inverseBindMatrices"] += offset["accessors"]
    for node in weapon.get("nodes", []):
        if "children" in node:
            node["children"] = [index + offset["nodes"] for index in node["children"]]
        if "mesh" in node:
            node["mesh"] += offset["meshes"]
        if "skin" in node:
            node["skin"] += offset["skins"]
    for kind in kinds:
        arms.setdefault(kind, []).extend(weapon.get(kind, []))

    weapon_bone = weapon["nodes"][single_named_node(weapon, "weapon")]
    translation = weapon_bone.get("translation", [0, 0, 0])
    rotation = weapon_bone.get("rotation", [0, 0, 0, 1])
    scale = weapon_bone.get("scale", [1, 1, 1])
    if any(abs(value - 1) > 1e-5 for value in scale):
        raise prep.PrepareError("Weapon attachment bone has a non-unit scale")
    inverse_rotation = [-rotation[0], -rotation[1], -rotation[2], rotation[3]]
    x, y, z, w = inverse_rotation
    tx, ty, tz = translation
    cross = [y * tz - z * ty, z * tx - x * tz, x * ty - y * tx]
    cross2 = [y * cross[2] - z * cross[1],
              z * cross[0] - x * cross[2],
              x * cross[1] - y * cross[0]]
    inverse_translation = [-(value + 2 * (w * cross[i] + cross2[i]))
                           for i, value in enumerate(translation)]
    scene = weapon["scenes"][weapon.get("scene", 0)]
    roots = scene["nodes"]
    mount_index = len(arms["nodes"])
    arms["nodes"].append({
        "name": "WeaponMount",
        "translation": inverse_translation,
        "rotation": inverse_rotation,
        # Skinning follows the weapon joints. The skinned mesh stays at scene
        # root because a child skinned mesh would violate glTF's root rule.
        "children": [index + offset["nodes"] for index in roots
                     if "mesh" not in weapon["nodes"][index]],
    })
    socket = single_named_node(arms, "wpn")
    arms["nodes"][socket].setdefault("children", []).append(mount_index)
    arms["scenes"][arms.get("scene", 0)]["nodes"].extend(
        index + offset["nodes"] for index in roots
        if "mesh" in weapon["nodes"][index])
    return arms, socket, single_named_node(arms, "weapon")


def split_multi_primitive_meshes(doc: dict) -> int:
    """Give glTFast one skinned primitive per mesh without changing its pose.

    glTFast 6.10.3 schedules a whole-mesh bone normalization job for each
    primitive. With multiple primitives, the next job reads that same NativeArray
    before the previous job finishes. Each additional primitive gets a sibling
    mesh node with the same skin, transform, and animation tracks. Skinned mesh
    nodes must stay at scene roots for glTF skinning to work correctly.
    """
    meshes = doc["meshes"]
    nodes = doc["nodes"]
    names = {node.get("name") for node in nodes}
    split_meshes: dict[int, list[int]] = {}
    original_node_count = len(nodes)
    for node_index in range(original_node_count):
        node = nodes[node_index]
        mesh_index = node.get("mesh")
        if mesh_index is None:
            continue
        if (mesh_index not in split_meshes
                and len(meshes[mesh_index]["primitives"]) <= 1):
            continue
        if mesh_index not in split_meshes:
            original = meshes[mesh_index]
            primitives = original["primitives"]
            indices = [mesh_index]
            for primitive_index, primitive in enumerate(primitives[1:], 1):
                part = {key: copy.deepcopy(value) for key, value in original.items()
                        if key != "primitives"}
                part["primitives"] = [copy.deepcopy(primitive)]
                if "name" in part:
                    part["name"] += f".primitive_{primitive_index}"
                indices.append(len(meshes))
                meshes.append(part)
            original["primitives"] = [primitives[0]]
            split_meshes[mesh_index] = indices
        part_indices = split_meshes[mesh_index]
        for primitive_index, part_index in enumerate(part_indices[1:], 1):
            name = f"__CS2Primitive_{node_index}_{primitive_index}"
            if name in names:
                raise prep.PrepareError(f"Generated node name collides: {name}")
            names.add(name)
            clone = copy.deepcopy(node)
            clone["name"] = name
            clone["mesh"] = part_index
            clone.pop("children", None)
            clone_index = len(nodes)
            nodes.append(clone)
            attached = False
            for parent in nodes[:original_node_count]:
                children = parent.get("children", [])
                if node_index in children:
                    children.insert(children.index(node_index) + primitive_index,
                                    clone_index)
                    attached = True
            for scene in doc["scenes"]:
                roots = scene["nodes"]
                if node_index in roots:
                    roots.insert(roots.index(node_index) + primitive_index,
                                 clone_index)
                    attached = True
            if not attached:
                raise prep.PrepareError(
                    f"Multi-primitive mesh node {node_index} is unattached")
            for animation in doc.get("animations", []):
                for channel in list(animation["channels"]):
                    if channel["target"]["node"] == node_index:
                        duplicate = copy.deepcopy(channel)
                        duplicate["target"]["node"] = clone_index
                        animation["channels"].append(duplicate)
    return sum(len(indices) - 1 for indices in split_meshes.values())


def append_action(merged: dict, clip: dict, clip_path: Path, output: Path,
                  action: str, node_map: dict[str, int],
                  reuse_dir: Path | None = None) -> tuple[int, list[str]]:
    if len(clip.get("animations", [])) != 1:
        raise prep.PrepareError(f"Expected one animation: {clip_path}")
    copy_dependencies(clip, clip_path, output, f"clip_{action}",
                      images=False, reuse_dir=reuse_dir)
    animation = copy.deepcopy(clip["animations"][0])
    accessor_offset = len(merged["accessors"])
    view_offset = len(merged["bufferViews"])
    buffer_offset = len(merged["buffers"])
    for view in clip.get("bufferViews", []):
        view["buffer"] += buffer_offset
    for accessor in clip.get("accessors", []):
        if "bufferView" in accessor:
            accessor["bufferView"] += view_offset
        if "sparse" in accessor:
            raise prep.PrepareError("Sparse clip accessors are unsupported")
    merged["buffers"].extend(clip.get("buffers", []))
    merged["bufferViews"].extend(clip.get("bufferViews", []))
    merged["accessors"].extend(clip.get("accessors", []))
    for sampler in animation["samplers"]:
        sampler["input"] += accessor_offset
        sampler["output"] += accessor_offset
    kept = []
    missing = []
    seen = set()
    for channel in animation["channels"]:
        target = channel["target"]
        name = clip["nodes"][target["node"]].get("name")
        if name not in node_map:
            missing.append(name or "<unnamed>")
            continue
        key = (name, target["path"])
        if key in seen:
            raise prep.PrepareError(f"Duplicate {action} track for {key}")
        seen.add(key)
        target["node"] = node_map[name]
        kept.append(channel)
    if not {"wpn", "hand_L", "hand_R", "weapon"} <= {name for name, _ in seen}:
        raise prep.PrepareError(f"{action} is missing a critical hand/weapon channel")
    # Source clips may also animate effect markers such as muzzle and econ.
    # Those nodes have no counterpart in the exported skinned meshes; retain
    # a diagnostic list but do not discard otherwise valid hand/weapon motion.
    sampler_ids = sorted({channel["sampler"] for channel in kept})
    sampler_map = {old: new for new, old in enumerate(sampler_ids)}
    animation["samplers"] = [animation["samplers"][i] for i in sampler_ids]
    for channel in kept:
        channel["sampler"] = sampler_map[channel["sampler"]]
    animation["channels"] = kept
    animation["name"] = action
    merged.setdefault("animations", []).append(animation)
    return len(kept), sorted(set(missing))


def validate_structure(doc: dict, output: Path, socket: int,
                       weapon_bone: int) -> float:
    nodes = doc["nodes"]
    if any(len(mesh.get("primitives", [])) != 1 for mesh in doc["meshes"]):
        raise prep.PrepareError(
            "glTFast requires one primitive per skinned viewmodel mesh")
    for scene in doc["scenes"]:
        if any(index < 0 or index >= len(nodes) for index in scene["nodes"]):
            raise prep.PrepareError("Scene contains an invalid node index")
    for node in nodes:
        if any(index < 0 or index >= len(nodes)
               for index in node.get("children", [])):
            raise prep.PrepareError("Node contains an invalid child")
        for kind in ("mesh", "skin"):
            if kind in node and not 0 <= node[kind] < len(doc[kind + "es" if kind == "mesh" else "skins"]):
                raise prep.PrepareError(f"Node contains an invalid {kind}")
    for skin in doc["skins"]:
        if any(not 0 <= index < len(nodes) for index in skin["joints"]):
            raise prep.PrepareError("Skin contains an invalid joint")
    for animation in doc["animations"]:
        for channel in animation["channels"]:
            if not 0 <= channel["target"]["node"] < len(nodes):
                raise prep.PrepareError("Animation targets an invalid node")
            if not 0 <= channel["sampler"] < len(animation["samplers"]):
                raise prep.PrepareError("Animation uses an invalid sampler")
    for view in doc["bufferViews"]:
        path = output / doc["buffers"][view["buffer"]]["uri"]
        if view.get("byteOffset", 0) + view["byteLength"] > path.stat().st_size:
            raise prep.PrepareError(f"Buffer view exceeds {path}")
    for image in doc.get("images", []):
        if "uri" in image and not (output / image["uri"]).is_file():
            raise prep.PrepareError(f"Missing image {image['uri']}")
    matrices = prep.world_matrices(doc)
    socket_position = [matrices[socket][i] for i in (12, 13, 14)]
    weapon_position = [matrices[weapon_bone][i] for i in (12, 13, 14)]
    error = math.dist(socket_position, weapon_position)
    if error > 1e-5:
        raise prep.PrepareError(f"Idle weapon/socket alignment error: {error}")
    return error


def build_one(stage: Path, key: str, entry: dict, arms_relative: str,
              out_root: Path, arms_dependency_dir: Path | None = None,
              action_dependency_dir: Path | None = None) -> dict:
    output = out_root / key / "animated"
    output.mkdir(parents=True, exist_ok=True)
    arms_path = stage_file(stage, arms_relative)
    weapon_path = stage_file(stage, entry["model"])
    idle_path = stage_file(stage, entry["idle"])
    arms = copy.deepcopy(prep.read_gltf(arms_path))
    weapon = copy.deepcopy(prep.read_gltf(weapon_path))
    idle = prep.read_gltf(idle_path)
    prep.preserve_character_ao_strength(arms)
    pose = prep.sample_pose(idle, idle_path, 0)
    prep.apply_pose(arms, pose)
    prep.apply_pose(weapon, pose)
    prep.filter_auxiliary_meshes(weapon)
    copy_dependencies(arms, arms_path, output, "arms",
                      reuse_dir=arms_dependency_dir)
    copy_dependencies(weapon, weapon_path, output, "weapon",
                      reuse_dir=action_dependency_dir)
    merged, socket, weapon_bone = merge_weapon(arms, weapon)
    node_map = {node["name"]: index for index, node in enumerate(merged["nodes"])
                if "name" in node}
    if len(node_map) != sum("name" in node for node in merged["nodes"]):
        raise prep.PrepareError(f"Duplicate node names in {key}")
    actions = {"idle": entry["idle"], **entry.get("actions", {})}
    summaries = {}
    for action, relative in actions.items():
        if not action.isidentifier():
            raise prep.PrepareError(f"Unsafe action name: {action!r}")
        clip_path = stage_file(stage, relative)
        clip = prep.read_gltf(clip_path)
        count, missing = append_action(merged, clip, clip_path, output,
                                       action, node_map, action_dependency_dir)
        summaries[action] = {"channels": count, "skipped": missing}
    split_count = split_multi_primitive_meshes(merged)
    merged["asset"]["generator"] = "Prepare-CS2AnimatedViewmodels.py"
    merged["scene"] = 0
    error = validate_structure(merged, output, socket, weapon_bone)
    path = output / "animated.gltf"
    path.write_text(json.dumps(merged, separators=(",", ":")), encoding="utf-8")
    (output / "manifest.json").write_text(
        json.dumps({"format": 1, "actionCount": len(actions),
                    "actionNames": list(actions)}, indent=2) + "\n",
        encoding="utf-8",
    )
    return {"key": key, "path": str(path), "skins": len(merged["skins"]),
            "animations": summaries, "alignmentError": error,
            "splitPrimitives": split_count}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--stage", type=Path, required=True)
    parser.add_argument("--key", required=True, help="Manifest weapon key or 'all'")
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    stage = args.stage.resolve()
    manifest = json.loads((stage / "source-manifest.json").read_text(encoding="utf-8"))
    if manifest.get("format") != 1:
        raise prep.PrepareError("Unsupported source manifest format")
    weapons = manifest["weapons"]
    keys = sorted(weapons) if args.key == "all" else [args.key]
    failures = []
    for key in keys:
        try:
            result = build_one(stage, key, weapons[key], manifest["arms"],
                               args.out.resolve())
            print(json.dumps(result))
        except (KeyError, OSError, ValueError, prep.PrepareError) as error:
            print(f"ERROR {key}: {error}", file=sys.stderr)
            failures.append(key)
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
