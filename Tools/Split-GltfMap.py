#!/usr/bin/env python3
"""Compact and split a Source2Viewer glTF map into independently importable parts.

The exporter often gives hundreds of mesh fragments the same very large vertex
accessors.  Each fragment uses only a small range of those vertices.  This tool
rebases its indices and copies that range into new packed accessors before
grouping mesh nodes by binary size, mesh-node count, and vertex count.

Only glTF 2.0 files with one scene, one external BIN, indexed primitives, and packed
accessors are supported.  Skins, animations, compressed geometry, sparse
accessors, and interleaved buffer views are rejected with an error.
"""

from __future__ import annotations

import argparse
import array
import copy
import filecmp
import json
import math
import mmap
import shutil
import struct
import sys
from dataclasses import dataclass
from pathlib import Path
from urllib.parse import unquote, urlsplit


COMPONENTS = {5120: ("b", 1), 5121: ("B", 1), 5122: ("h", 2),
              5123: ("H", 2), 5125: ("I", 4), 5126: ("f", 4)}
TYPE_WIDTH = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}
INDEX_TYPES = {5121: "B", 5123: "H", 5125: "I"}
SAFE_EXTENSIONS = {
    "KHR_lights_punctual", "KHR_materials_unlit", "KHR_texture_transform",
    "KHR_materials_emissive_strength", "KHR_materials_ior",
    "KHR_materials_specular", "KHR_materials_transmission",
    "KHR_materials_clearcoat", "KHR_materials_sheen",
    "KHR_materials_volume", "KHR_materials_pbrSpecularGlossiness",
    "KHR_texture_basisu", "EXT_texture_webp",
}
MATERIAL_TEXTURE_KEYS = {
    "baseColorTexture", "metallicRoughnessTexture", "normalTexture",
    "occlusionTexture", "emissiveTexture", "diffuseTexture",
    "specularGlossinessTexture", "clearcoatTexture",
    "clearcoatRoughnessTexture", "clearcoatNormalTexture",
    "sheenColorTexture", "sheenRoughnessTexture", "transmissionTexture",
    "thicknessTexture", "specularTexture", "specularColorTexture",
}
COLOR_TEXTURE_KEYS = {
    "baseColorTexture", "diffuseTexture", "emissiveTexture",
    "sheenColorTexture", "specularColorTexture",
}
NORMAL_TEXTURE_KEYS = {"normalTexture", "clearcoatNormalTexture"}


def fail(message: str) -> None:
    raise ValueError(message)


def align4(value: int) -> int:
    return (value + 3) & ~3


def local_uri_path(uri: str, base: Path) -> Path:
    parts = urlsplit(uri)
    if parts.scheme or parts.netloc or parts.query or parts.fragment:
        fail(f"Expected a relative local URI, got {uri!r}")
    # glTF URIs use '/', but some exporters write Windows separators (including
    # percent-encoded ones). Resolve both forms to the same local path.
    relative = Path(unquote(parts.path).replace("\\", "/"))
    if relative.is_absolute() or ".." in relative.parts:
        fail(f"URI escapes its source directory: {uri!r}")
    root = base.resolve()
    resolved = (root / relative).resolve()
    if not resolved.is_relative_to(root):
        fail(f"URI escapes its source directory: {uri!r}")
    return resolved


def accessor_size(accessor: dict) -> int:
    try:
        return COMPONENTS[accessor["componentType"]][1] * TYPE_WIDTH[accessor["type"]]
    except KeyError:
        fail(f"Unsupported accessor type: {accessor!r}")


def find_texture_ids(value: object) -> set[int]:
    result: set[int] = set()

    def walk(obj: object) -> None:
        if isinstance(obj, dict):
            for key, child in obj.items():
                if key == "extras":
                    continue
                if key in MATERIAL_TEXTURE_KEYS and isinstance(child, dict) and isinstance(child.get("index"), int):
                    result.add(child["index"])
                walk(child)
        elif isinstance(obj, list):
            for child in obj:
                walk(child)

    walk(value)
    return result


def remap_texture_ids(value: object, mapping: dict[int, int]) -> None:
    if isinstance(value, dict):
        for key, child in value.items():
            if key == "extras":
                continue
            if key in MATERIAL_TEXTURE_KEYS and isinstance(child, dict) and isinstance(child.get("index"), int):
                child["index"] = mapping[child["index"]]
            remap_texture_ids(child, mapping)
    elif isinstance(value, list):
        for child in value:
            remap_texture_ids(child, mapping)


def texture_image_ids(texture: dict) -> set[int]:
    ids = set()
    if "source" in texture:
        ids.add(texture["source"])
    for extension in texture.get("extensions", {}).values():
        if isinstance(extension, dict) and "source" in extension:
            ids.add(extension["source"])
    return ids


@dataclass(frozen=True)
class PrimitivePlan:
    low: int
    high: int
    vertices: int
    estimated_bytes: int


@dataclass
class PartPlan:
    nodes: list[int]
    meshes: set[int]
    image_views: set[int]
    estimated_bytes: int
    vertices: int


class Splitter:
    def __init__(self, source: Path, output: Path, max_bytes: int,
                 max_mesh_nodes: int, max_vertices: int):
        self.source = source.resolve()
        self.output = output.resolve()
        self.max_bytes = max_bytes
        self.max_mesh_nodes = max_mesh_nodes
        self.max_vertices = max_vertices
        self.doc = json.loads(self.source.read_text(encoding="utf-8"))
        self.validate_source()
        self.bin_path = local_uri_path(self.doc["buffers"][0]["uri"], self.source.parent)
        if not self.bin_path.is_file():
            fail(f"Binary file is missing: {self.bin_path}")
        if self.bin_path.stat().st_size != self.doc["buffers"][0]["byteLength"]:
            fail("Source BIN size differs from buffers[0].byteLength")
        self.accessors = self.doc["accessors"]
        self.views = self.doc["bufferViews"]
        self.meshes = self.doc["meshes"]
        self.nodes = self.doc["nodes"]
        self.materials = self.doc.get("materials", [])
        self.textures = self.doc.get("textures", [])
        self.images = self.doc.get("images", [])
        # Source2Viewer exports csgo_effects surfaces (steam, drifting dust,
        # light shafts) as opaque glTF meshes even when the Source 2 shader
        # requests additive blending or depth feathering. Their large quads
        # become solid gray/brown planes in Unity and are not world geometry.
        self.unsupported_effect_meshes = {
            mesh_id for mesh_id, mesh in enumerate(self.meshes)
            if mesh["primitives"] and all(
                "material" in primitive and
                self.materials[primitive["material"]].get("alphaMode", "OPAQUE") == "OPAQUE" and
                self.materials[primitive["material"]].get("extras", {}).get("vmat", {}).get("ShaderName") ==
                "csgo_effects.vfx"
                for primitive in mesh["primitives"])
        }
        self.primitive_plans: dict[tuple[int, int], PrimitivePlan] = {}
        self.mesh_bytes: dict[int, int] = {}
        self.mesh_vertices: dict[int, int] = {}
        self.mesh_image_views: dict[int, set[int]] = {}
        self.parents: dict[int, int] = {}
        for parent, node in enumerate(self.nodes):
            for child in node.get("children", []):
                if child in self.parents:
                    fail(f"Node {child} has more than one parent")
                self.parents[child] = parent
        self.active_nodes = self.scene_nodes()

    def validate_source(self) -> None:
        d = self.doc
        if d.get("asset", {}).get("version") != "2.0":
            fail("Expected glTF 2.0")
        if len(d.get("buffers", [])) != 1 or "uri" not in d["buffers"][0]:
            fail("Expected exactly one external binary buffer")
        if d.get("animations") or d.get("skins"):
            fail("Skins and animations are not supported")
        unknown = set(d.get("extensionsUsed", [])) - SAFE_EXTENSIONS
        if unknown:
            fail(f"Unsupported extensions: {', '.join(sorted(unknown))}")
        if len(d.get("scenes", [])) != 1 or not d.get("nodes") or not d.get("meshes"):
            fail("Expected exactly one scene with nodes and meshes")
        for i, view in enumerate(d.get("bufferViews", [])):
            if view.get("buffer") != 0 or "extensions" in view:
                fail(f"bufferView {i} is not a plain view in buffer 0")
            start, length = view.get("byteOffset", 0), view["byteLength"]
            if start < 0 or length < 0 or start + length > d["buffers"][0]["byteLength"]:
                fail(f"bufferView {i} is outside the source BIN")
        for i, accessor in enumerate(d.get("accessors", [])):
            if "sparse" in accessor or "bufferView" not in accessor or "extensions" in accessor:
                fail(f"accessor {i} is sparse, implicit, or extended")
            view = d["bufferViews"][accessor["bufferView"]]
            if "byteStride" in view and view["byteStride"] != accessor_size(accessor):
                fail(f"accessor {i} uses an interleaved bufferView")
            end = accessor.get("byteOffset", 0) + accessor["count"] * accessor_size(accessor)
            if end > view["byteLength"]:
                fail(f"accessor {i} exceeds its bufferView")

    def scene_nodes(self) -> set[int]:
        active: set[int] = set()
        stack = [root for scene in self.doc["scenes"] for root in scene.get("nodes", [])]
        while stack:
            index = stack.pop()
            if index in active:
                continue
            active.add(index)
            stack.extend(self.nodes[index].get("children", []))
        return active

    def read_indices(self, binary: mmap.mmap, accessor_id: int) -> array.array:
        accessor = self.accessors[accessor_id]
        if accessor["type"] != "SCALAR" or accessor["componentType"] not in INDEX_TYPES:
            fail(f"Unsupported index accessor {accessor_id}")
        view = self.views[accessor["bufferView"]]
        start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
        size = accessor["count"] * accessor_size(accessor)
        result = array.array(INDEX_TYPES[accessor["componentType"]])
        result.frombytes(binary[start:start + size])
        if sys.byteorder != "little" and result.itemsize > 1:
            result.byteswap()
        return result

    def material_image_views(self, material_id: int) -> set[int]:
        ids: set[int] = set()
        for texture_id in find_texture_ids(self.materials[material_id]):
            for image_id in texture_image_ids(self.textures[texture_id]):
                image = self.images[image_id]
                if "bufferView" in image:
                    ids.add(image["bufferView"])
        return ids

    def uses_packed_foliage_colors(self, primitive: dict) -> bool:
        """Source 2 foliage COLOR_0 packs animation data, not visible tint."""
        material_id = primitive.get("material")
        if material_id is None:
            return False
        material = self.materials[material_id]
        return (material.get("extras", {}).get("vmat", {}).get("ShaderName") ==
                "csgo_foliage.vfx")

    def texture_roles(self, parts: list[PartPlan]) -> list[dict[str, str]]:
        """Classify external images for Unity's texture importer.

        Color images need sRGB sampling, whereas normal and material-data images
        must be sampled as linear data. A single image cannot safely serve both
        roles with one Unity TextureImporter, so reject that source explicitly.
        """
        material_ids = {
            primitive["material"]
            for part in parts for mesh_id in part.meshes
            for primitive in self.meshes[mesh_id]["primitives"]
            if "material" in primitive
        }
        roles: dict[str, str] = {}

        def walk(value: object) -> None:
            if isinstance(value, dict):
                for key, child in value.items():
                    if key == "extras":
                        continue
                    if (key in MATERIAL_TEXTURE_KEYS and isinstance(child, dict)
                            and isinstance(child.get("index"), int)):
                        role = ("normal" if key in NORMAL_TEXTURE_KEYS else
                                "color" if key in COLOR_TEXTURE_KEYS else "data")
                        texture = self.textures[child["index"]]
                        for image_id in texture_image_ids(texture):
                            uri = self.images[image_id].get("uri")
                            if not uri or uri.startswith("data:"):
                                continue
                            path = local_uri_path(uri, self.source.parent)
                            relative = path.relative_to(self.source.parent).as_posix()
                            previous = roles.get(relative)
                            if previous is not None and previous != role:
                                fail(f"Image {relative} is used as both {previous} and {role}")
                            roles[relative] = role
                    walk(child)
            elif isinstance(value, list):
                for child in value:
                    walk(child)

        for material_id in material_ids:
            walk(self.materials[material_id])
        return [{"uri": uri, "role": role} for uri, role in sorted(roles.items())]

    def scan_meshes(self, binary: mmap.mmap) -> None:
        for mesh_id in {self.nodes[i]["mesh"] for i in self.active_nodes
                        if "mesh" in self.nodes[i]} - self.unsupported_effect_meshes:
            mesh = self.meshes[mesh_id]
            total_bytes = 0
            total_vertices = 0
            image_views: set[int] = set()
            for primitive_id, primitive in enumerate(mesh["primitives"]):
                if "indices" not in primitive or "POSITION" not in primitive.get("attributes", {}):
                    fail(f"Mesh {mesh_id}, primitive {primitive_id} must be indexed with POSITION")
                if "extensions" in primitive:
                    fail(f"Mesh {mesh_id}, primitive {primitive_id} has unsupported extensions")
                indices = self.read_indices(binary, primitive["indices"])
                if not indices:
                    fail(f"Mesh {mesh_id}, primitive {primitive_id} has no indices")
                low, high = min(indices), max(indices)
                vertices = high - low + 1
                attrs = list(primitive["attributes"].values())
                for target in primitive.get("targets", []):
                    attrs.extend(target.values())
                for accessor_id in attrs:
                    if high >= self.accessors[accessor_id]["count"]:
                        fail(f"Mesh {mesh_id}, primitive {primitive_id}: index exceeds attribute {accessor_id}")
                size = sum(align4(vertices * accessor_size(self.accessors[i])) for i in attrs)
                size += align4(len(indices) * accessor_size(self.accessors[primitive["indices"]]))
                self.primitive_plans[(mesh_id, primitive_id)] = PrimitivePlan(low, high, vertices, size)
                total_bytes += size
                total_vertices += vertices
                if "material" in primitive:
                    image_views.update(self.material_image_views(primitive["material"]))
            self.mesh_bytes[mesh_id] = total_bytes
            self.mesh_vertices[mesh_id] = total_vertices
            self.mesh_image_views[mesh_id] = image_views

    def plan_parts(self) -> list[PartPlan]:
        parts: list[PartPlan] = []
        current = PartPlan([], set(), set(), 0, 0)
        for node_id in sorted(self.active_nodes):
            node = self.nodes[node_id]
            if "mesh" not in node:
                continue
            mesh_id = node["mesh"]
            if mesh_id in self.unsupported_effect_meshes:
                continue
            new_mesh = mesh_id not in current.meshes
            new_views = self.mesh_image_views[mesh_id] - current.image_views
            added_bytes = (self.mesh_bytes[mesh_id] if new_mesh else 0)
            added_bytes += sum(align4(self.views[i]["byteLength"]) for i in new_views)
            added_vertices = self.mesh_vertices[mesh_id]
            if current.nodes and (current.estimated_bytes + added_bytes > self.max_bytes or
                                  len(current.nodes) >= self.max_mesh_nodes or
                                  current.vertices + added_vertices > self.max_vertices):
                parts.append(current)
                current = PartPlan([], set(), set(), 0, 0)
                new_views = self.mesh_image_views[mesh_id]
                added_bytes = self.mesh_bytes[mesh_id]
                added_bytes += sum(align4(self.views[i]["byteLength"]) for i in new_views)
            if added_bytes > self.max_bytes or added_vertices > self.max_vertices:
                fail(f"Mesh node {node_id} cannot fit a part: {added_bytes} bytes, {added_vertices} vertices")
            current.nodes.append(node_id)
            current.meshes.add(mesh_id)
            current.image_views.update(new_views)
            current.estimated_bytes += added_bytes
            current.vertices += added_vertices
        if current.nodes:
            parts.append(current)
        if not parts:
            fail("No active mesh nodes were found")
        return parts

    def copy_images(self, image_ids: set[int]) -> None:
        for image_id in image_ids:
            uri = self.images[image_id].get("uri")
            if not uri or uri.startswith("data:"):
                continue
            source = local_uri_path(uri, self.source.parent)
            target = local_uri_path(uri, self.output)
            if not source.is_file():
                fail(f"Image is missing: {source}")
            target.parent.mkdir(parents=True, exist_ok=True)
            if target.exists():
                if not filecmp.cmp(source, target, shallow=False):
                    fail(f"Output image exists with different content: {target}")
            else:
                shutil.copy2(source, target)

    def included_nodes(self, part: PartPlan, number: int) -> set[int]:
        selected = set(part.nodes)
        if number == 1:
            selected.update(i for i in self.active_nodes
                            if "mesh" not in self.nodes[i] and not self.nodes[i].get("children"))
        for node_id in list(selected):
            parent = self.parents.get(node_id)
            while parent is not None:
                selected.add(parent)
                parent = self.parents.get(parent)
        return selected

    def write_part(self, binary: mmap.mmap, part: PartPlan, number: int,
                   payload_owners: dict[int, int]) -> dict:
        stem = f"{self.source.stem}_part_{number:03d}"
        gltf_path = self.output / f"{stem}.gltf"
        bin_path = self.output / f"{stem}.bin"
        if gltf_path.exists() or bin_path.exists():
            fail(f"Part already exists: {stem}; use a fresh output directory")

        selected_nodes = self.included_nodes(part, number)
        node_ids = sorted(selected_nodes)
        node_map = {old: new for new, old in enumerate(node_ids)}
        mesh_ids = sorted(part.meshes)
        mesh_map = {old: new for new, old in enumerate(mesh_ids)}
        material_ids = sorted({p["material"] for mesh_id in mesh_ids
                               for p in self.meshes[mesh_id]["primitives"] if "material" in p})
        material_map = {old: new for new, old in enumerate(material_ids)}
        texture_ids = sorted({t for m in material_ids for t in find_texture_ids(self.materials[m])})
        texture_map = {old: new for new, old in enumerate(texture_ids)}
        image_ids = sorted({i for t in texture_ids for i in texture_image_ids(self.textures[t])})
        image_map = {old: new for new, old in enumerate(image_ids)}
        sampler_ids = sorted({self.textures[t]["sampler"] for t in texture_ids
                              if "sampler" in self.textures[t]})
        sampler_map = {old: new for new, old in enumerate(sampler_ids)}
        self.copy_images(set(image_ids))

        out = {k: copy.deepcopy(v) for k, v in self.doc.items()
               if k not in {"buffers", "bufferViews", "accessors", "meshes", "nodes",
                            "materials", "textures", "images", "samplers", "scenes"}}
        out["bufferViews"] = []
        out["accessors"] = []
        accessor_cache: dict[tuple[int, int, int, bool], int] = {}
        view_cache: dict[int, int] = {}

        with bin_path.open("wb") as sink:
            def append_view(data: bytes, old_view: dict) -> int:
                offset = sink.tell()
                if offset % 4:
                    sink.write(b"\x00" * (4 - offset % 4))
                    offset = sink.tell()
                view = copy.deepcopy(old_view)
                view["buffer"] = 0
                view["byteOffset"] = offset
                view["byteLength"] = len(data)
                view_id = len(out["bufferViews"])
                out["bufferViews"].append(view)
                sink.write(data)
                return view_id

            def copy_attribute(accessor_id: int, low: int, high: int, position: bool) -> int:
                key = (accessor_id, low, high, position)
                if key in accessor_cache:
                    return accessor_cache[key]
                old = self.accessors[accessor_id]
                old_view = self.views[old["bufferView"]]
                element = accessor_size(old)
                start = old_view.get("byteOffset", 0) + old.get("byteOffset", 0) + low * element
                raw = binary[start:start + (high - low + 1) * element]
                view_id = append_view(raw, old_view)
                new = copy.deepcopy(old)
                new["bufferView"] = view_id
                new.pop("byteOffset", None)
                new["count"] = high - low + 1
                new.pop("min", None)
                new.pop("max", None)
                if position:
                    if new["type"] != "VEC3" or new["componentType"] != 5126:
                        fail("POSITION bounds currently require float VEC3")
                    mins = [math.inf, math.inf, math.inf]
                    maxs = [-math.inf, -math.inf, -math.inf]
                    for values in struct.iter_unpack("<fff", raw):
                        for axis, value in enumerate(values):
                            mins[axis] = min(mins[axis], value)
                            maxs[axis] = max(maxs[axis], value)
                    new["min"], new["max"] = mins, maxs
                new_id = len(out["accessors"])
                out["accessors"].append(new)
                accessor_cache[key] = new_id
                return new_id

            def copy_indices(accessor_id: int, low: int) -> int:
                old = self.accessors[accessor_id]
                values = self.read_indices(binary, accessor_id)
                rebased = array.array(INDEX_TYPES[old["componentType"]],
                                      (value - low for value in values))
                if sys.byteorder != "little" and rebased.itemsize > 1:
                    rebased.byteswap()
                view_id = append_view(rebased.tobytes(), self.views[old["bufferView"]])
                new = copy.deepcopy(old)
                new["bufferView"] = view_id
                new.pop("byteOffset", None)
                new.pop("min", None)
                new.pop("max", None)
                new_id = len(out["accessors"])
                out["accessors"].append(new)
                return new_id

            meshes_out = []
            for mesh_id in mesh_ids:
                mesh = copy.deepcopy(self.meshes[mesh_id])
                for primitive_id, primitive in enumerate(mesh["primitives"]):
                    plan = self.primitive_plans[(mesh_id, primitive_id)]
                    # The original Source 2 shader reads foliage's vertex
                    # colors as packed wind/ambient parameters. glTFast would
                    # multiply those channels into the visible color, making
                    # leaves purple because the packed green channel is zero.
                    packed_foliage = self.uses_packed_foliage_colors(primitive)
                    primitive["attributes"] = {
                        semantic: copy_attribute(accessor_id, plan.low, plan.high,
                                                 semantic == "POSITION")
                        for semantic, accessor_id in primitive["attributes"].items()
                        if not (packed_foliage and semantic == "COLOR_0")
                    }
                    if "targets" in primitive:
                        primitive["targets"] = [
                            {semantic: copy_attribute(accessor_id, plan.low, plan.high,
                                                      semantic == "POSITION")
                             for semantic, accessor_id in target.items()}
                            for target in primitive["targets"]
                        ]
                    primitive["indices"] = copy_indices(primitive["indices"], plan.low)
                    if "material" in primitive:
                        primitive["material"] = material_map[primitive["material"]]
                meshes_out.append(mesh)
            out["meshes"] = meshes_out

            images_out = []
            for image_id in image_ids:
                image = copy.deepcopy(self.images[image_id])
                if "bufferView" in image:
                    old_id = image["bufferView"]
                    if old_id not in view_cache:
                        view = self.views[old_id]
                        start = view.get("byteOffset", 0)
                        view_cache[old_id] = append_view(binary[start:start + view["byteLength"]], view)
                    image["bufferView"] = view_cache[old_id]
                images_out.append(image)
            if images_out:
                out["images"] = images_out

            out["buffers"] = [{**copy.deepcopy(self.doc["buffers"][0]),
                               "byteLength": sink.tell(), "uri": bin_path.name}]

        if material_ids:
            out["materials"] = [copy.deepcopy(self.materials[i]) for i in material_ids]
            for material in out["materials"]:
                remap_texture_ids(material, texture_map)
        if texture_ids:
            out["textures"] = [copy.deepcopy(self.textures[i]) for i in texture_ids]
            for texture in out["textures"]:
                if "source" in texture:
                    texture["source"] = image_map[texture["source"]]
                if "sampler" in texture:
                    texture["sampler"] = sampler_map[texture["sampler"]]
                for extension in texture.get("extensions", {}).values():
                    if isinstance(extension, dict) and "source" in extension:
                        extension["source"] = image_map[extension["source"]]
        if sampler_ids:
            out["samplers"] = [copy.deepcopy(self.doc["samplers"][i]) for i in sampler_ids]

        out["nodes"] = []
        for node_id in node_ids:
            node = copy.deepcopy(self.nodes[node_id])
            if payload_owners[node_id] != number:
                node.pop("camera", None)
                if "KHR_lights_punctual" in node.get("extensions", {}):
                    del node["extensions"]["KHR_lights_punctual"]
                    if not node["extensions"]:
                        del node["extensions"]
            if "mesh" in node:
                if node_id in part.nodes:
                    node["mesh"] = mesh_map[node["mesh"]]
                else:
                    del node["mesh"]
                    node.pop("weights", None)
            if "children" in node:
                node["children"] = [node_map[child] for child in node["children"]
                                    if child in node_map]
                if not node["children"]:
                    del node["children"]
            out["nodes"].append(node)
        out["scenes"] = []
        for scene in self.doc["scenes"]:
            updated = copy.deepcopy(scene)
            updated["nodes"] = [node_map[root] for root in scene.get("nodes", [])
                                if root in node_map]
            if not updated["nodes"]:
                del updated["nodes"]
            out["scenes"].append(updated)

        gltf_path.write_text(json.dumps(out, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
        if bin_path.stat().st_size > self.max_bytes:
            fail(f"{gltf_path.name}: BIN exceeds the requested size limit")
        self.verify_part(gltf_path, bin_path)
        return {"gltf": gltf_path.name, "bin": bin_path.name,
                "meshNodes": len(part.nodes), "vertices": part.vertices,
                "binBytes": bin_path.stat().st_size}

    @staticmethod
    def verify_part(gltf_path: Path, bin_path: Path) -> None:
        doc = json.loads(gltf_path.read_text(encoding="utf-8"))
        length = bin_path.stat().st_size
        if doc["buffers"][0]["byteLength"] != length:
            fail(f"{gltf_path.name}: BIN length mismatch")
        for i, view in enumerate(doc["bufferViews"]):
            offset = view.get("byteOffset", 0)
            if offset % 4 or offset < 0 or offset + view["byteLength"] > length:
                fail(f"{gltf_path.name}: bufferView {i} has invalid range/alignment")
        for i, accessor in enumerate(doc["accessors"]):
            view = doc["bufferViews"][accessor["bufferView"]]
            if accessor.get("byteOffset", 0) + accessor["count"] * accessor_size(accessor) > view["byteLength"]:
                fail(f"{gltf_path.name}: accessor {i} exceeds bufferView")
        for mesh in doc["meshes"]:
            for primitive in mesh["primitives"]:
                if primitive["indices"] >= len(doc["accessors"]):
                    fail(f"{gltf_path.name}: invalid index accessor")
                for accessor_id in primitive["attributes"].values():
                    if accessor_id >= len(doc["accessors"]):
                        fail(f"{gltf_path.name}: invalid attribute accessor")
                for target in primitive.get("targets", []):
                    if any(accessor_id >= len(doc["accessors"]) for accessor_id in target.values()):
                        fail(f"{gltf_path.name}: invalid morph target accessor")
                if "material" in primitive and primitive["material"] >= len(doc.get("materials", [])):
                    fail(f"{gltf_path.name}: invalid primitive material")
        for material in doc.get("materials", []):
            if any(i >= len(doc.get("textures", [])) for i in find_texture_ids(material)):
                fail(f"{gltf_path.name}: invalid material texture")
        for texture in doc.get("textures", []):
            if any(i >= len(doc.get("images", [])) for i in texture_image_ids(texture)):
                fail(f"{gltf_path.name}: invalid texture image")
            if "sampler" in texture and texture["sampler"] >= len(doc.get("samplers", [])):
                fail(f"{gltf_path.name}: invalid texture sampler")
        for image in doc.get("images", []):
            if "bufferView" in image and image["bufferView"] >= len(doc["bufferViews"]):
                fail(f"{gltf_path.name}: invalid image bufferView")
            uri = image.get("uri")
            if uri and not uri.startswith("data:") and not local_uri_path(uri, gltf_path.parent).is_file():
                fail(f"{gltf_path.name}: missing image {uri}")
        for node in doc["nodes"]:
            if "mesh" in node and node["mesh"] >= len(doc["meshes"]):
                fail(f"{gltf_path.name}: invalid node mesh")
            if "weights" in node and "mesh" not in node:
                fail(f"{gltf_path.name}: node weights without mesh")
            if "camera" in node and node["camera"] >= len(doc.get("cameras", [])):
                fail(f"{gltf_path.name}: invalid node camera")
            if "children" in node and not node["children"]:
                fail(f"{gltf_path.name}: empty node children")
            if any(child >= len(doc["nodes"]) for child in node.get("children", [])):
                fail(f"{gltf_path.name}: invalid child node")
        for scene in doc["scenes"]:
            if "nodes" in scene and not scene["nodes"]:
                fail(f"{gltf_path.name}: empty scene nodes")
            if any(root >= len(doc["nodes"]) for root in scene.get("nodes", [])):
                fail(f"{gltf_path.name}: invalid scene root")

    def run(self) -> None:
        self.output.mkdir(parents=True, exist_ok=True)
        if any(self.output.glob(f"{self.source.stem}_part_*.gltf")):
            fail("Output directory already contains parts for this source; use a fresh directory")
        with self.bin_path.open("rb") as source_file:
            with mmap.mmap(source_file.fileno(), 0, access=mmap.ACCESS_READ) as binary:
                self.scan_meshes(binary)
                parts = self.plan_parts()
                texture_roles = self.texture_roles(parts)
                payload_owners: dict[int, int] = {}
                for number, part in enumerate(parts, 1):
                    for node_id in self.included_nodes(part, number):
                        payload_owners.setdefault(node_id, number)
                summary = []
                for number, part in enumerate(parts, 1):
                    item = self.write_part(binary, part, number, payload_owners)
                    summary.append(item)
                    print(f"{item['gltf']}: {item['meshNodes']} mesh nodes, "
                          f"{item['vertices']:,} vertices, {item['binBytes'] / 1024**2:.1f} MiB BIN",
                          flush=True)
        manifest = {"source": str(self.source), "sourceBinBytes": self.bin_path.stat().st_size,
                    "maxBinMiB": self.max_bytes / 1024**2,
                    "maxMeshNodes": self.max_mesh_nodes,
                    "maxVertices": self.max_vertices,
                    "parts": summary}
        (self.output / f"{self.source.stem}_parts.json").write_text(
            json.dumps(manifest, indent=2), encoding="utf-8")
        (self.output / f"{self.source.stem}_texture_roles.json").write_text(
            json.dumps({"version": 1, "images": texture_roles}, indent=2),
            encoding="utf-8")
        print(f"Verified {len(summary)} parts, {sum(x['meshNodes'] for x in summary):,} "
              f"mesh nodes, {sum(x['vertices'] for x in summary):,} vertices, "
              f"{sum(x['binBytes'] for x in summary) / 1024**2:.1f} MiB total BIN")
        print(f"Excluded {sum(self.nodes[i].get('mesh') in self.unsupported_effect_meshes for i in self.active_nodes)} "
              "unsupported opaque Source 2 effect nodes")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", required=True, type=Path, help="Source glTF file")
    parser.add_argument("--output-dir", required=True, type=Path,
                        help="Directory for part glTF/BIN pairs and copied images")
    parser.add_argument("--max-binary-mb", "--max-bin-mib", dest="max_binary_mb",
                        type=float, default=50.0,
                        help="Maximum BIN size per part in MiB (default: 50)")
    parser.add_argument("--max-nodes", "--max-mesh-nodes", dest="max_nodes",
                        type=int, default=300,
                        help="Maximum mesh-bearing nodes per part (default: 300)")
    parser.add_argument("--max-vertices", type=int, default=5_000_000,
                        help="Maximum sum of compacted vertices per part (default: 5,000,000)")
    args = parser.parse_args()
    if args.max_binary_mb <= 0 or args.max_nodes <= 0 or args.max_vertices <= 0:
        parser.error("All limits must be positive")
    try:
        Splitter(args.input, args.output_dir, int(args.max_binary_mb * 1024**2),
                 args.max_nodes, args.max_vertices).run()
    except (ValueError, KeyError, IndexError, OSError) as exc:
        parser.exit(1, f"error: {exc}\n")


if __name__ == "__main__":
    main()
