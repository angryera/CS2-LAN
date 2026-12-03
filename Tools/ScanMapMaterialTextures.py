"""Scan verified CS2 pak01 material byte slices for nested texture dependencies.

Reads only chunks present in the verified install root. Seeds material names from
`Source2Viewer-CLI -b RERL -e vmdl_c` outputs for map-local VPKs, recursively
follows material references, and maps discovered textures to pak01 chunks.
"""

from __future__ import annotations

import argparse
import re
from collections import Counter, deque
from pathlib import Path


REFERENCE = re.compile(r'CResourceString m_pResourceName = "([^"]+)"')
INDEX_ENTRY = re.compile(
    r"^(\S+)\s+crc=0x[0-9a-f]+\s+metadatasz=\d+\s+fnumber=(\d+)\s+ofs=0x([0-9a-f]+)\s+sz=(\d+)", re.I
)
RESOURCE = re.compile(rb"(?:materials|models|particles|sounds|maps)/[A-Za-z0-9_+.@/\-]+\.(?:vmat|vtex|vmdl|vpcf|vsnd)(?:_c)?", re.I)
CHUNK = re.compile(r"pak01_(\d+)\.vpk", re.I)


def normalize(resource: str) -> str:
    resource = resource.lower().replace("\\", "/")
    return resource if resource.endswith("_c") else resource + "_c"


def read_chunk_list(path: Path) -> set[int]:
    return {int(m.group(1)) for line in path.read_text().splitlines() if (m := CHUNK.search(line))}


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(".local/dust2-complete/game/csgo"))
    parser.add_argument("--index", type=Path, default=Path(".local/pak01-index.txt"))
    parser.add_argument("--refs", type=Path, nargs="+", required=True)
    parser.add_argument("--extra-refs", type=Path, nargs="*", default=[],
                        help="Additional map RERL outputs; shared model refs are recursively scanned")
    parser.add_argument("--known", type=Path, nargs="+", required=True)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--paths-output", type=Path)
    args = parser.parse_args()

    initial_materials = {
        normalize(value)
        for path in args.refs + args.extra_refs
        for value in REFERENCE.findall(path.read_text(encoding="utf-8", errors="replace"))
        if value.lower().endswith(".vmat")
    }
    initial_models = {
        normalize(value)
        for path in args.extra_refs
        for value in REFERENCE.findall(path.read_text(encoding="utf-8", errors="replace"))
        if value.lower().startswith("models/") and value.lower().endswith(".vmdl")
    }
    initial_textures = {
        normalize(value)
        for path in args.extra_refs
        for value in REFERENCE.findall(path.read_text(encoding="utf-8", errors="replace"))
        if value.lower().endswith(".vtex")
    }
    index = {}
    with args.index.open(encoding="utf-8", errors="replace") as source:
        for line in source:
            match = INDEX_ENTRY.match(line)
            if match:
                index[match.group(1).lower()] = tuple(int(match.group(i), 16 if i == 3 else 10) for i in (2, 3, 4))

    known = set().union(*(read_chunk_list(p) for p in args.known))
    queue = deque(sorted(initial_materials | initial_models))
    seen_resources = set()
    unavailable_resources = set()
    resources = set(initial_materials | initial_models | initial_textures)
    handles = {}
    try:
        while queue:
            resource = queue.popleft()
            if resource in seen_resources:
                continue
            seen_resources.add(resource)
            entry = index.get(resource)
            if entry is None:
                unavailable_resources.add(resource)
                continue
            chunk, offset, size = entry
            path = args.root / ("pak01_dir.vpk" if chunk == 32767 else f"pak01_{chunk:03d}.vpk")
            if not path.is_file():
                unavailable_resources.add(resource)
                continue
            if path not in handles:
                handles[path] = path.open("rb")
            handle = handles[path]
            handle.seek(offset)
            data = handle.read(size)
            for match in RESOURCE.findall(data):
                child = normalize(match.decode("ascii"))
                resources.add(child)
                if (child.endswith(".vmat_c") or child.endswith(".vmdl_c")) and child not in seen_resources:
                    queue.append(child)
    finally:
        for handle in handles.values():
            handle.close()

    textures = {x for x in resources if x.endswith(".vtex_c")}
    texture_chunks = {index[x][0] for x in textures if x in index and index[x][0] != 32767}
    missing = sorted(texture_chunks - known)
    missing_paths = sorted(x for x in textures if x in index and index[x][0] in missing)
    print(f"Map materials: {len(initial_materials)}; shared models: {len(initial_models)}; traversed: {len(seen_resources)}; unavailable: {len(unavailable_resources)}")
    print(f"Resources referenced: {len(resources)}, texture paths: {len(textures)}, indexed textures: {len(textures & index.keys())}")
    print(f"Texture chunks: {len(texture_chunks)}, beyond known: {len(missing)}")
    print(f"Unscanned resource chunk counts: {dict(sorted(Counter(index[x][0] for x in unavailable_resources if x in index).items()))}")
    print(f"Unmatched resource examples: {sorted(x for x in unavailable_resources if x not in index)[:10]}")
    print(f"Unmatched texture examples: {sorted(textures - index.keys())[:10]}")
    for number in missing:
        examples = [x for x in missing_paths if index[x][0] == number]
        print(f"pak01_{number:03d}.vpk: {len(examples)} textures, e.g. {', '.join(examples[:3])}")
    if args.output:
        args.output.write_text("\n".join(f"game/csgo/pak01_{num:03d}.vpk" for num in missing) + ("\n" if missing else ""), encoding="utf-8")
    if args.paths_output:
        args.paths_output.write_text("\n".join(missing_paths) + ("\n" if missing_paths else ""), encoding="utf-8")


if __name__ == "__main__":
    main()
