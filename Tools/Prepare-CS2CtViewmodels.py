"""Build SAS CT first-person arms on the existing CS2 weapon animation rig.

Source2Viewer's ctm_sas agent includes first-person hardknuckle gloves and
sleeves, but its full-body joint hierarchy is incompatible with viewmodel
clips. Every weighted joint in its first-person meshes has a same-named joint
in weapon_arms, so this tool rebinds those meshes to the viewmodel hierarchy
while retaining their original inverse bind matrices. It then reuses the T
weapon and clip dependencies already present in Resources/Viewmodels.

The SAS input must be exported with only firstperson_default_gloves_arms and
firstperson_sleeves meshes. See Export-CS2Viewmodels.ps1 for that command.
"""

from __future__ import annotations

import argparse
import copy
import importlib.util
import json
import os
import shutil
import sys
from pathlib import Path


def load_tool(filename: str, module_name: str):
    path = Path(__file__).with_name(filename)
    spec = importlib.util.spec_from_file_location(module_name, path)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    spec.loader.exec_module(module)
    return module


animated = load_tool("Prepare-CS2AnimatedViewmodels.py", "cs2_animated_preparer")
prep = animated.prep


def unique_names(nodes: list[dict], label: str) -> dict[str, int]:
    result = {}
    for index, node in enumerate(nodes):
        name = node.get("name")
        if not name:
            continue
        if name in result:
            raise prep.PrepareError(f"Duplicate {label} joint or node: {name}")
        result[name] = index
    return result


def weighted_joint_names(doc: dict, path: Path) -> set[str]:
    """Audit every nonzero skin influence, including future JOINTS_n sets."""
    reader = prep.AccessorReader(doc, path)
    result = set()
    for node in doc["nodes"]:
        if "mesh" not in node:
            continue
        if "skin" not in node:
            raise prep.PrepareError("SAS first-person mesh is not skinned")
        skin = doc["skins"][node["skin"]]
        for primitive in doc["meshes"][node["mesh"]]["primitives"]:
            attributes = primitive["attributes"]
            joint_sets = sorted(key for key in attributes if key.startswith("JOINTS_"))
            if not joint_sets:
                raise prep.PrepareError("SAS first-person primitive has no joints")
            for joint_semantic in joint_sets:
                weight_semantic = joint_semantic.replace("JOINTS_", "WEIGHTS_", 1)
                if weight_semantic not in attributes:
                    raise prep.PrepareError(f"Missing {weight_semantic}")
                joints = reader.read(attributes[joint_semantic])
                weights = reader.read(attributes[weight_semantic])
                if len(joints) != len(weights):
                    raise prep.PrepareError("SAS skin joint/weight count mismatch")
                for vertex_joints, vertex_weights in zip(joints, weights):
                    for joint_index, weight in zip(vertex_joints, vertex_weights):
                        if weight <= 1e-6:
                            continue
                        index = int(joint_index)
                        if index != joint_index or not 0 <= index < len(skin["joints"]):
                            raise prep.PrepareError("SAS skin references an invalid joint")
                        name = doc["nodes"][skin["joints"][index]].get("name")
                        if not name:
                            raise prep.PrepareError("Weighted SAS joint is unnamed")
                        result.add(name)
    return result


def rebind(sas: dict, sas_path: Path, weapon_arms: dict) -> tuple[dict, int, int]:
    mesh_nodes = [node for node in sas["nodes"] if "mesh" in node]
    expected = {"firstperson_default_gloves_arms", "firstperson_sleeves"}
    found = {node.get("name", "").split(".")[-1] for node in mesh_nodes}
    if found != expected or len(mesh_nodes) != 2 or len(sas.get("skins", [])) != 2:
        raise prep.PrepareError(
            f"Expected only SAS first-person gloves and sleeves, found {sorted(found)}")
    material_names = {material.get("name") for material in sas.get("materials", [])}
    required_materials = {"bare_arm_133", "glove_hardknuckle_black", "sleeve_ctm_sas"}
    if not required_materials <= material_names:
        raise prep.PrepareError("SAS first-person arm materials are incomplete")

    weighted = weighted_joint_names(sas, sas_path)
    t_nodes = copy.deepcopy(weapon_arms["nodes"])
    t_names = unique_names(t_nodes, "weapon_arms")
    unique_names(sas["nodes"], "SAS")
    if "wpn" not in t_names:
        raise prep.PrepareError("weapon_arms has no wpn attachment")
    missing = weighted - t_names.keys()
    if missing:
        raise prep.PrepareError(f"Weighted SAS joints cannot follow weapon clips: {sorted(missing)}")
    for node in t_nodes:
        node.pop("mesh", None)
        node.pop("skin", None)

    rebound = copy.deepcopy(sas)
    sas_nodes = rebound["nodes"]
    extra_joints = {}
    for skin in rebound["skins"]:
        mapped = []
        for source_index in skin["joints"]:
            name = sas_nodes[source_index]["name"]
            if name in t_names:
                mapped.append(t_names[name])
            else:
                # glTF skin joint arrays may include zero-weight agent joints.
                # Keep their slots stable so JOINTS_0 and inverse binds stay in
                # the original order; no vertex can use one by the audit above.
                if name not in extra_joints:
                    extra_joints[name] = len(t_nodes)
                    t_nodes.append({"name": name})
                    t_nodes[0].setdefault("children", []).append(extra_joints[name])
                mapped.append(extra_joints[name])
        skin["joints"] = mapped
        skin.pop("skeleton", None)

    mesh_indices = list(range(len(t_nodes), len(t_nodes) + len(mesh_nodes)))
    t_nodes.extend(copy.deepcopy(mesh_nodes))
    rebound["nodes"] = t_nodes
    rebound["scenes"] = [{"name": "SAS first-person on weapon arms",
                           "nodes": [0, *mesh_indices]}]
    rebound["scene"] = 0
    rebound["animations"] = []
    rebound["asset"]["generator"] = "Prepare-CS2CtViewmodels.py"
    return rebound, len(weighted), len(extra_joints)


def copy_source_dependencies(doc: dict, source: Path, target_dir: Path) -> None:
    target_dir.mkdir(parents=True, exist_ok=True)
    for item in [*doc.get("buffers", []), *doc.get("images", [])]:
        uri = item.get("uri")
        if not uri or uri.startswith("data:"):
            continue
        input_path = prep.local_file(source, uri)
        output_path = target_dir / input_path.name
        if output_path.resolve() != input_path.resolve():
            shutil.copyfile(input_path, output_path)


def write_shared_arms(doc: dict, source: Path, shared_dir: Path) -> None:
    shared_dir.mkdir(parents=True, exist_ok=True)
    shared = copy.deepcopy(doc)
    animated.copy_dependencies(shared, source, shared_dir, "arms")
    (shared_dir / "arms.gltf").write_text(
        json.dumps(shared, separators=(",", ":")), encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--stage", type=Path, required=True,
                        help="T export stage containing source-manifest.json")
    parser.add_argument("--sas-gltf", type=Path, required=True,
                        help="Filtered Source2Viewer ctm_sas glTF")
    parser.add_argument("--out", type=Path, required=True,
                        help="Resources/Viewmodels/ct directory")
    parser.add_argument("--t-assets-root", type=Path, required=True,
                        help="Existing Resources/Viewmodels directory")
    parser.add_argument("--key", default="all", help="Weapon key or all")
    args = parser.parse_args()
    stage = args.stage.resolve()
    sas_path = args.sas_gltf.resolve()
    output = args.out.resolve()
    t_root = args.t_assets_root.resolve()
    if not output.is_relative_to(t_root) or output == t_root:
        raise prep.PrepareError("CT output must be inside the T asset root")
    manifest = json.loads((stage / "source-manifest.json").read_text(encoding="utf-8"))
    if manifest.get("format") != 1:
        raise prep.PrepareError("Unsupported source manifest format")
    keys = sorted(manifest["weapons"]) if args.key == "all" else [args.key]
    for key in keys:
        if key not in manifest["weapons"]:
            raise prep.PrepareError(f"Unknown weapon key: {key}")
        if not (t_root / key / "animated" / "animated.gltf").is_file():
            raise prep.PrepareError(f"Missing existing T animated viewmodel: {key}")

    t_arms_path = animated.stage_file(stage, manifest["arms"])
    sas = prep.read_gltf(sas_path)
    t_arms = prep.read_gltf(t_arms_path)
    rebound, weighted_count, extra_count = rebind(sas, sas_path, t_arms)
    source_dir = stage / "source" / "ct-arms"
    copy_source_dependencies(sas, sas_path, source_dir)
    rebound_path = source_dir / "ctm_sas_rebound.gltf"
    rebound_path.write_text(json.dumps(rebound, separators=(",", ":")),
                            encoding="utf-8")
    shared_dir = output / "shared" / "arms"
    write_shared_arms(rebound, rebound_path, shared_dir)
    arms_relative = rebound_path.relative_to(stage).as_posix()
    print(json.dumps({"ctArms": str(shared_dir / "arms.gltf"),
                      "weightedJoints": weighted_count,
                      "unweightedAgentOnlyJoints": extra_count}))

    failures = []
    for key in keys:
        try:
            result = animated.build_one(
                stage, key, manifest["weapons"][key], arms_relative, output,
                arms_dependency_dir=shared_dir,
                action_dependency_dir=t_root / key / "animated")
            print(json.dumps(result))
        except (KeyError, OSError, ValueError, prep.PrepareError) as error:
            failures.append(key)
            print(f"ERROR {key}: {error}", file=sys.stderr)
    if not failures:
        available = sorted(
            path.name for path in output.iterdir()
            if path.is_dir() and (path / "animated" / "animated.gltf").is_file()
            and (path / "animated" / "manifest.json").is_file())
        (output / "available.txt").write_text(
            "".join(key + "\n" for key in available), encoding="utf-8")
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
