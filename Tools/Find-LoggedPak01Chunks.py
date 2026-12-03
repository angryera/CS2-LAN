"""Map Source 2 Viewer resource paths in a log to CS2 pak01 archive chunks."""

import argparse
import json
import re
from pathlib import Path


INDEX_ENTRY = re.compile(r"^(\S+)\s+crc=0x[0-9a-f]+\s+metadatasz=\d+\s+fnumber=(\d+)\b", re.I)
RESOURCE = re.compile(r"(?i)(?:materials|models|particles|sounds|maps)/[^\s\"']+?\.(?:vmat|vmdl|vtex|vpcf|vsnd|vmap)(?:_c)?\b")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("log", type=Path)
    parser.add_argument("--index", type=Path, default=Path(".local/pak01-index.txt"))
    parser.add_argument("--existing-list", type=Path)
    parser.add_argument("--gltf", type=Path,
                        help="Also scan Source 2 material TextureParams in an exported glTF")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()

    paths = set()
    for line in args.log.read_text(encoding="utf-8", errors="replace").splitlines():
        for match in RESOURCE.findall(line.replace("\\", "/")):
            path = match.lower()
            paths.add(path if path.endswith("_c") else path + "_c")
    if args.gltf:
        document = json.loads(args.gltf.read_text(encoding="utf-8"))
        for material in document.get("materials", []):
            params = material.get("extras", {}).get("vmat", {}).get("TextureParams", {})
            for value in params.values():
                if isinstance(value, str) and value.lower().endswith(".vtex"):
                    paths.add(value.lower().replace("\\", "/") + "_c")

    index = {}
    with args.index.open(encoding="utf-8", errors="replace") as stream:
        for line in stream:
            match = INDEX_ENTRY.match(line)
            if match and match.group(1) in paths:
                index[match.group(1)] = int(match.group(2))

    existing = set()
    if args.existing_list:
        existing = {int(m.group(1)) for line in args.existing_list.read_text().splitlines()
                    if (m := re.search(r"pak01_(\d+)\.vpk", line, re.I))}
    chunks = {number for number in index.values() if number != 32767}
    needed = chunks - existing
    lines = [f"game/csgo/pak01_{number:03d}.vpk" for number in sorted(needed)]
    print(f"Log resource paths: {len(paths)}; index matches: {len(index)}; chunks: {len(chunks)}; new chunks: {len(needed)}")
    print("\n".join(lines))
    if args.output:
        args.output.write_text("\n".join(lines) + ("\n" if lines else ""), encoding="utf-8")


if __name__ == "__main__":
    main()
