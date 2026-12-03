#!/usr/bin/env python3
"""Restore original CS2 color PNGs for transparent Source2Viewer glTF materials.

Source2Viewer's adapted color images can lose the alpha channel used by foliage,
decals, and other MASK/BLEND materials. Static overlays also lose their Source 2
blend mode in glTF. This restores their alpha and glTF mode before splitting.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import struct
import subprocess
import tempfile
from dataclasses import dataclass
from pathlib import Path, PurePosixPath
from urllib.parse import unquote, urlsplit


PNG_MAGIC = b"\x89PNG\r\n\x1a\n"
CLI_ERROR = re.compile(r"System\.[A-Za-z.]*Exception|Could not find file|Failed to load", re.I)


class RestoreError(ValueError):
    pass


@dataclass(frozen=True)
class ImageJob:
    uri: str
    destination: Path
    resource: str
    allow_animation_first_frame: bool = False


def relative_parts(value: str, what: str) -> tuple[str, ...]:
    if not isinstance(value, str) or not value or "\\" in value:
        raise RestoreError(f"{what} must be a nonempty forward-slash relative path: {value!r}")
    parsed = urlsplit(value)
    if parsed.scheme or parsed.netloc or parsed.query or parsed.fragment:
        raise RestoreError(f"{what} must be a relative path without a query or fragment: {value!r}")
    decoded = unquote(parsed.path)
    path = PurePosixPath(decoded)
    if (not path.parts or path.is_absolute() or "\\" in decoded or
            any(part in {".", ".."} for part in decoded.split("/")) or
            any("\x00" in part or ":" in part for part in path.parts)):
        raise RestoreError(f"{what} escapes its directory: {value!r}")
    return path.parts


def checked_index(items: list, index: object, description: str) -> int:
    if type(index) is not int or index < 0 or index >= len(items):
        raise RestoreError(f"Invalid {description} index: {index!r}")
    return index


def overlay_alpha_mode(material: dict) -> str | None:
    vmat = material.get("extras", {}).get("vmat", {})
    if vmat.get("ShaderName") != "csgo_static_overlay.vfx":
        return None
    blend_mode = vmat.get("IntParams", {}).get("F_BLEND_MODE")
    if blend_mode in (1, 3):  # Alpha blend and multiply blend need transparent rendering.
        return "BLEND"
    if blend_mode == 2:
        return "MASK"
    return None


def restore_overlay_modes(document: dict) -> bool:
    changed = False
    for material in document.get("materials", []):
        mode = overlay_alpha_mode(material)
        if mode is None or "baseColorTexture" not in material.get("pbrMetallicRoughness", {}):
            continue
        if material.get("alphaMode", "OPAQUE") != mode:
            material["alphaMode"] = mode
            changed = True
        if mode == "MASK":
            reference = material["extras"]["vmat"].get("FloatParams", {}).get("g_flAlphaTestReference", 0.5)
            if not isinstance(reference, (int, float)) or not 0 <= reference <= 1:
                raise RestoreError(f"Invalid static overlay alpha test reference: {reference!r}")
            if material.get("alphaCutoff", 0.5) != reference:
                material["alphaCutoff"] = reference
                changed = True
    return changed


def image_jobs(gltf_path: Path, document: dict | None = None) -> list[ImageJob]:
    if document is None:
        document = json.loads(gltf_path.read_text(encoding="utf-8"))
    materials = document.get("materials", [])
    textures = document.get("textures", [])
    images = document.get("images", [])
    staging = gltf_path.parent.resolve()
    by_destination: dict[str, ImageJob] = {}

    for material_id, material in enumerate(materials):
        if material.get("alphaMode", "OPAQUE") not in {"MASK", "BLEND"}:
            continue
        info = material.get("pbrMetallicRoughness", {}).get("baseColorTexture")
        if info is None:
            continue
        texture_id = checked_index(textures, info.get("index"),
                                   f"material {material_id} baseColorTexture")
        texture = textures[texture_id]
        image_id = checked_index(images, texture.get("source"),
                                 f"texture {texture_id} source")
        image = images[image_id]
        uri = image.get("uri")
        uri_parts = relative_parts(uri, f"image {image_id} URI")
        if PurePosixPath(*uri_parts).suffix.lower() != ".png":
            raise RestoreError(f"Alpha image {image_id} URI is not a PNG: {uri!r}")
        destination = staging.joinpath(*uri_parts)
        if not destination.is_file():
            raise RestoreError(f"Source export is missing alpha image {uri!r}: {destination}")
        destination = destination.resolve()
        if not destination.is_relative_to(staging):
            raise RestoreError(f"Image URI escapes staging directory: {uri!r}")

        vmat = material.get("extras", {}).get("vmat", {})
        texture_params = vmat.get("TextureParams", {})
        source_vtex = texture_params.get("g_tColor") or texture_params.get("g_tColor1")
        vtex_parts = relative_parts(source_vtex, f"material {material_id} color texture")
        vtex = PurePosixPath(*vtex_parts)
        if vtex.suffix.lower() != ".vtex":
            raise RestoreError(
                f"Material {material_id} color texture is not a .vtex resource path: "
                f"{source_vtex!r}"
            )
        resource = str(vtex.with_suffix(".vtex_c"))
        allow_animation_first_frame = (
            vmat.get("ShaderName") == "csgo_static_overlay.vfx" and
            vmat.get("IntParams", {}).get("F_TEXTURE_ANIMATION") == 1
        )
        key = os.path.normcase(str(destination))
        previous = by_destination.get(key)
        if previous is not None and previous.resource.casefold() != resource.casefold():
            raise RestoreError(
                f"Image URI conflict for {uri!r}: {previous.resource!r} and {resource!r}"
            )
        if previous is not None:
            allow_animation_first_frame &= previous.allow_animation_first_frame
        by_destination[key] = ImageJob(uri, destination, resource, allow_animation_first_frame)

    return list(by_destination.values())


def valid_png(path: Path) -> bool:
    with path.open("rb") as file:
        header = file.read(24)
    return (len(header) == 24 and header[:8] == PNG_MAGIC and
            header[12:16] == b"IHDR" and
            all(value > 0 for value in struct.unpack(">II", header[16:24])))


def extract_png(cli: Path, archive: Path, gameinfo: Path, resource: str,
                destination: Path, timeout: int,
                allow_animation_first_frame: bool = False) -> tuple[Path | None, str]:
    destination.mkdir(parents=True, exist_ok=True)
    command = [str(cli), "-i", str(archive), "-f", resource,
               "-o", str(destination), "-d", "--game", str(gameinfo)]
    try:
        result = subprocess.run(command, capture_output=True, text=True,
                                errors="replace", timeout=timeout, check=False)
    except subprocess.TimeoutExpired:
        return None, f"timed out after {timeout} seconds"
    log = (result.stdout + "\n" + result.stderr).strip()
    pngs = [path for path in destination.rglob("*")
            if path.is_file() and path.suffix.lower() == ".png"]
    if result.returncode == 0 and not CLI_ERROR.search(log):
        if len(pngs) == 1 and valid_png(pngs[0]):
            return pngs[0], ""
        if allow_animation_first_frame and len(pngs) > 1:
            first_name = Path(resource).stem + "_seq0_0.png"
            first_frames = [path for path in pngs if path.name.casefold() == first_name.casefold()]
            if len(first_frames) == 1 and valid_png(first_frames[0]):
                return first_frames[0], ""
    detail = re.sub(r"\s+", " ", log[-500:]).strip()
    return None, (f"exit {result.returncode}, {len(pngs)} PNG(s)"
                  + (f", log: {detail}" if detail else ""))


def restore(gltf_path: Path, cli: Path, shared_vpk: Path, gameinfo: Path,
            map_vpk: Path | None, timeout: int) -> None:
    for what, path in (("glTF", gltf_path), ("Source2Viewer CLI", cli),
                       ("shared VPK", shared_vpk), ("gameinfo", gameinfo)):
        if not path.is_file():
            raise RestoreError(f"{what} file is missing: {path}")
    if map_vpk is not None and not map_vpk.is_file():
        raise RestoreError(f"Map VPK file is missing: {map_vpk}")
    document = json.loads(gltf_path.read_text(encoding="utf-8"))
    modes_changed = restore_overlay_modes(document)
    jobs = image_jobs(gltf_path, document)
    if not jobs:
        print("No MASK/BLEND baseColorTexture images to restore")
        return

    archives = [("shared", shared_vpk)]
    if map_vpk is not None and map_vpk.resolve() != shared_vpk.resolve():
        archives.append(("map", map_vpk))
    extracted: list[tuple[ImageJob, Path, str]] = []
    with tempfile.TemporaryDirectory(prefix="cs2-alpha-") as temp:
        work = Path(temp)
        for job_id, job in enumerate(jobs):
            attempts = []
            for archive_name, archive in archives:
                png, detail = extract_png(cli, archive, gameinfo, job.resource,
                                          work / f"{job_id:04d}-{archive_name}", timeout,
                                          job.allow_animation_first_frame)
                if png is not None:
                    extracted.append((job, png, archive_name))
                    break
                attempts.append(f"{archive_name} VPK: {detail}")
            else:
                raise RestoreError(
                    f"Could not extract {job.resource} for {job.uri}: {'; '.join(attempts)}"
                )

        # All resources are verified before any source export image is replaced.
        for job, png, archive_name in extracted:
            with tempfile.NamedTemporaryFile(dir=job.destination.parent, suffix=".png",
                                             prefix=".cs2-alpha-", delete=False) as stage:
                staged = Path(stage.name)
            try:
                shutil.copyfile(png, staged)
                os.replace(staged, job.destination)
            finally:
                staged.unlink(missing_ok=True)
            print(f"Restored {job.uri} from {archive_name} VPK")
    if modes_changed:
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=gltf_path.parent,
                                         suffix=".gltf", prefix=".cs2-alpha-", delete=False) as stage:
            staged_gltf = Path(stage.name)
            json.dump(document, stage, ensure_ascii=False, separators=(",", ":"))
        try:
            os.replace(staged_gltf, gltf_path)
        finally:
            staged_gltf.unlink(missing_ok=True)
        print("Restored Source 2 static-overlay blend modes in glTF")
    print(f"Restored {len(jobs)} unique alpha images")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", required=True, type=Path, help="Source2Viewer staging glTF")
    parser.add_argument("--viewer-cli", required=True, type=Path, help="Source2Viewer-CLI.exe")
    parser.add_argument("--shared-vpk", required=True, type=Path, help="pak01_dir.vpk")
    parser.add_argument("--gameinfo", required=True, type=Path, help="gameinfo.gi")
    parser.add_argument("--map-vpk", type=Path, help="Optional map VPK fallback")
    parser.add_argument("--timeout-seconds", type=int, default=180,
                        help="Timeout per extraction attempt (default: 180)")
    args = parser.parse_args()
    if args.timeout_seconds <= 0:
        parser.error("--timeout-seconds must be positive")
    try:
        restore(args.input, args.viewer_cli, args.shared_vpk,
                args.gameinfo, args.map_vpk, args.timeout_seconds)
    except (RestoreError, OSError, json.JSONDecodeError) as exc:
        parser.exit(1, f"error: {exc}\n")


if __name__ == "__main__":
    main()
