#!/usr/bin/env python3
"""Copy Source 2 layer blend weights into standard glTF TEXCOORD_2.

Source stores blend weights in _TEXCOORD_4 (often aliased as COLOR_0). The
custom CS2/LayeredSurface shader reads TEXCOORD_2. glTFast's UV importer
requires contiguous TEXCOORD_n sets, so primitives that lack TEXCOORD_1 get a
dummy zero-filled TEXCOORD_1 before TEXCOORD_2 is added.
"""

from __future__ import annotations

import argparse
import json
import struct
import sys
from pathlib import Path

MARKER = "cs2ViewerLayerBlendUVs"
MARKER_VERSION = 2


def align4(value: int) -> int:
    return (value + 3) & ~3


def append_vec2(data: bytearray, views: list, accessors: list, count: int, fill) -> int:
    out = bytearray(count * 8)
    for i in range(count):
        x, y = fill(i)
        struct.pack_into("<ff", out, i * 8, float(x), float(y))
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
    accessor_index = len(accessors)
    accessors.append(
        {
            "bufferView": view_index,
            "componentType": 5126,
            "count": count,
            "type": "VEC2",
        }
    )
    return accessor_index


def restore_file(gltf_path: Path) -> int:
    doc = json.loads(gltf_path.read_text(encoding="utf-8"))
    extras = doc.setdefault("asset", {}).setdefault("extras", {})
    marker = extras.get(MARKER)
    if marker and marker.get("version") == MARKER_VERSION:
        return int(marker.get("added", 0))

    buffers = doc.get("buffers") or []
    if len(buffers) != 1 or not buffers[0].get("uri"):
        extras[MARKER] = {"version": MARKER_VERSION, "added": 0}
        gltf_path.write_text(json.dumps(doc, separators=(",", ":")), encoding="utf-8")
        return 0

    bin_path = gltf_path.parent / buffers[0]["uri"]
    data = bytearray(bin_path.read_bytes())
    accessors = doc.setdefault("accessors", [])
    views = doc.setdefault("bufferViews", [])
    added = 0
    filled_uv1 = 0

    for mesh in doc.get("meshes") or []:
        for prim in mesh.get("primitives") or []:
            attrs = prim.setdefault("attributes", {})
            if "_TEXCOORD_4" not in attrs:
                continue

            src = accessors[attrs["_TEXCOORD_4"]]
            if src.get("componentType") != 5126:
                raise ValueError(f"Unexpected _TEXCOORD_4 type in {gltf_path}")
            src_view = views[src["bufferView"]]
            src_width = {"VEC2": 2, "VEC3": 3, "VEC4": 4}[src["type"]]
            count = src["count"]
            src_stride = src_view.get("byteStride") or (4 * src_width)
            src_base = src_view.get("byteOffset", 0) + src.get("byteOffset", 0)

            # glTFast crashes if TEXCOORD_2 exists without TEXCOORD_1.
            if "TEXCOORD_1" not in attrs:
                attrs["TEXCOORD_1"] = append_vec2(
                    data, views, accessors, count, lambda _i: (0.0, 0.0)
                )
                filled_uv1 += 1

            if "TEXCOORD_2" not in attrs:
                def weight_at(i: int, _base=src_base, _stride=src_stride) -> tuple[float, float]:
                    weight = struct.unpack_from("<f", data, _base + i * _stride)[0]
                    return (float(weight), 0.0)

                attrs["TEXCOORD_2"] = append_vec2(data, views, accessors, count, weight_at)
                added += 1

    extras[MARKER] = {
        "version": MARKER_VERSION,
        "added": added,
        "filledUv1": filled_uv1,
    }
    buffers[0]["byteLength"] = len(data)
    bin_path.write_bytes(data)
    gltf_path.write_text(json.dumps(doc, separators=(",", ":")), encoding="utf-8")
    return added


def restore_parts_dir(parts: Path) -> tuple[int, int]:
    total = 0
    files = 0
    for gltf in sorted(parts.glob("*.gltf")):
        # Force re-run when upgrading from v1 (may have UV gaps).
        doc = json.loads(gltf.read_text(encoding="utf-8"))
        extras = doc.setdefault("asset", {}).setdefault("extras", {})
        marker = extras.get(MARKER)
        if marker and marker.get("version") != MARKER_VERSION:
            extras.pop(MARKER, None)
            gltf.write_text(json.dumps(doc, separators=(",", ":")), encoding="utf-8")

        n = restore_file(gltf)
        if n:
            files += 1
            total += n
            print(f"{gltf.name}: added TEXCOORD_2 on {n} prims")
        else:
            # Still may have filled UV1 gaps on already-restored files.
            marker = json.loads(gltf.read_text(encoding="utf-8")).get("asset", {}).get(
                "extras", {}
            ).get(MARKER)
            if marker and marker.get("filledUv1"):
                print(f"{gltf.name}: filled {marker['filledUv1']} dummy TEXCOORD_1 gap(s)")
    return total, files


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
        total, files = restore_parts_dir(args.parts_dir)
        print(f"Done. {total} primitives in {files} glTF files.")
        return 0

    total = 0
    files = 0
    for map_name in ("de_dust2", "de_inferno", "de_nuke"):
        parts = args.maps_root / map_name / "parts"
        if not parts.is_dir():
            continue
        print(f"=== {map_name} ===")
        t, f = restore_parts_dir(parts)
        total += t
        files += f
    print(f"Done. {total} primitives in {files} glTF files.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
