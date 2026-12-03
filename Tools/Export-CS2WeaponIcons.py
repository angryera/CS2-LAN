"""Export the CS2 equipment silhouettes used by the additional buy-menu weapons.

Requires the local CS2 depot, Source2Viewer CLI, and resvg_py in
.local/hud-python (the same renderer used for the existing HUD icons).
"""

from __future__ import annotations

import argparse
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import uuid


ROOT = Path(__file__).resolve().parents[1]
ICON_KEYS = (
    "bizon", "cz75a", "g3sg1", "hkp2000", "m249", "mp5sd",
    "negev", "nova", "revolver", "scar20", "xm1014",
)
sys.path.insert(0, str(ROOT / ".local/hud-python"))
import resvg_py  # noqa: E402


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path,
                        default=ROOT / ".local/Source2Viewer/Source2Viewer-CLI.exe")
    parser.add_argument("--cs2-install", type=Path,
                        default=ROOT / ".local/dust2-complete")
    parser.add_argument("--output", type=Path,
                        default=ROOT / "UnityProject/Assets/Resources/Hud/Icons")
    args = parser.parse_args()

    vpk = args.cs2_install / "game/csgo/pak01_dir.vpk"
    gameinfo = args.cs2_install / "game/csgo/gameinfo.gi"
    for path in (args.cli, vpk, gameinfo):
        if not path.is_file():
            raise SystemExit(f"Missing CS2 export input: {path}")
    template = (args.output / "knife.png.meta").read_text(encoding="utf-8")
    template_guid = re.search(r"^guid: ([0-9a-f]{32})$", template, re.M)
    if template_guid is None:
        raise SystemExit("Existing icon importer template has no Unity GUID")

    with tempfile.TemporaryDirectory(prefix="cs2-weapon-icons-") as stage_name:
        for key in ICON_KEYS:
            source = f"panorama/images/icons/equipment/{key}.vsvg_c"
            svg = Path(stage_name) / f"{key}.svg"
            result = subprocess.run(
                [str(args.cli), "-i", str(vpk), "-f", source, "-o", str(svg),
                 "-d", "--game", str(gameinfo)],
                capture_output=True, text=True,
            )
            if result.returncode or not svg.is_file():
                raise RuntimeError(f"Could not export {source}: "
                                   f"{(result.stdout + result.stderr)[-1200:]}")
            dimensions = re.search(
                r'<svg\b[^>]*width="([\d.]+)(?:px)?"[^>]*height="([\d.]+)(?:px)?"',
                svg.read_text(encoding="utf-8"), re.S)
            if dimensions is None:
                raise RuntimeError(f"No SVG dimensions in {source}")
            width, height = (float(value) for value in dimensions.groups())
            scale = 320.0 / max(width, height)
            png = resvg_py.svg_to_bytes(
                svg_path=str(svg), width=max(1, round(width * scale)),
                height=max(1, round(height * scale)))
            if not png.startswith(b"\x89PNG\r\n\x1a\n"):
                raise RuntimeError(f"Renderer produced invalid PNG for {source}")
            destination = args.output / f"{key}.png"
            destination.write_bytes(png)
            meta = destination.with_suffix(".png.meta")
            if not meta.exists():
                meta.write_text(template.replace(template_guid.group(1),
                                                 uuid.uuid4().hex, 1), encoding="utf-8")
            print(f"{source} -> {destination.name}")


if __name__ == "__main__":
    main()
