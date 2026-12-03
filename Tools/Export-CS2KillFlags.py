"""Export the official CS2 HUD kill flags from the local game archive.

Source2Viewer decompiles Valve's compiled Panorama SVG, XML, CSS and texture
resources. resvg_py rasterizes the SVGs to transparent, 4x-size Unity sprites.
Run from the repository root with ``python Tools/Export-CS2KillFlags.py``.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import subprocess
import sys
import tempfile
import uuid
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
SOURCE_ROOT = ROOT / "UnityProject/Assets/CS2Source/HudKillFlags"
RUNTIME_ROOT = ROOT / "UnityProject/Assets/Resources/Hud/KillFlags"
SVG_NAMES = (
    "kill_1", "kill_2", "kill_3", "kill_4", "kill_5", "kill_extra",
    "kill_mask", "kill_pip_default", "kill_pip_headshot",
    "kill_pip_blast", "kill_pip_burn", "kill_pip_grenade",
    "kill_pip_shock", "kill_pip_slash",
)
AMMO_SVG_NAMES = (
    "ammo_reserve_magazine", "ammo_reserve_banana_mag",
    "ammo_reserve_shotgun_shell", "ammo_reserve_box",
)
UI_SVG_SOURCES = {
    "buyzone": "panorama/images/icons/ui/buyzone.vsvg_c",
    "weapon_pip": "panorama/images/hud/weapon_pip.vsvg_c",
}
PANORAMA_SOURCES = (
    "panorama/layout/hud/hudhealthammocenter.vxml_c",
    "panorama/styles/hud/hudhealthammocenter.vcss_c",
    "panorama/styles/hud/hud.vcss_c",
    "panorama/layout/hud/hudmoney.vxml_c",
    "panorama/styles/hud/hudmoney.vcss_c",
    "panorama/layout/hud/hudweaponselection.vxml_c",
    "panorama/styles/hud/hudweaponselection.vcss_c",
)
DOTS_SOURCE = "panorama/images/backgrounds/bluedots_large_png.vtex_c"
SVG_DIMENSIONS = re.compile(
    r'<svg\b[^>]*width="([\d.]+)(?:px)?"[^>]*height="([\d.]+)(?:px)?"', re.S
)
sys.path.insert(0, str(ROOT / ".local/hud-python"))
import resvg_py  # noqa: E402


def run_cli(cli: Path, vpk: Path, gameinfo: Path, source: str,
            destination: Path) -> None:
    result = subprocess.run(
        [str(cli), "-i", str(vpk), "-f", source, "-o", str(destination),
         "-d", "--game", str(gameinfo)],
        cwd=ROOT, capture_output=True, text=True, errors="replace",
    )
    if result.returncode:
        raise RuntimeError(f"Could not export {source}: "
                           f"{(result.stdout + result.stderr)[-1500:]}")


def write_meta(path: Path, *, folder: bool = False, sprite: bool = False) -> None:
    meta = Path(str(path) + ".meta")
    if meta.exists():
        return
    guid = uuid.uuid4().hex
    if folder:
        content = (f"fileFormatVersion: 2\nguid: {guid}\nfolderAsset: yes\n"
                   "DefaultImporter:\n  externalObjects: {}\n  userData: \n"
                   "  assetBundleName: \n  assetBundleVariant: \n")
    elif sprite:
        content = (ROOT / "UnityProject/Assets/Resources/Hud/Icons/ak47.png.meta"
                   ).read_text(encoding="utf-8")
        content = re.sub(r"(?m)^guid: [0-9a-f]{32}$", f"guid: {guid}", content)
        for before, after in (
            ("enableMipMap: 1", "enableMipMap: 0"),
            ("textureFormat: 1", "textureFormat: -1"),
            ("spriteMode: 0", "spriteMode: 1"),
            ("alphaIsTransparency: 0", "alphaIsTransparency: 1"),
            ("textureType: 0", "textureType: 8"),
            ("nPOTScale: 1", "nPOTScale: 0"),
            ("wrapU: 0", "wrapU: 1"),
            ("wrapV: 0", "wrapV: 1"),
            ("wrapW: 0", "wrapW: 1"),
            ("textureCompression: 1", "textureCompression: 0"),
        ):
            content = content.replace(before, after)
    else:
        content = (f"fileFormatVersion: 2\nguid: {guid}\nTextScriptImporter:\n"
                   "  externalObjects: {}\n  userData: \n  assetBundleName: \n"
                   "  assetBundleVariant: \n")
    meta.write_text(content, encoding="utf-8")


def ensure_directory(path: Path) -> None:
    if path.exists():
        return
    ensure_directory(path.parent) if path.parent != ROOT else None
    path.mkdir(exist_ok=True)
    if path.is_relative_to(ROOT / "UnityProject/Assets"):
        write_meta(path, folder=True)


def write_output(path: Path, data: bytes, *, sprite: bool = False) -> None:
    ensure_directory(path.parent)
    path.write_bytes(data)
    write_meta(path, sprite=sprite)


def hash_output(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path,
                        default=ROOT / ".local/Source2Viewer/Source2Viewer-CLI.exe")
    parser.add_argument("--cs2-install", type=Path,
                        default=ROOT / ".local/dust2-complete")
    parser.add_argument("--scale", type=float, default=4.0)
    args = parser.parse_args()
    vpk = args.cs2_install / "game/csgo/pak01_dir.vpk"
    gameinfo = args.cs2_install / "game/csgo/gameinfo.gi"
    for path in (args.cli, vpk, gameinfo):
        if not path.is_file():
            raise SystemExit(f"Missing export input: {path}")
    if args.scale < 1:
        raise SystemExit("Scale must be at least one")

    manifest: dict = {
        "archive": str(vpk),
        "svgScale": args.scale,
        "assets": [],
    }
    with tempfile.TemporaryDirectory(prefix="cs2-kill-flags-") as stage_name:
        stage = Path(stage_name)
        for name in (*SVG_NAMES, *AMMO_SVG_NAMES, *UI_SVG_SOURCES):
            source = UI_SVG_SOURCES.get(name, f"panorama/images/hud/{name}.vsvg_c")
            run_cli(args.cli, vpk, gameinfo, source, stage)
            svg = stage / source.removesuffix("_c").replace(".vsvg", ".svg")
            if not svg.is_file():
                raise RuntimeError(f"No SVG produced for {source}")
            original = svg.read_bytes()
            source_output = SOURCE_ROOT / source.removesuffix("_c").replace(".vsvg", ".svg.txt")
            write_output(source_output, original)
            dimensions = SVG_DIMENSIONS.search(original.decode("utf-8-sig"))
            if not dimensions:
                raise RuntimeError(f"Missing SVG size: {source}")
            width, height = (float(value) for value in dimensions.groups())
            png_width = max(1, round(width * args.scale))
            png_height = max(1, round(height * args.scale))
            png_data = resvg_py.svg_to_bytes(
                svg_path=str(svg), width=png_width, height=png_height)
            if not png_data.startswith(b"\x89PNG\r\n\x1a\n"):
                raise RuntimeError(f"Invalid PNG produced for {source}")
            runtime_output = (ROOT / "UnityProject/Assets/Resources/Hud/Icons"
                              if name in (*AMMO_SVG_NAMES, *UI_SVG_SOURCES)
                              else RUNTIME_ROOT) / f"{name}.png"
            write_output(runtime_output, png_data, sprite=True)
            manifest["assets"].append({
                "source": source,
                "svg": source_output.relative_to(ROOT).as_posix(),
                "svgSha256": hash_output(source_output),
                "png": runtime_output.relative_to(ROOT).as_posix(),
                "pngSha256": hash_output(runtime_output),
                "dimensions": [png_width, png_height],
            })
            print(f"{name}: {png_width}x{png_height}")

        for source in PANORAMA_SOURCES:
            run_cli(args.cli, vpk, gameinfo, source, stage)
            base = Path(source.removesuffix("_c"))
            source_file = stage / base.with_suffix(
                {".vxml": ".xml", ".vcss": ".css"}[base.suffix]
            )
            if not source_file.is_file():
                raise RuntimeError(f"No Panorama source produced for {source}")
            output = SOURCE_ROOT / (source_file.relative_to(stage).as_posix() + ".txt")
            write_output(output, source_file.read_bytes())
            manifest["assets"].append({
                "source": source,
                "text": output.relative_to(ROOT).as_posix(),
                "sha256": hash_output(output),
            })
            print(source)

        run_cli(args.cli, vpk, gameinfo, DOTS_SOURCE, stage)
        dots = stage / "panorama/images/backgrounds/bluedots_large_png.png"
        if not dots.is_file():
            raise RuntimeError(f"No texture produced for {DOTS_SOURCE}")
        dots_output = RUNTIME_ROOT / "bluedots_large.png"
        write_output(dots_output, dots.read_bytes(), sprite=True)
        manifest["assets"].append({
            "source": DOTS_SOURCE,
            "png": dots_output.relative_to(ROOT).as_posix(),
            "pngSha256": hash_output(dots_output),
        })
        print(f"{DOTS_SOURCE} -> {dots_output.name}")

    manifest_output = SOURCE_ROOT / "source-manifest.json"
    write_output(manifest_output,
                 (json.dumps(manifest, indent=2) + "\n").encode("utf-8"))
    print(f"Manifest: {manifest_output.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
