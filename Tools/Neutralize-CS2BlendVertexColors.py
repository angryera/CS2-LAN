#!/usr/bin/env python3
"""Set map COLOR_0 blend weights to white so the stock glTF shader stops tinting.

Source 2 stores layer blend weights in COLOR_0. VRF often aliases the same
accessor as _TEXCOORD_4. Mutating COLOR_0 in place therefore wiped the only
copy of the blend weights.

This tool always installs a *new* white COLOR_0 accessor/view when whitening,
leaving _TEXCOORD_4 (and any TEXCOORD_2 copy) untouched.
"""

from __future__ import annotations

import argparse
import json
import struct
import sys
from pathlib import Path

TYPE_WIDTH = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}


def align4(value: int) -> int:
    return (value + 3) & ~3


def is_effectively_white(data: bytearray, accessor: dict, view: dict) -> bool:
    comp = accessor["componentType"]
    width = TYPE_WIDTH[accessor["type"]]
    count = accessor["count"]
    size = {5120: 1, 5121: 1, 5122: 2, 5123: 2, 5125: 4, 5126: 4}[comp]
    stride = view.get("byteStride") or (size * width)
    base = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
    sample = min(count, 64)
    for i in range(sample):
        off = base + i * stride
        if comp == 5126:
            vals = struct.unpack_from("<" + "f" * width, data, off)
            if any(abs(v - 1.0) > 0.02 for v in vals[: min(3, width)]):
                return False
        elif comp == 5121:
            vals = data[off : off + width]
            if any(abs(v - 255) > 5 for v in vals[: min(3, width)]):
                return False
        else:
            return False
    return True


def neutralize_file(gltf_path: Path) -> int:
    doc = json.loads(gltf_path.read_text(encoding="utf-8"))
    buffers = doc.get("buffers") or []
    if len(buffers) != 1 or not buffers[0].get("uri"):
        return 0

    bin_path = gltf_path.parent / buffers[0]["uri"]
    data = bytearray(bin_path.read_bytes())
    accessors = doc.setdefault("accessors", [])
    views = doc.setdefault("bufferViews", [])
    changed = 0
    rewritten: dict[int, int] = {}

    for mesh in doc.get("meshes") or []:
        for prim in mesh.get("primitives") or []:
            attrs = prim.get("attributes") or {}
            if "COLOR_0" not in attrs:
                continue

            old_index = attrs["COLOR_0"]
            if old_index in rewritten:
                attrs["COLOR_0"] = rewritten[old_index]
                continue

            accessor = accessors[old_index]
            view = views[accessor["bufferView"]]
            if view.get("buffer", 0) != 0:
                continue
            if is_effectively_white(data, accessor, view):
                continue

            width = TYPE_WIDTH[accessor["type"]]
            count = accessor["count"]
            out = bytearray()
            for _ in range(count):
                out.extend(struct.pack("<" + "f" * width, *([1.0] * width)))

            offset = align4(len(data))
            if offset > len(data):
                data.extend(b"\x00" * (offset - len(data)))
            data.extend(out)

            view_index = len(views)
            views.append(
                {
                    "buffer": 0,
                    "byteOffset": offset,
                    "byteLength": len(out),
                    "target": 34962,
                }
            )
            new_index = len(accessors)
            accessors.append(
                {
                    "bufferView": view_index,
                    "componentType": 5126,
                    "count": count,
                    "type": accessor["type"],
                }
            )
            rewritten[old_index] = new_index
            attrs["COLOR_0"] = new_index
            # _TEXCOORD_4 keeps pointing at old_index when it was aliased.
            changed += 1

    if changed:
        buffers[0]["byteLength"] = len(data)
        bin_path.write_bytes(data)
        gltf_path.write_text(json.dumps(doc, separators=(",", ":")), encoding="utf-8")
    return changed


def neutralize_parts_dir(parts: Path) -> tuple[int, int]:
    total = 0
    files = 0
    for gltf in sorted(parts.glob("*.gltf")):
        n = neutralize_file(gltf)
        if n:
            files += 1
            total += n
            print(f"{gltf.name}: rebinding {n} COLOR_0 accessor(s) to white")
    return total, files


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--parts-dir", type=Path, default=None)
    parser.add_argument(
        "--maps-root",
        type=Path,
        default=Path("UnityProject/Assets/Maps"),
        help="Folder containing de_dust2/de_inferno/de_nuke parts",
    )
    args = parser.parse_args()
    if args.parts_dir is not None:
        total, files = neutralize_parts_dir(args.parts_dir)
        print(f"Done. {total} accessors in {files} glTF files.")
        return 0

    total = 0
    files = 0
    for map_name in ("de_dust2", "de_inferno", "de_nuke"):
        parts = args.maps_root / map_name / "parts"
        if not parts.is_dir():
            continue
        t, f = neutralize_parts_dir(parts)
        total += t
        files += f
    print(f"Done. {total} accessors in {files} glTF files.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
