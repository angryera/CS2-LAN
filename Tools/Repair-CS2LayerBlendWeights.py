#!/usr/bin/env python3
"""Repair Dust2 blend weights destroyed by in-place COLOR_0 whitening.

VRF aliases COLOR_0 and _TEXCOORD_4 to the same accessor. Neutralize used to
overwrite that buffer with white, wiping soft layer blends. This restores
_TEXCOORD_4 from a pre-neutralize backup, writes a dedicated TEXCOORD_2 copy
for CS2/LayeredSurface, then rebinds COLOR_0 to a new all-white accessor.
"""

from __future__ import annotations

import argparse
import json
import struct
import sys
from pathlib import Path

MARKER = "cs2ViewerLayerBlendUVs"
TYPE_WIDTH = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}


def align4(value: int) -> int:
    return (value + 3) & ~3


def load_backup_weights(backup_gltf: Path) -> dict[str, tuple[int, bytes]]:
    doc = json.loads(backup_gltf.read_text(encoding="utf-8"))
    data = (backup_gltf.parent / doc["buffers"][0]["uri"]).read_bytes()
    out: dict[str, tuple[int, bytes]] = {}
    for mesh in doc.get("meshes") or []:
        name = mesh.get("name") or ""
        for prim in mesh.get("primitives") or []:
            attrs = prim.get("attributes") or {}
            if "_TEXCOORD_4" not in attrs:
                continue
            acc = doc["accessors"][attrs["_TEXCOORD_4"]]
            view = doc["bufferViews"][acc["bufferView"]]
            width = TYPE_WIDTH[acc["type"]]
            if acc["componentType"] != 5126:
                raise ValueError(f"Unexpected backup component type in {backup_gltf}")
            stride = view.get("byteStride") or (4 * width)
            base = view.get("byteOffset", 0) + acc.get("byteOffset", 0)
            packed = bytearray(acc["count"] * 4)
            for i in range(acc["count"]):
                weight = struct.unpack_from("<f", data, base + i * stride)[0]
                struct.pack_into("<f", packed, i * 4, float(weight))
            key = name
            if key in out:
                # Multiple primitives can share a mesh name prefix; disambiguate.
                key = f"{name}#{attrs['_TEXCOORD_4']}"
            out[name] = (acc["count"], bytes(packed))
    return out


def repair_file(gltf_path: Path, backup_gltf: Path) -> tuple[int, int]:
    backup = load_backup_weights(backup_gltf)
    doc = json.loads(gltf_path.read_text(encoding="utf-8"))
    buffers = doc.get("buffers") or []
    if len(buffers) != 1 or not buffers[0].get("uri"):
        return 0, 0

    bin_path = gltf_path.parent / buffers[0]["uri"]
    data = bytearray(bin_path.read_bytes())
    accessors = doc.setdefault("accessors", [])
    views = doc.setdefault("bufferViews", [])
    restored = 0
    texcoord2 = 0
    white_for_count: dict[int, int] = {}

    for mesh in doc.get("meshes") or []:
        name = mesh.get("name") or ""
        for prim in mesh.get("primitives") or []:
            attrs = prim.setdefault("attributes", {})
            if "_TEXCOORD_4" not in attrs:
                continue
            if name not in backup:
                raise ValueError(f"No backup weights for {gltf_path.name} mesh {name}")

            count, weights = backup[name]
            acc_index = attrs["_TEXCOORD_4"]
            acc = accessors[acc_index]
            if acc["count"] != count:
                raise ValueError(
                    f"Count mismatch for {name}: current {acc['count']} backup {count}"
                )
            view = views[acc["bufferView"]]
            width = TYPE_WIDTH[acc["type"]]
            if acc["componentType"] != 5126:
                raise ValueError(f"Unexpected _TEXCOORD_4 type in {gltf_path}")
            stride = view.get("byteStride") or (4 * width)
            base = view.get("byteOffset", 0) + acc.get("byteOffset", 0)
            for i in range(count):
                weight = struct.unpack_from("<f", weights, i * 4)[0]
                # Restore only the blend channel; keep other components zero.
                struct.pack_into("<f", data, base + i * stride, weight)
                for c in range(1, width):
                    struct.pack_into("<f", data, base + i * stride + 4 * c, 0.0)
            restored += 1

            # Dedicated TEXCOORD_2 copy for the layered shader.
            attrs.pop("TEXCOORD_2", None)
            out = bytearray(count * 8)
            for i in range(count):
                weight = struct.unpack_from("<f", weights, i * 4)[0]
                struct.pack_into("<ff", out, i * 8, float(weight), 0.0)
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
            attrs["TEXCOORD_2"] = accessor_index
            texcoord2 += 1

            # Rebind COLOR_0 to a unique white accessor so stock PBR stays untinted.
            if count not in white_for_count:
                width_c = 4
                white = bytearray()
                for _ in range(count):
                    white.extend(struct.pack("<ffff", 1.0, 1.0, 1.0, 1.0))
                offset = align4(len(data))
                if offset > len(data):
                    data.extend(b"\x00" * (offset - len(data)))
                data.extend(white)
                view_index = len(views)
                views.append(
                    {
                        "buffer": 0,
                        "byteOffset": offset,
                        "byteLength": len(white),
                        "target": 34962,
                    }
                )
                white_for_count[count] = len(accessors)
                accessors.append(
                    {
                        "bufferView": view_index,
                        "componentType": 5126,
                        "count": count,
                        "type": "VEC4",
                    }
                )
            attrs["COLOR_0"] = white_for_count[count]

    extras = doc.setdefault("asset", {}).setdefault("extras", {})
    extras[MARKER] = {"version": 2, "added": texcoord2, "restored": restored}
    buffers[0]["byteLength"] = len(data)
    bin_path.write_bytes(data)
    gltf_path.write_text(json.dumps(doc, separators=(",", ":")), encoding="utf-8")
    return restored, texcoord2


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "--parts-dir",
        type=Path,
        default=Path("UnityProject/Assets/Maps/de_dust2/parts"),
    )
    parser.add_argument(
        "--backup-dir",
        type=Path,
        default=Path(
            ".local/dust2-before-bark-color-fix-f9f21394d58743a088970365268e0fac"
        ),
    )
    args = parser.parse_args()
    if not args.backup_dir.is_dir():
        raise SystemExit(f"Backup dir missing: {args.backup_dir}")

    total_r = total_t = files = 0
    for gltf in sorted(args.parts_dir.glob("*.gltf")):
        backup = args.backup_dir / gltf.name
        if not backup.is_file():
            continue
        # Skip files with no _TEXCOORD_4 in backup.
        bak_doc = json.loads(backup.read_text(encoding="utf-8"))
        has = any(
            "_TEXCOORD_4" in (prim.get("attributes") or {})
            for mesh in bak_doc.get("meshes") or []
            for prim in mesh.get("primitives") or []
        )
        if not has:
            continue
        restored, added = repair_file(gltf, backup)
        if restored:
            files += 1
            total_r += restored
            total_t += added
            print(f"{gltf.name}: restored {restored} prims, TEXCOORD_2={added}")
    print(f"Done. restored={total_r} texcoord2={total_t} files={files}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
