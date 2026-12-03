"""Synthetic coverage for the Source2Viewer collision glTF converter."""

import importlib.util
import json
import struct
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


SCRIPT = Path(__file__).resolve().parents[1] / "Prepare-CS2Collision.py"
spec = importlib.util.spec_from_file_location("prepare_cs2_collision", SCRIPT)
collision = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = collision
spec.loader.exec_module(collision)


def make_source(directory: Path) -> Path:
    binary = bytearray()
    doc = {"asset": {"version": "2.0"}, "buffers": [{"uri": "physics.bin", "byteLength": 0}],
           "bufferViews": [], "accessors": [], "meshes": [], "nodes": [],
           "scenes": [{"nodes": []}], "scene": 0}
    scale = 0.0254
    shifted = [scale, 0, 0, 0, 0, scale, 0, 0, 0, 0, scale, 0, 25.4, 0, 0, 1]
    normal = [scale, 0, 0, 0, 0, scale, 0, 0, 0, 0, scale, 0, 0, 0, 0, 1]

    def add(name, tags, vertices=None, indices=None, matrix=None):
        vertices = vertices or [(0, 0, 0), (10, 0, 0), (0, 10, 0)]
        indices = indices or [0, 1, 2]
        position_offset = len(binary)
        for vertex in vertices:
            binary.extend(struct.pack("<fff", *vertex))
        position_view = len(doc["bufferViews"])
        doc["bufferViews"].append({"buffer": 0, "byteOffset": position_offset,
                                   "byteLength": len(vertices) * 12})
        position_accessor = len(doc["accessors"])
        doc["accessors"].append({"bufferView": position_view, "componentType": 5126,
                                 "count": len(vertices), "type": "VEC3"})
        index_offset = len(binary)
        for index in indices:
            binary.extend(struct.pack("<H", index))
        while len(binary) % 4:
            binary.append(0)
        index_view = len(doc["bufferViews"])
        doc["bufferViews"].append({"buffer": 0, "byteOffset": index_offset,
                                   "byteLength": len(indices) * 2})
        index_accessor = len(doc["accessors"])
        doc["accessors"].append({"bufferView": index_view, "componentType": 5123,
                                 "count": len(indices), "type": "SCALAR"})
        mesh_id = len(doc["meshes"])
        doc["meshes"].append({"primitives": [{"attributes": {"POSITION": position_accessor},
                                              "indices": index_accessor}]})
        node_id = len(doc["nodes"])
        doc["nodes"].append({"name": name, "mesh": mesh_id, "matrix": matrix or normal,
                             "extras": {"InteractAs": tags}})
        doc["scenes"][0]["nodes"].append(node_id)

    add("world_solid", [],
        [(0, 0, 0), (10, 0, 0), (0, 10, 0),
         (600, 0, 0), (610, 0, 0), (600, 10, 0)],
        [0, 1, 2, 3, 4, 5], shifted)
    add("weld", [],
        [(0, 0, 0), (10, 0, 0), (0, 10, 0),
         (0, 0, 0), (0, 10, 0), (20, 0, 0)],
        [0, 1, 2, 3, 4, 5, 0, 0, 1])
    add("sky_wall", ["sky"])
    add("grenade_helper", ["csgo_grenadeclip"])
    add("light_helper", ["blocklight"])
    add("audio_helper", ["blocksound"])
    add("func_brush", ["npcclip", "playerclip", "blocklight"])
    add("prop_physics_multiplayer", ["passbullets"])
    add("prop_dynamic", ["window"])
    add("func_buyzone", [])
    doc["buffers"][0]["byteLength"] = len(binary)
    (directory / "physics.bin").write_bytes(binary)
    source = directory / "world_physics_physics.gltf"
    source.write_text(json.dumps(doc), encoding="utf-8")
    return source


def inspect_parts(directory: Path, max_bytes=None):
    all_nodes = []
    for path in sorted(directory.glob("*.gltf")):
        raw = path.read_bytes()
        doc = json.loads(raw)
        binary = (directory / doc["buffers"][0]["uri"]).read_bytes()
        if max_bytes is not None:
            assert len(raw) + len(binary) <= max_bytes
        assert doc["buffers"][0]["byteLength"] == len(binary)
        assert "materials" not in doc and "textures" not in doc and "images" not in doc
        for mesh in doc["meshes"]:
            primitive = mesh["primitives"][0]
            position = doc["accessors"][primitive["attributes"]["POSITION"]]
            indices = doc["accessors"][primitive["indices"]]
            view = doc["bufferViews"][indices["bufferView"]]
            values = struct.unpack_from("<" + "I" * indices["count"], binary, view["byteOffset"])
            assert all(index < position["count"] for index in values)
        all_nodes.extend(doc["nodes"])
    return all_nodes


class PrepareCollisionTests(unittest.TestCase):
    def test_world_filter_transform_tiles_weld_and_size_caps(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            source = make_source(root)
            output = root / "world"
            result = collision.prepare(source, output)
            self.assertEqual(result["triangles"], 9)
            self.assertEqual(result["dropped_degenerate"], 1)
            nodes = inspect_parts(output)
            names = [node["name"] for node in nodes]
            self.assertTrue(any(name.startswith("sky_wall") for name in names))
            self.assertFalse(any("helper" in name for name in names))
            solid = [node for node in nodes if node["name"].startswith("world_solid")]
            self.assertEqual({tuple(node["extras"]["collisionTile"]) for node in solid},
                             {(1, 0, 0), (3, 0, 0)})
            self.assertTrue(all(node["matrix"][12] == 25.4 for node in solid))
            weld_node = next(node for node in nodes if node["name"].startswith("weld"))
            weld_doc = json.loads(next(output.glob("*.gltf")).read_text())
            weld_mesh = weld_doc["meshes"][weld_node["mesh"]]
            weld_accessor = weld_doc["accessors"][weld_mesh["primitives"][0]["attributes"]["POSITION"]]
            self.assertEqual(weld_accessor["count"], 4)

            capped = root / "capped"
            limit = 1800
            collision.prepare(source, capped, max_triangles_per_mesh=1, max_part_bytes=limit)
            self.assertGreater(len(list(capped.glob("*.gltf"))), 1)
            inspect_parts(capped, max_bytes=limit)

    def test_entity_mode_excludes_trigger_groups(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            source = make_source(root)
            output = root / "entities"
            subprocess.run([sys.executable, str(SCRIPT), "--input", str(source),
                            "--output-dir", str(output), "--entity-physics"], check=True,
                           capture_output=True, text=True)
            names = [node["name"] for node in inspect_parts(output)]
            self.assertEqual({name.split("_tile_")[0] for name in names},
                             {"func_brush", "prop_physics_multiplayer", "prop_dynamic"})


if __name__ == "__main__":
    unittest.main()
