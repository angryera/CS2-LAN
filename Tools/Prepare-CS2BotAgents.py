"""Merge official third-person CS2 agent models and verified world clips.

Export-CS2BotAgents.ps1 creates the glTF sources and Source 2 timing metadata.
This preparer retargets by exact bone name to each official agent skeleton,
excludes locomotion root translation, and removes lower-body tracks from upper
actions. Source2Viewer collapses some static two-frame holds to one key at zero;
for those clips only, a repeated key at the official duration is added so the
imported Unity clip retains its source playback length without changing pose.

Outputs remain staged until inspected, then can be copied to Unity Resources.
"""

from __future__ import annotations

import argparse
import copy
import importlib.util
import json
import shutil
import struct
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
DEFAULT_STAGE = ROOT / ".local/bot-animation-probe"
DEFAULT_OUT = ROOT / ".local/animated-botagents-expanded"
DEFAULT_AGENTS = ROOT / "UnityProject/Assets/Resources/Agents"
DEFAULT_CATALOG = ROOT / "Tools/CS2BotAnimationCatalog.json"

spec = importlib.util.spec_from_file_location(
    "prepare_viewmodel", ROOT / "Tools/Prepare-CS2AnimatedViewmodels.py")
helper = importlib.util.module_from_spec(spec)
assert spec.loader is not None
spec.loader.exec_module(helper)


def source_gltf(stage: Path, side: str, source: str) -> Path:
    return stage / side / source.replace(".vmdl_c", ".gltf")


def max_animation_time(model: dict, animation: dict) -> float:
    return max((model["accessors"][sampler["input"]].get("max", [0])[0]
                for sampler in animation["samplers"]), default=0.0)


def append_static_hold_key(model: dict, animation: dict, out: Path,
                           name: str, source_duration: float) -> bool:
    """Give a static one-key clip its official duration, preserving its pose."""
    if source_duration <= 0 or max_animation_time(model, animation) > 1e-5:
        return False
    for channel in animation["channels"]:
        if channel["target"]["path"] != "rotation":
            continue
        sampler = animation["samplers"][channel["sampler"]]
        output = model["accessors"][sampler["output"]]
        if (output["count"] != 1 or output["componentType"] != 5126 or
                output["type"] != "VEC4" or "sparse" in output):
            continue
        view = model["bufferViews"][output["bufferView"]]
        if view.get("byteStride", 16) != 16:
            continue
        binary = out / model["buffers"][view["buffer"]]["uri"]
        offset = view.get("byteOffset", 0) + output.get("byteOffset", 0)
        with binary.open("rb") as stream:
            stream.seek(offset)
            value = stream.read(16)
        if len(value) != 16:
            raise ValueError(f"Truncated static rotation key in {binary}")
        hold_bytes = struct.pack("<2f", 0.0, source_duration) + value + value
        hold_file = f"clip_{name}_hold.bin"
        (out / hold_file).write_bytes(hold_bytes)
        buffer_idx = len(model["buffers"])
        model["buffers"].append({"uri": hold_file,
                                 "byteLength": len(hold_bytes)})
        time_view_idx = len(model["bufferViews"])
        model["bufferViews"].extend([
            {"buffer": buffer_idx, "byteOffset": 0, "byteLength": 8},
            {"buffer": buffer_idx, "byteOffset": 8, "byteLength": 32},
        ])
        time_accessor_idx = len(model["accessors"])
        model["accessors"].extend([
            {"bufferView": time_view_idx, "componentType": 5126,
             "count": 2, "type": "SCALAR", "min": [0.0],
             "max": [source_duration]},
            {"bufferView": time_view_idx + 1, "componentType": 5126,
             "count": 2, "type": "VEC4"},
        ])
        sampler["input"] = time_accessor_idx
        sampler["output"] = time_accessor_idx + 1
        return True
    raise ValueError(f"No suitable static rotation channel in {name}")


def append_clip(model: dict, source: Path, out: Path, entry: dict,
                source_info: dict, nodes: dict[str, int]) -> tuple[int, bool, float]:
    clip = json.loads(source.read_text(encoding="utf-8"))
    if len(clip.get("animations", [])) != 1:
        raise ValueError(f"Expected one animation in {source}")
    for buffer_index, buffer in enumerate(clip["buffers"]):
        original = source.parent / buffer["uri"]
        destination = f"clip_{entry['name']}_{buffer_index}.bin"
        shutil.copyfile(original, out / destination)
        buffer["uri"] = destination
    buffer_offset = len(model["buffers"])
    view_offset = len(model["bufferViews"])
    accessor_offset = len(model["accessors"])
    for view in clip["bufferViews"]:
        view["buffer"] += buffer_offset
    for accessor in clip["accessors"]:
        if "bufferView" in accessor:
            accessor["bufferView"] += view_offset
        if "sparse" in accessor:
            raise ValueError(f"Sparse animation accessor in {source}")
    model["buffers"].extend(clip["buffers"])
    model["bufferViews"].extend(clip["bufferViews"])
    model["accessors"].extend(clip["accessors"])
    animation = clip["animations"][0]
    kept = []
    for channel in animation["channels"]:
        target = channel["target"]
        bone = clip["nodes"][target["node"]].get("name")
        if bone not in nodes:
            continue
        if bone == "root_motion" and target["path"] != "rotation":
            # Source clips store their skeleton in Z-up coordinates. Keep the
            # constant rotation that converts the model to Unity Y-up, while
            # movement authority supplies all root translation and scale.
            continue
        if entry["layer"] == "upper" and (
                bone == "pelvis" or
                bone.startswith(("leg_", "ankle_", "ball_"))):
            # Upper-body actions retain the simultaneously evaluated stance
            # and locomotion pose of the legs.
            continue
        target["node"] = nodes[bone]
        kept.append(channel)
    if len(kept) < 150:
        raise ValueError(f"Too few compatible tracks in {source}: {len(kept)}")
    used = sorted({channel["sampler"] for channel in kept})
    renumber = {old: new for new, old in enumerate(used)}
    animation["samplers"] = [animation["samplers"][i] for i in used]
    for sampler in animation["samplers"]:
        sampler["input"] += accessor_offset
        sampler["output"] += accessor_offset
    for channel in kept:
        channel["sampler"] = renumber[channel["sampler"]]
    animation["channels"] = kept
    animation["name"] = entry["name"]
    model.setdefault("animations", []).append(animation)
    source_duration = source_info["durationSeconds"]
    if source_duration is None:
        raise ValueError(f"Source duration missing for {entry['name']}")
    hold_restored = append_static_hold_key(model, animation, out,
                                           entry["name"], source_duration)
    return len(kept), hold_restored, max_animation_time(model, animation)


def build_agent(agent: dict, catalog: dict, stage: Path, out_root: Path,
                agents: Path, metadata: dict) -> list[dict]:
    name = agent["name"]
    source = source_gltf(stage, agent["side"], agent["source"])
    out = out_root / name
    out.mkdir(parents=True, exist_ok=True)
    model = json.loads(source.read_text(encoding="utf-8"))
    if model.get("animations"):
        raise ValueError(f"Unexpected model animations in {source}")
    if len(model.get("skins", [])) != 2 or len(model.get("meshes", [])) != 2:
        raise ValueError(f"Expected body and glove skin/mesh in {source}")
    for index, buffer in enumerate(model["buffers"]):
        destination = f"agent_{index}.bin"
        shutil.copyfile(source.parent / buffer["uri"], out / destination)
        buffer["uri"] = destination
    for image in model["images"]:
        texture = agents / name / image["uri"]
        if not texture.is_file():
            raise ValueError(f"Missing official agent texture: {texture}")
        image["uri"] = f"../../{name}/{texture.name}"
    for material in model["materials"]:
        if material.get("alphaMode", "OPAQUE") != "OPAQUE":
            raise ValueError(f"Transparent agent material: {material.get('name')}")
    nodes = {node["name"]: i for i, node in enumerate(model["nodes"])
             if "name" in node}
    if len(nodes) != sum("name" in node for node in model["nodes"]):
        raise ValueError("Duplicate model node names")
    if not {"root_motion", "pelvis", "hand_L", "hand_R", "wpn"} <= nodes.keys():
        raise ValueError(f"Missing expected official model bones in {name}")
    reports = []
    for entry in catalog["clips"]:
        if "aliasOf" in entry:
            original = next((a for a in model["animations"]
                             if a["name"] == entry["aliasOf"]), None)
            if original is None:
                raise ValueError(f"Unresolved clip alias: {entry['name']}")
            alias = copy.deepcopy(original)
            alias["name"] = entry["name"]
            model["animations"].append(alias)
            original_report = next(r for r in reports
                                   if r["name"] == entry["aliasOf"])
            reports.append({**original_report, "name": entry["name"],
                            "aliasOf": entry["aliasOf"]})
            continue
        clip_source = stage / f"clip-{entry['name']}.gltf"
        if not clip_source.is_file():
            raise ValueError(f"Missing exported clip: {clip_source}")
        source_info = metadata.get(entry["name"])
        if source_info is None or source_info["source"] != entry["source"]:
            raise ValueError(f"Source metadata mismatch: {entry['name']}")
        tracks, hold_restored, imported_duration = append_clip(
            model, clip_source, out, entry, source_info, nodes)
        reports.append({
            "name": entry["name"], "source": entry["source"],
            "purpose": entry["purpose"], "family": entry["family"],
            "layer": entry["layer"], "loop": entry["loop"],
            "sourceFrameCount": source_info["frameCount"],
            "sourceDurationSeconds": source_info["durationSeconds"],
            "sourceIsAdditive": source_info["isAdditive"],
            "events": source_info["events"],
            "importedDurationSeconds": imported_duration,
            "retargetedChannels": tracks,
            "staticHoldKeyRestored": hold_restored,
            "note": entry.get("note", ""),
            "conversionStatus": "prepared for Unity glTF import",
        })
    split = helper.split_multi_primitive_meshes(model)
    if any(len(mesh["primitives"]) != 1 for mesh in model["meshes"]):
        raise ValueError("Multi-primitive mesh remains")
    model["asset"]["generator"] = "Prepare-CS2BotAgents.py"
    (out / "animated.gltf").write_text(
        json.dumps(model, separators=(",", ":")), encoding="utf-8")
    print(f"{name}: {len(reports)} official world animations, "
          f"{sum(r['staticHoldKeyRestored'] for r in reports)} static hold keys "
          f"restored (including aliases), {split} mesh splits")
    return reports


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--stage", type=Path, default=DEFAULT_STAGE)
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT)
    parser.add_argument("--agents", type=Path, default=DEFAULT_AGENTS)
    parser.add_argument("--catalog", type=Path, default=DEFAULT_CATALOG)
    args = parser.parse_args()
    stage, out_root, agents = (args.stage.resolve(), args.out.resolve(),
                               args.agents.resolve())
    catalog = json.loads(args.catalog.read_text(encoding="utf-8"))
    if catalog.get("schema") != 1:
        raise ValueError("Unsupported source catalog schema")
    meta_path = stage / "source-metadata.json"
    source_metadata = json.loads(meta_path.read_text(encoding="utf-8-sig"))
    metadata = {item["name"]: item for item in source_metadata}
    out_root.mkdir(parents=True, exist_ok=True)
    reports = {}
    for agent in catalog["models"]:
        reports[agent["name"]] = build_agent(
            agent, catalog, stage, out_root, agents, metadata)
    leet = reports[catalog["models"][0]["name"]]
    for other in reports.values():
        if [r["name"] for r in other] != [r["name"] for r in leet]:
            raise ValueError("Agent animation sets differ")
    source_map = {
        "schema": 1, "archive": catalog["sourceArchive"],
        "characterSkeleton": catalog["characterSkeleton"],
        "modelSources": catalog["models"],
        "graphSources": catalog["graphSources"],
        "clips": leet,
        "compatibility": [agent["name"] for agent in catalog["models"]],
    }
    (out_root / "world-animation-resource-map.json").write_text(
        json.dumps(source_map, indent=2) + "\n", encoding="utf-8")
    with (out_root / "world-animation-sources.txt").open(
            "w", encoding="utf-8", newline="\n") as stream:
        for report in leet:
            note = report["purpose"]
            if report["note"]:
                note += "; " + report["note"]
            stream.write(f"{report['name']}\t{report['source']}\t{note}\n")
    print(f"Wrote source map and timing metadata for {len(leet)} names")


if __name__ == "__main__":
    main()
