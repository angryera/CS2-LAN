"""Place official Dust2 lightmap UVs in glTF TEXCOORD_1 for Unity's UV2.

Source 2 Viewer exports some F_FORCE_UV2 meshes with material UVs in
TEXCOORD_1 and baked lightmap UVs in TEXCOORD_2. Unity's lightmap slot reads
UV2/TEXCOORD_1, so the exported attributes need to be normalized before
glTFast imports them. Other F_FORCE_UV2 meshes have no baked lightmap; their
TEXCOORD_1 must be removed to keep them out of the atlas assignment.
"""

import argparse
import json
from pathlib import Path


MARKER = "cs2ViewerDust2LightmapUVs"


def uses_secondary_texture_uv(value):
    if isinstance(value, dict):
        if value.get("texCoord") == 1:
            return True
        return any(uses_secondary_texture_uv(item) for item in value.values())
    if isinstance(value, list):
        return any(uses_secondary_texture_uv(item) for item in value)
    return False


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--parts-dir", required=True, type=Path)
    args = parser.parse_args()
    paths = sorted(args.parts_dir.glob("de_dust2_part_*.gltf"))
    if not paths:
        parser.error("No de_dust2_part_*.gltf files found")

    documents = []
    remapped = 0
    excluded = 0
    for path in paths:
        data = json.loads(path.read_text(encoding="utf-8"))
        marker = data.get("asset", {}).get("extras", {}).get(MARKER)
        if marker is not None:
            if marker.get("version") != 1:
                raise ValueError(f"Unsupported normalization marker in {path}")
            documents.append((path, data, True))
            remapped += marker["remapped"]
            excluded += marker["excluded"]
            continue

        materials = data.get("materials", [])
        part_remapped = 0
        part_excluded = 0
        for mesh in data.get("meshes", []):
            for primitive in mesh.get("primitives", []):
                attrs = primitive.get("attributes", {})
                if "material" not in primitive:
                    if "TEXCOORD_1" in attrs or "TEXCOORD_2" in attrs:
                        raise ValueError(f"Unmaterialed mesh has lightmap UVs in {path}")
                    continue
                material = materials[primitive["material"]]
                force_uv2 = material.get("extras", {}).get("vmat", {}).get(
                    "IntParams", {}).get("F_FORCE_UV2") == 1
                if "TEXCOORD_2" in attrs:
                    if "TEXCOORD_1" not in attrs:
                        raise ValueError(f"Unexpected third UV channel in {path}")
                    if uses_secondary_texture_uv(material):
                        raise ValueError(f"Material samples TEXCOORD_1 in {path}")
                    attrs["TEXCOORD_1"] = attrs.pop("TEXCOORD_2")
                    part_remapped += 1
                elif force_uv2 and "TEXCOORD_1" in attrs:
                    # This UV belongs to the material, and source MDAT records
                    # no baked lightmap for these Dust2 mesh primitives.
                    if uses_secondary_texture_uv(material):
                        raise ValueError(f"Material samples TEXCOORD_1 in {path}")
                    del attrs["TEXCOORD_1"]
                    part_excluded += 1

        data["asset"].setdefault("extras", {})[MARKER] = {
            "version": 1, "remapped": part_remapped, "excluded": part_excluded,
        }
        documents.append((path, data, False))
        remapped += part_remapped
        excluded += part_excluded

    # These counts were checked against the source map's model draw calls.
    # Stop if a CS2 update changes the export layout rather than silently
    # applying the atlas to the wrong UVs.
    if (remapped, excluded) != (188, 17):
        raise ValueError(
            f"Dust2 UV layout changed: {remapped} remapped, {excluded} excluded; "
            "expected 188 and 17. Re-audit the source model lightmap flags."
        )
    if any(done for _, _, done in documents) and not all(done for _, _, done in documents):
        raise ValueError("Found a mix of normalized and unnormalized Dust2 parts")

    for path, data, done in documents:
        if not done:
            path.write_text(json.dumps(data, separators=(",", ":")), encoding="utf-8")
    print(f"Dust2: {remapped} lightmap UVs moved to TEXCOORD_1; "
          f"{excluded} secondary-only UVs excluded across {len(paths)} parts")


if __name__ == "__main__":
    main()
