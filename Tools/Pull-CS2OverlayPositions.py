#!/usr/bin/env python3
"""Pull Source 2 overlay / decal meshes back onto the surface.

Source 2 Viewer writes F_OVERLAY / mesh_overlay positions already in meters,
then adds 0.01 / 0.0254 m along the normal (~0.39 m) instead of a 1 cm depth
bias. That floats road lines and wall decals above the brush and looks like a
second white stripe. This rewrites those position accessors in place, leaves a
2 mm bias so cards do not z-fight, and records a marker so it is not applied
twice.
"""

from __future__ import annotations

import argparse
import json
import os
import struct
import sys
from pathlib import Path

OFFSET = 0.01 / 0.0254
BIAS = 0.002
PULL = OFFSET - BIAS
MARKER = "cs2OverlayNormalPull"


def overlay_materials(doc: dict) -> set[int]:
    found: set[int] = set()
    for index, material in enumerate(doc.get("materials") or []):
        flags = ((material.get("extras") or {}).get("vmat") or {}).get("IntParams") or {}
        if (
            flags.get("F_OVERLAY") == 1
            or flags.get("F_DEPTHBIAS") == 1
            or flags.get("F_DEPTH_BIAS") == 1
        ):
            found.add(index)
    return found


def accessor_layout(doc: dict, accessor_index: int):
    accessor = doc["accessors"][accessor_index]
    if (
        accessor.get("componentType") != 5126
        or accessor.get("type") != "VEC3"
        or accessor.get("normalized")
    ):
        raise ValueError(f"position accessor {accessor_index} is not float VEC3")
    view = doc["bufferViews"][accessor["bufferView"]]
    if view.get("buffer", 0) != 0:
        raise ValueError(f"accessor {accessor_index} is not in buffer 0")
    stride = view.get("byteStride", 12)
    start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
    return accessor, start, stride


def rewrite(path: Path) -> dict:
    doc = json.loads(path.read_text(encoding="utf-8"))
    extras = doc.setdefault("asset", {}).setdefault("extras", {})
    already = extras.get(MARKER, {}).get("version", 0)
    if already >= 2:
        return {"file": path.name, "skipped": "already pulled"}

    overlay_mats = overlay_materials(doc)
    overlay_uses: dict[int, set[int]] = {}
    other_positions: set[int] = set()
    for mesh in doc.get("meshes") or []:
        named_card = "mesh_overlay" in (mesh.get("name") or "")
        for primitive in mesh.get("primitives") or []:
            attributes = primitive.get("attributes") or {}
            position = attributes.get("POSITION")
            if position is None:
                continue
            flagged = primitive.get("material") in overlay_mats
            # Version 1 already moved F_OVERLAY cards. Blend-mode decals are
            # separate mesh_overlay primitives and still carry the same offset.
            if (flagged or named_card) and not (already >= 1 and flagged):
                normal = attributes.get("NORMAL")
                if normal is None:
                    raise ValueError(f"{path.name} overlay primitive has no NORMAL")
                overlay_uses.setdefault(position, set()).add(normal)
            else:
                other_positions.add(position)

    shared = sorted(set(overlay_uses) & other_positions)
    targets = [index for index in overlay_uses if index not in other_positions]
    ambiguous = [index for index in targets if len(overlay_uses[index]) != 1]
    targets = [index for index in targets if len(overlay_uses[index]) == 1]
    if not targets:
        return {
            "file": path.name,
            "overlays": 0,
            "shared": shared,
            "ambiguous": ambiguous,
        }

    bin_path = path.with_suffix(".bin")
    original = bin_path.read_bytes()
    data = bytearray(original)
    vertices = 0
    for position_index in targets:
        normal_index = next(iter(overlay_uses[position_index]))
        position, position_start, position_stride = accessor_layout(doc, position_index)
        normal, normal_start, normal_stride = accessor_layout(doc, normal_index)
        count = position["count"]
        if normal["count"] < count:
            raise ValueError(
                f"{path.name} normal accessor {normal_index} is shorter than positions"
            )
        minimum = [float("inf"), float("inf"), float("inf")]
        maximum = [float("-inf"), float("-inf"), float("-inf")]
        for vertex in range(count):
            position_at = position_start + vertex * position_stride
            normal_at = normal_start + vertex * normal_stride
            px, py, pz = struct.unpack_from("<3f", data, position_at)
            nx, ny, nz = struct.unpack_from("<3f", data, normal_at)
            pulled = (px - PULL * nx, py - PULL * ny, pz - PULL * nz)
            struct.pack_into("<3f", data, position_at, *pulled)
            for axis in range(3):
                minimum[axis] = min(minimum[axis], pulled[axis])
                maximum[axis] = max(maximum[axis], pulled[axis])
        position["min"] = minimum
        position["max"] = maximum
        vertices += count

    previous = extras.get(MARKER, {}).get("vertices", 0)
    extras[MARKER] = {
        "version": 2,
        "removedMeters": PULL,
        "remainingBiasMeters": BIAS,
        "vertices": previous + vertices,
    }
    text = json.dumps(doc, separators=(",", ":"))
    bin_tmp = bin_path.with_suffix(".bin.pulltmp")
    json_tmp = path.with_suffix(".gltf.pulltmp")
    bin_tmp.write_bytes(data)
    json_tmp.write_text(text, encoding="utf-8")
    os.replace(bin_tmp, bin_path)
    try:
        os.replace(json_tmp, path)
    except Exception:
        bin_path.write_bytes(original)
        raise
    return {
        "file": path.name,
        "accessors": len(targets),
        "vertices": vertices,
        "sharedSkipped": shared,
        "ambiguousSkipped": ambiguous,
    }


def pull_parts_dir(parts: Path) -> int:
    total = 0
    for path in sorted(parts.glob("*.gltf")):
        result = rewrite(path)
        verts = int(result.get("vertices") or 0)
        if verts or result.get("skipped") or result.get("shared") or result.get("ambiguous"):
            print(result)
        total += verts
    return total


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--parts-dir", type=Path, default=None)
    parser.add_argument(
        "--maps-root",
        type=Path,
        default=Path("UnityProject/Assets/Maps"),
    )
    args = parser.parse_args()

    if args.parts_dir is not None:
        total = pull_parts_dir(args.parts_dir)
        print(f"Done. Pulled {total} overlay vertices.")
        return 0

    total = 0
    for map_name in ("de_dust2", "de_inferno", "de_nuke"):
        parts = args.maps_root / map_name / "parts"
        if not parts.is_dir():
            continue
        print(f"=== {map_name} ===")
        total += pull_parts_dir(parts)
    print(f"Done. Pulled {total} overlay vertices.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
