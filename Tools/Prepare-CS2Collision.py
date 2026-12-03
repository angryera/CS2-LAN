#!/usr/bin/env python3
"""Turn Source2Viewer physics glTF into small, collision-only glTF parts.

The exporter stores collision positions in Source units and applies the Source
to glTF meter conversion in each node transform. Triangle centroids are tiled
after that transform; output vertices stay in node-local coordinates so the
original placement and winding are preserved. Only positions and triangle
indices are written. Each output glTF has one accompanying BIN and no material
or texture references.
"""

from __future__ import annotations

import argparse
import array
import json
import math
import mmap
import re
import struct
import sys
import tempfile
from collections import OrderedDict
from dataclasses import dataclass
from pathlib import Path
from urllib.parse import unquote, urlsplit


IDENTITY = (1.0, 0.0, 0.0, 0.0,
            0.0, 1.0, 0.0, 0.0,
            0.0, 0.0, 1.0, 0.0,
            0.0, 0.0, 0.0, 1.0)
INDEX_FORMATS = {5121: ("<B", 1), 5123: ("<H", 2), 5125: ("<I", 4)}
PLAYER_TAGS = {"playerclip", "passbullets", "window"}
NON_PLAYER_ONLY_TAGS = {"npcclip", "blocklight", "blocksound", "water"}
GRENADECLIP_TAGS = {"grenadeclip", "csgogrenadeclip"}
ENTITY_COLLISION_NAMES = {"prop_physics_multiplayer", "prop_dynamic", "prop_door_rotating",
                          "func_breakable", "func_brush", "func_button"}
TRIANGLE_RECORD = struct.Struct("<III")


def local_uri(uri: str, base: Path) -> Path:
    parsed = urlsplit(uri)
    if parsed.scheme or parsed.netloc or parsed.query or parsed.fragment:
        raise ValueError(f"Expected a relative BIN URI, got {uri!r}")
    relative = Path(unquote(parsed.path).replace("\\", "/"))
    if relative.is_absolute() or ".." in relative.parts:
        raise ValueError(f"BIN URI escapes input directory: {uri!r}")
    root = base.resolve()
    result = (root / relative).resolve()
    if not result.is_relative_to(root):
        raise ValueError(f"BIN URI escapes input directory: {uri!r}")
    return result


def normalized_tags(extras: dict) -> set[str]:
    raw = extras.get("InteractAs", [])
    if isinstance(raw, str):
        raw = [raw]
    if not isinstance(raw, list):
        raise ValueError(f"Unsupported InteractAs value: {raw!r}")
    return {re.sub(r"[^a-z0-9]", "", tag.lower())
            for tag in raw if isinstance(tag, str) and tag.strip()}


def keep_collision(extras: dict) -> bool:
    tags = normalized_tags(extras)
    # Sky can be a deliberate world boundary, so retain it. Grenade-only
    # clipping is not player collision. Explicit player tags take precedence
    # over light/audio/NPC helper tags on a mixed group.
    if tags & PLAYER_TAGS:
        return True
    if tags & GRENADECLIP_TAGS:
        return False
    if tags and tags <= NON_PLAYER_ONLY_TAGS:
        return False
    return True


def multiply(a: tuple[float, ...], b: tuple[float, ...]) -> tuple[float, ...]:
    """Multiply glTF column-major 4x4 matrices."""
    return tuple(sum(a[k * 4 + row] * b[col * 4 + k] for k in range(4))
                 for col in range(4) for row in range(4))


def local_matrix(node: dict) -> tuple[float, ...]:
    if "matrix" in node:
        matrix = tuple(node["matrix"])
        if len(matrix) != 16:
            raise ValueError("Node matrix must contain 16 values")
        return matrix
    x, y, z, w = node.get("rotation", [0, 0, 0, 1])
    sx, sy, sz = node.get("scale", [1, 1, 1])
    tx, ty, tz = node.get("translation", [0, 0, 0])
    return ((1 - 2 * (y*y + z*z)) * sx, (2 * (x*y + z*w)) * sx,
            (2 * (x*z - y*w)) * sx, 0.0,
            (2 * (x*y - z*w)) * sy, (1 - 2 * (x*x + z*z)) * sy,
            (2 * (y*z + x*w)) * sy, 0.0,
            (2 * (x*z + y*w)) * sz, (2 * (y*z - x*w)) * sz,
            (1 - 2 * (x*x + y*y)) * sz, 0.0,
            tx, ty, tz, 1.0)


def transformed(matrix: tuple[float, ...], point: tuple[float, float, float]) -> tuple[float, float, float]:
    x, y, z = point
    return (matrix[0]*x + matrix[4]*y + matrix[8]*z + matrix[12],
            matrix[1]*x + matrix[5]*y + matrix[9]*z + matrix[13],
            matrix[2]*x + matrix[6]*y + matrix[10]*z + matrix[14])


@dataclass(frozen=True)
class Instance:
    mesh_id: int
    name: str
    matrix: tuple[float, ...]
    extras: dict


def mesh_instances(doc: dict, entity_physics: bool = False) -> list[Instance]:
    nodes = doc["nodes"]
    instances: list[Instance] = []

    def visit(node_id: int, parent: tuple[float, ...], ancestors: frozenset[int]) -> None:
        if node_id in ancestors:
            raise ValueError("Cycle in glTF node hierarchy")
        node = nodes[node_id]
        matrix = multiply(parent, local_matrix(node))
        if "mesh" in node:
            mesh = doc["meshes"][node["mesh"]]
            extras = node.get("extras", mesh.get("extras", {}))
            name = node.get("name", mesh.get("name", "collision"))
            if keep_collision(extras) and (not entity_physics or name.lower() in ENTITY_COLLISION_NAMES):
                instances.append(Instance(node["mesh"], name,
                                          matrix, extras))
        for child in node.get("children", []):
            visit(child, matrix, ancestors | {node_id})

    for scene in doc["scenes"]:
        for root in scene["nodes"]:
            visit(root, IDENTITY, frozenset())
    return instances


class AccessorView:
    def __init__(self, doc: dict, data: mmap.mmap, accessor_id: int, position: bool):
        accessor = doc["accessors"][accessor_id]
        if "sparse" in accessor or "bufferView" not in accessor:
            raise ValueError("Sparse or viewless accessors are unsupported")
        view = doc["bufferViews"][accessor["bufferView"]]
        if view["buffer"] != 0:
            raise ValueError("Only one external BIN is supported")
        self.count = accessor["count"]
        self.data = data
        if position:
            if accessor["componentType"] != 5126 or accessor["type"] != "VEC3":
                raise ValueError("POSITION must be FLOAT VEC3")
            self.format, self.width = "<fff", 12
        else:
            if accessor["type"] != "SCALAR" or accessor["componentType"] not in INDEX_FORMATS:
                raise ValueError("Indices must be unsigned SCALAR values")
            self.format, self.width = INDEX_FORMATS[accessor["componentType"]]
        self.stride = view.get("byteStride", self.width)
        self.offset = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
        view_end = view.get("byteOffset", 0) + view["byteLength"]
        if self.stride < self.width or self.offset < 0 or (self.count and
                self.offset + (self.count - 1) * self.stride + self.width > min(view_end, len(data))):
            raise ValueError("Accessor exceeds its buffer view")

    def value(self, index: int):
        if not 0 <= index < self.count:
            raise ValueError(f"Index {index} exceeds accessor count {self.count}")
        return struct.unpack_from(self.format, self.data, self.offset + index * self.stride)

    def raw_position(self, index: int) -> bytes:
        if not 0 <= index < self.count:
            raise ValueError(f"Vertex {index} exceeds POSITION count {self.count}")
        offset = self.offset + index * self.stride
        return self.data[offset:offset + 12]


@dataclass
class Bucket:
    path: Path
    instance_id: int
    primitive_id: int
    tile: tuple[int, int, int]
    triangles: int = 0


class Buckets:
    def __init__(self, directory: Path):
        self.directory = directory
        self.items: dict[tuple[int, int, int, int, int], Bucket] = {}
        self.open_files: OrderedDict[Path, object] = OrderedDict()

    def append(self, instance_id: int, primitive_id: int, tile: tuple[int, int, int],
               indices: tuple[int, int, int]) -> None:
        key = (instance_id, primitive_id, *tile)
        bucket = self.items.get(key)
        if bucket is None:
            bucket = Bucket(self.directory / f"bucket_{len(self.items):06d}.bin", instance_id, primitive_id, tile)
            self.items[key] = bucket
        stream = self.open_files.get(bucket.path)
        if stream is None:
            if len(self.open_files) >= 64:
                _, old = self.open_files.popitem(last=False)
                old.close()
            stream = bucket.path.open("ab", buffering=64 * 1024)
            self.open_files[bucket.path] = stream
        else:
            self.open_files.move_to_end(bucket.path)
        stream.write(TRIANGLE_RECORD.pack(*indices))
        bucket.triangles += 1

    def close(self) -> None:
        for stream in self.open_files.values():
            stream.close()
        self.open_files.clear()


class MeshChunk:
    def __init__(self):
        self.positions = bytearray()
        self.indices = array.array("I")
        self.lookup: dict[bytes, int] = {}
        self.low = [math.inf] * 3
        self.high = [-math.inf] * 3

    @property
    def triangles(self) -> int:
        return len(self.indices) // 3

    def add(self, points: tuple[bytes, bytes, bytes]) -> None:
        for raw in points:
            index = self.lookup.get(raw)
            if index is None:
                index = len(self.lookup)
                self.lookup[raw] = index
                self.positions.extend(raw)
                x, y, z = struct.unpack("<fff", raw)
                for axis, value in enumerate((x, y, z)):
                    self.low[axis] = min(self.low[axis], value)
                    self.high[axis] = max(self.high[axis], value)
            self.indices.append(index)


class PartWriter:
    def __init__(self, output_dir: Path, stem: str, max_bytes: int):
        self.output_dir = output_dir
        self.stem = stem
        self.max_bytes = max_bytes
        self.part_number = 1
        self.paths: list[Path] = []
        self._reset()

    def _reset(self) -> None:
        name = f"{self.stem}_collision_part_{self.part_number:03d}"
        self.name = name
        self.binary = bytearray()
        self.doc = {"asset": {"version": "2.0", "generator": "Prepare-CS2Collision.py"},
                    "buffers": [{"byteLength": 0, "uri": name + ".bin"}],
                    "bufferViews": [], "accessors": [], "meshes": [], "nodes": [],
                    "scenes": [{"nodes": []}], "scene": 0}

    def _json(self) -> bytes:
        return json.dumps(self.doc, separators=(",", ":"), ensure_ascii=False).encode("utf-8")

    def add(self, chunk: MeshChunk, instance: Instance, tile: tuple[int, int, int], sequence: int) -> None:
        if not chunk.triangles:
            return
        if chunk.indices.itemsize != 4:
            raise ValueError("This Python platform has non-32-bit unsigned int arrays")
        if sys.byteorder != "little":
            chunk.indices.byteswap()
        index_bytes = chunk.indices.tobytes()
        name = f"{instance.name}_tile_{tile[0]}_{tile[1]}_{tile[2]}_{sequence}"
        while True:
            before = len(self.binary)
            position_offset = before
            index_offset = position_offset + len(chunk.positions)
            position_view = len(self.doc["bufferViews"])
            index_view = position_view + 1
            position_accessor = len(self.doc["accessors"])
            index_accessor = position_accessor + 1
            mesh_id = len(self.doc["meshes"])
            node_id = len(self.doc["nodes"])
            self.doc["bufferViews"].extend([
                {"buffer": 0, "byteOffset": position_offset, "byteLength": len(chunk.positions), "target": 34962},
                {"buffer": 0, "byteOffset": index_offset, "byteLength": len(index_bytes), "target": 34963}])
            self.doc["accessors"].extend([
                {"bufferView": position_view, "componentType": 5126, "count": len(chunk.lookup),
                 "type": "VEC3", "min": chunk.low, "max": chunk.high},
                {"bufferView": index_view, "componentType": 5125, "count": len(chunk.indices),
                 "type": "SCALAR"}])
            self.doc["meshes"].append({"name": name, "primitives": [
                {"attributes": {"POSITION": position_accessor}, "indices": index_accessor}]})
            extras = dict(instance.extras)
            extras["collisionTile"] = list(tile)
            self.doc["nodes"].append({"name": name, "matrix": list(instance.matrix),
                                      "mesh": mesh_id, "extras": extras})
            self.doc["scenes"][0]["nodes"].append(node_id)
            prospective = index_offset + len(index_bytes)
            self.doc["buffers"][0]["byteLength"] = prospective
            if prospective + len(self._json()) <= self.max_bytes:
                self.binary.extend(chunk.positions)
                self.binary.extend(index_bytes)
                return
            for field in ("bufferViews", "accessors", "meshes", "nodes"):
                self.doc[field] = self.doc[field][:-(2 if field in ("bufferViews", "accessors") else 1)]
            self.doc["scenes"][0]["nodes"].pop()
            self.doc["buffers"][0]["byteLength"] = before
            if not self.binary:
                raise ValueError("A single collision mesh exceeds --max-part-mb")
            self.flush()

    def flush(self) -> None:
        if not self.doc["nodes"]:
            return
        gltf_path = self.output_dir / (self.name + ".gltf")
        bin_path = self.output_dir / (self.name + ".bin")
        gltf_path.write_bytes(self._json())
        bin_path.write_bytes(self.binary)
        self.paths.append(gltf_path)
        self.part_number += 1
        self._reset()


def prepare(source: Path, output_dir: Path, tile_size_source: float = 512.0,
            max_triangles_per_mesh: int = 50_000, max_part_bytes: int = 40 * 1024 * 1024,
            entity_physics: bool = False) -> dict:
    if tile_size_source <= 0 or max_triangles_per_mesh <= 0 or max_part_bytes <= 0:
        raise ValueError("Tile size, triangle cap, and part size must be positive")
    source = source.resolve()
    output_dir = output_dir.resolve()
    doc = json.loads(source.read_text(encoding="utf-8"))
    if len(doc.get("buffers", [])) != 1 or not doc.get("scenes"):
        raise ValueError("Expected a glTF with one external BIN and at least one scene")
    bin_path = local_uri(doc["buffers"][0]["uri"], source.parent)
    if bin_path.stat().st_size != doc["buffers"][0]["byteLength"]:
        raise ValueError("Source BIN size differs from glTF buffer.byteLength")
    instances = mesh_instances(doc, entity_physics)
    output_dir.mkdir(parents=True, exist_ok=True)
    stats = {"instances": len(instances), "triangles": 0, "dropped_degenerate": 0, "parts": 0}
    writer = PartWriter(output_dir, source.stem, max_part_bytes)
    with bin_path.open("rb") as binary_file, mmap.mmap(binary_file.fileno(), 0, access=mmap.ACCESS_READ) as data:
        with tempfile.TemporaryDirectory(prefix=".cs2_collision_", dir=output_dir) as temporary:
            buckets = Buckets(Path(temporary))
            for instance_id, instance in enumerate(instances):
                for primitive_id, primitive in enumerate(doc["meshes"][instance.mesh_id]["primitives"]):
                    if primitive.get("mode", 4) != 4:
                        raise ValueError("Only indexed TRIANGLES primitives are supported")
                    if "indices" not in primitive:
                        raise ValueError("Collision primitives must have indices")
                    positions = AccessorView(doc, data, primitive["attributes"]["POSITION"], True)
                    indices = AccessorView(doc, data, primitive["indices"], False)
                    if indices.count % 3:
                        raise ValueError("Triangle indices count must be divisible by three")
                    for triangle in range(0, indices.count, 3):
                        ids = tuple(indices.value(triangle + i)[0] for i in range(3))
                        points = tuple(positions.value(index) for index in ids)
                        if not all(math.isfinite(value) for point in points for value in point):
                            raise ValueError("Non-finite collision vertex")
                        a, b, c = points
                        ab = (b[0]-a[0], b[1]-a[1], b[2]-a[2])
                        ac = (c[0]-a[0], c[1]-a[1], c[2]-a[2])
                        cross = (ab[1]*ac[2]-ab[2]*ac[1], ab[2]*ac[0]-ab[0]*ac[2],
                                 ab[0]*ac[1]-ab[1]*ac[0])
                        if cross == (0.0, 0.0, 0.0):
                            stats["dropped_degenerate"] += 1
                            continue
                        centroid = tuple(sum(point[axis] for point in points) / 3 for axis in range(3))
                        world = transformed(instance.matrix, centroid)
                        tile = tuple(math.floor(value / (tile_size_source * 0.0254)) for value in world)
                        buckets.append(instance_id, primitive_id, tile, ids)
                        stats["triangles"] += 1
            buckets.close()
            for bucket in sorted(buckets.items.values(), key=lambda b: (*b.tile, b.instance_id, b.primitive_id)):
                instance = instances[bucket.instance_id]
                primitive = doc["meshes"][instance.mesh_id]["primitives"][bucket.primitive_id]
                positions = AccessorView(doc, data, primitive["attributes"]["POSITION"], True)
                chunk = MeshChunk()
                sequence = 1
                with bucket.path.open("rb") as records:
                    while record := records.read(TRIANGLE_RECORD.size):
                        if len(record) != TRIANGLE_RECORD.size:
                            raise ValueError("Truncated temporary triangle bucket")
                        ids = TRIANGLE_RECORD.unpack(record)
                        chunk.add(tuple(positions.raw_position(index) for index in ids))
                        if chunk.triangles == max_triangles_per_mesh:
                            writer.add(chunk, instance, bucket.tile, sequence)
                            chunk = MeshChunk()
                            sequence += 1
                writer.add(chunk, instance, bucket.tile, sequence)
            writer.flush()
    stats["parts"] = len(writer.paths)
    return stats


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", type=Path, required=True, help="Source2Viewer physics glTF")
    parser.add_argument("--output-dir", type=Path, required=True)
    parser.add_argument("--tile-size-source", type=float, default=512.0)
    parser.add_argument("--max-triangles-per-mesh", type=int, default=50_000)
    parser.add_argument("--max-part-mb", type=float, default=40.0)
    parser.add_argument("--entity-physics", action="store_true",
                        help="Keep player-solid entity and prop groups from <map>_physics.gltf")
    args = parser.parse_args()
    result = prepare(args.input, args.output_dir, args.tile_size_source,
                     args.max_triangles_per_mesh, int(args.max_part_mb * 1024 * 1024),
                     args.entity_physics)
    print(f"Wrote {result['parts']} collision parts from {result['instances']} nodes and "
          f"{result['triangles']} triangles ({result['dropped_degenerate']} degenerate omitted)")


if __name__ == "__main__":
    main()
