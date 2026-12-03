"""Map CS2 resource references printed by Source2Viewer to pak01 chunks.

The input is `Source2Viewer-CLI -i maps/de_NAME.vpk -b RERL -e vmdl_c`.
This examines map-local model references without loading shared pak01 archives.
"""

from __future__ import annotations

import argparse
import re
from collections import Counter
from pathlib import Path


REFERENCE = re.compile(r'CResourceString m_pResourceName = "([^"]+)"')
INDEX_ENTRY = re.compile(r"^(\S+)\s+crc=0x[0-9a-f]+\s+metadatasz=\d+\s+fnumber=(\d+)\b", re.I)
CHUNK = re.compile(r"pak01_(\d+)\.vpk", re.I)


def read_chunk_list(path: Path) -> set[int]:
    return {int(m.group(1)) for line in path.read_text().splitlines() if (m := CHUNK.search(line))}


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--index", type=Path, default=Path(".local/pak01-index.txt"))
    parser.add_argument("--refs", type=Path, nargs="+", required=True)
    parser.add_argument("--known", type=Path, nargs="*", default=[])
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()

    refs = {
        value.lower().replace("\\", "/") + ("" if value.lower().endswith("_c") else "_c")
        for path in args.refs
        for value in REFERENCE.findall(path.read_text(encoding="utf-8", errors="replace"))
        if re.search(r"\.(?:vmat|vtex|vmdl|vpcf|vsnd)(?:_c)?$", value, re.I)
    }
    wanted = set(refs)
    chunks_by_path = {}
    for line in args.index.read_text(encoding="utf-8", errors="replace").splitlines():
        match = INDEX_ENTRY.match(line)
        if match and match.group(1).lower() in wanted:
            chunks_by_path[match.group(1).lower()] = int(match.group(2))
    chunks = {v for v in chunks_by_path.values() if v != 32767}
    known = set().union(*(read_chunk_list(p) for p in args.known))
    missing = sorted(chunks - known)
    print(f"References {len(refs)}, index matches {len(chunks_by_path)}, chunks {len(chunks)}, beyond known {len(missing)}")
    print(f"Reference types: {dict(Counter(Path(x).suffix for x in refs))}")
    print(f"Unmatched examples: {sorted(refs - chunks_by_path.keys())[:20]}")
    for num in missing:
        paths = [path for path, chunk in chunks_by_path.items() if chunk == num]
        print(f"pak01_{num:03d}.vpk: {len(paths)} refs, e.g. {', '.join(paths[:3])}")
    if args.output:
        args.output.write_text("\n".join(f"game/csgo/pak01_{num:03d}.vpk" for num in missing) + ("\n" if missing else ""), encoding="utf-8")


if __name__ == "__main__":
    main()
