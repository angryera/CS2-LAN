"""Export source-backed CS2 gameplay sounds from a local game VPK.

Source2Viewer-CLI decompiles each compiled ``.vsnd_c`` resource. Most sounds
become WAV files; the music cues retain their MP3 encoding. The manifest lists
the exact VPK source path and SHA-256 of each copied Unity resource.
"""

from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile
import uuid


PROJECT_ROOT = Path(__file__).resolve().parents[1]
RESOURCE_ROOT = "Assets/Resources/Sounds"
META_NAMESPACE = uuid.UUID("52d84bbc-15a1-458c-853d-8cac653aaf36")


def sound_sources() -> dict[str, str]:
    """Map stable Unity resource names to exact compiled CS2 sound paths."""
    sounds: dict[str, str] = {}

    def add(destination: str, source: str) -> None:
        if destination in sounds:
            raise ValueError(f"Duplicate audio destination: {destination}")
        if not source.startswith("sounds/") or not source.endswith(".vsnd_c"):
            raise ValueError(f"Expected a compiled Source 2 sound: {source}")
        sounds[destination] = source

    # CS2 has surface-specific footstep variations. The first three clips of
    # each surface are retained for a compact, deterministic rotation.
    surfaces = {
        "concrete": "concrete_ct",
        "dirt": "dirt",
        "grass": "grass",
        "gravel": "gravel",
        "metal": "metal_solid",
        "sand": "sand",
        "tile": "tile",
        "water": "water_wade",
        "wood": "wood",
    }
    for surface, source_stem in surfaces.items():
        for variation in range(1, 4):
            source_index = variation + 34 if surface == "metal" else variation
            suffix = "" if variation == 1 else f"_{variation}"
            add(f"Movement/{surface}_step{suffix}",
                f"sounds/player/footsteps/{source_stem}_{source_index:02}.vsnd_c")
    add("Movement/jump", "sounds/player/footsteps/jump_launch_01.vsnd_c")
    add("Movement/land", "sounds/player/footsteps/land_concrete_01.vsnd_c")
    add("Movement/sand_land", "sounds/player/footsteps/land_sand_01.vsnd_c")
    add("Movement/dirt_land", "sounds/player/footsteps/land_dirt_01.vsnd_c")
    add("Movement/metal_land", "sounds/player/footsteps/land_metal_solid_01.vsnd_c")

    # CS2 reloads are assembled from animation-timed foley events. Keep the
    # phases separate, rather than pretending a magazine sound is a full reload.
    # Each tuple is (VPK folder, draw, magazine out, magazine in, action/bolt).
    weapons = {
        "ak47": ("ak47", "ak47_draw", "ak47_clipout_01", "ak47_addammo_02", "ak47_boltpull_01"),
        "galilar": ("galilar", "galil_draw", "galil_clipout", "galil_clipin", "galil_boltforward"),
        "sg556": ("sg556", "sg556_draw", "sg556_clipout", "sg556_clipin", "sg556_boltforward"),
        "ssg08": ("ssg08", "ssg08_draw", "ssg08_clipout", "ssg08_clipin", "ssg08_boltforward"),
        "awp": ("awp", "awp_draw", "awp_clipout", "awp_clipin", "awp_boltforward"),
        "famas": ("famas", "famas_draw", "famas_clipout", "famas_clipin", "famas_boltforward"),
        "aug": ("aug", "aug_draw", "aug_clipout", "aug_clipin", "aug_boltrelease"),
        "m4a1": ("m4a1", "m4a1_draw", "m4a1_clipout", "m4a1_clipin", "m4a1_boltforward"),
        "m4a1_silencer": ("m4a1", "m4a1_draw", "m4a1_clipout", "m4a1_clipin", "m4a1_silencer_boltforward"),
        "mac10": ("mac10", "mac10_draw", "mac10_clipout", "mac10_clipin", "mac10_boltforward"),
        "mp7": ("mp7", "mp7_draw", "mp7_clipout", "mp7_clipin", "mp7_slideforward"),
        "ump45": ("ump45", "ump45_draw", "ump45_clipout", "ump45_clipin", "ump45_boltforward"),
        "p90": ("p90", "p90_draw", "p90_clipout", "p90_clipin", "p90_boltforward"),
        "mp9": ("mp9", "mp9_draw", "mp9_clipout", "mp9_clipin", "mp9_boltforward"),
        "sawedoff": ("sawedoff", "sawedoff_draw", None, "sawedoff_insertshell_01", "sawedoff_pump"),
        "mag7": ("mag7", "mag7_draw", "mag7_clipout", "mag7_clipin", "mag7_pump_forward"),
        "glock": ("glock18", "glock_draw", "glock_clipout", "glock_clipin", "glock_sliderelease"),
        "usp_silencer": ("usp", "usp_draw", "usp_clipout", "usp_clipin", "usp_sliderelease"),
        "elite": ("elite", "elite_draw", "elite_clipout", "elite_leftclipin", "elite_sliderelease"),
        "p250": ("p250", "p250_draw", "p250_clipout", "p250_clipin", "p250_sliderelease"),
        "tec9": ("tec9", "tec9_draw", "tec9_clipout", "tec9_clipin", "tec9_boltrelease"),
        "fiveseven": ("fiveseven", "fiveseven_draw", "fiveseven_clipout", "fiveseven_clipin", "fiveseven_sliderelease"),
        "deagle": ("deagle", "de_draw", "de_clipout", "de_clipin", "de_slideforward"),
    }
    for weapon_id, (folder, draw, reload_out, reload_in, reload_bolt) in weapons.items():
        for phase, stem in (
            ("draw", draw),
            ("reload_out", reload_out),
            ("reload_in", reload_in),
            ("reload_bolt", reload_bolt),
        ):
            if stem:
                add(f"Weapons/weapon_{weapon_id}_{phase}",
                    f"sounds/weapons/{folder}/{stem}.vsnd_c")
    add("Weapons/weapon_knife_draw", "sounds/weapons/knife/knife_deploy1.vsnd_c")
    add("Weapons/weapon_taser_draw", "sounds/weapons/taser/taser_draw.vsnd_c")

    add("Weapons/common_draw", "sounds/weapons/foley/gear_draw_08.vsnd_c")
    add("Weapons/common_reload_out", "sounds/weapons/magazine_slide_01.vsnd_c")
    add("Weapons/common_reload_in", "sounds/weapons/ak47/ak47_addammo_02.vsnd_c")
    add("Weapons/common_reload_bolt", "sounds/weapons/ak47/ak47_boltpull.vsnd_c")

    grenades = {
        "he_draw": "sounds/weapons/hegrenade/he_draw.vsnd_c",
        "he_pin": "sounds/weapons/hegrenade/pinpull.vsnd_c",
        "he_throw": "sounds/weapons/hegrenade/grenade_throw.vsnd_c",
        "he_bounce": "sounds/weapons/hegrenade/he_bounce-1.vsnd_c",
        "he_explode": "sounds/weapons/hegrenade/hegrenade_detonate_02.vsnd_c",
        "flash_draw": "sounds/weapons/flashbang/flashbang_draw.vsnd_c",
        "flash_pin": "sounds/weapons/flashbang/pinpull.vsnd_c",
        "flash_throw": "sounds/weapons/flashbang/grenade_throw.vsnd_c",
        "flash_bounce": "sounds/weapons/flashbang/grenade_hit1.vsnd_c",
        "flash_explode": "sounds/weapons/flashbang/flashbang_explode1.vsnd_c",
        "flash_ring": "sounds/weapons/flashbang/explosion_ring.vsnd_c",
        "smoke_draw": "sounds/weapons/smokegrenade/smokegrenade_draw.vsnd_c",
        "smoke_pin": "sounds/weapons/smokegrenade/pinpull.vsnd_c",
        "smoke_throw": "sounds/weapons/smokegrenade/grenade_throw.vsnd_c",
        "smoke_bounce": "sounds/weapons/smokegrenade/grenade_hit1.vsnd_c",
        "smoke_explode": "sounds/weapons/smokegrenade/sg_explode_distant.vsnd_c",
        "smoke_emit": "sounds/weapons/smokegrenade/smoke_emit.vsnd_c",
        "molotov_draw": "sounds/weapons/molotov/molotov_draw.vsnd_c",
        # The dedicated fire_ignite variants are indexed but their VPK chunks
        # are absent from the local depot. This available fire throw foley is
        # the closest source-backed ignition cue for priming.
        "molotov_pin": "sounds/weapons/molotov/molotov_throw_fire_01.vsnd_c",
        "molotov_throw": "sounds/weapons/molotov/molotov_throw_01.vsnd_c",
        "molotov_bounce": "sounds/physics/weapons/weapon_molotov_impact_01.vsnd_c",
        "molotov_explode": "sounds/weapons/molotov/molotov_detonate_1.vsnd_c",
        "incendiary_draw": "sounds/weapons/incgrenade/inc_grenade_draw.vsnd_c",
        "incendiary_pin": "sounds/weapons/incgrenade/pinpull.vsnd_c",
        "incendiary_throw": "sounds/weapons/incgrenade/inc_grenade_throw.vsnd_c",
        "incendiary_bounce": "sounds/weapons/incgrenade/inc_bounce.vsnd_c",
        "incendiary_explode": "sounds/weapons/incgrenade/inc_grenade_detonate_1.vsnd_c",
        "decoy_draw": "sounds/weapons/decoy/decoy_draw.vsnd_c",
        "decoy_pin": "sounds/weapons/decoy/pinpull.vsnd_c",
        "decoy_throw": "sounds/weapons/decoy/grenade_throw.vsnd_c",
        "decoy_bounce": "sounds/physics/weapons/weapon_hegrenade_impact_03.vsnd_c",
    }
    for event, source in grenades.items():
        add(f"Grenades/{event}", source)

    add("Rounds/buy_start", "sounds/music/valve_cs2_01/startround_01.vsnd_c")
    add("Rounds/live_start", "sounds/music/valve_cs2_01/startaction_01.vsnd_c")
    return sounds


def meta_guid(unity_path: str) -> str:
    return uuid.uuid5(META_NAMESPACE, unity_path).hex


def write_meta(path: Path, unity_path: str, folder: bool = False) -> None:
    meta = path.with_name(path.name + ".meta")
    if meta.exists():
        return  # Keep any GUID already assigned by Unity.
    guid = meta_guid(unity_path)
    if folder:
        body = ("fileFormatVersion: 2\n"
                f"guid: {guid}\n"
                "folderAsset: yes\n"
                "DefaultImporter:\n"
                "  externalObjects: {}\n"
                "  userData: \n"
                "  assetBundleName: \n"
                "  assetBundleVariant: \n")
    elif path.suffix == ".json":
        body = ("fileFormatVersion: 2\n"
                f"guid: {guid}\n"
                "TextScriptImporter:\n"
                "  externalObjects: {}\n"
                "  userData: \n"
                "  assetBundleName: \n"
                "  assetBundleVariant: \n")
    else:
        body = ("fileFormatVersion: 2\n"
                f"guid: {guid}\n"
                "AudioImporter:\n"
                "  externalObjects: {}\n"
                "  serializedVersion: 6\n"
                "  defaultSettings:\n"
                "    loadType: 0\n"
                "    sampleRateSetting: 0\n"
                "    sampleRateOverride: 44100\n"
                "    compressionFormat: 1\n"
                "    quality: 1\n"
                "    conversionMode: 0\n"
                "  platformSettingOverrides: {}\n"
                "  forceToMono: 0\n"
                "  normalize: 1\n"
                "  preloadAudioData: 1\n"
                "  loadInBackground: 0\n"
                "  ambisonic: 0\n"
                "  3D: 1\n"
                "  userData: \n"
                "  assetBundleName: \n"
                "  assetBundleVariant: \n")
    meta.write_text(body, encoding="utf-8", newline="\n")


def decompile(cli: Path, archive: Path, gameinfo: Path, stage: Path,
              source: str) -> Path:
    result = subprocess.run(
        [str(cli), "-i", str(archive), "-f", source, "-o", str(stage),
         "-d", "--game", str(gameinfo)],
        capture_output=True, text=True,
    )
    stem = stage.joinpath(*source.removesuffix(".vsnd_c").split("/"))
    candidates = [stem.with_suffix(extension) for extension in (".wav", ".mp3", ".ogg")]
    outputs = [path for path in candidates if path.is_file()]
    if result.returncode or len(outputs) != 1:
        detail = (result.stdout + result.stderr).strip()
        raise RuntimeError(f"Could not export {source}: {detail[-1200:]}")
    return outputs[0]


def export(cli: Path, archive: Path, gameinfo: Path, target: Path,
           workers: int = 4) -> None:
    if not cli.is_file() or not archive.is_file() or not gameinfo.is_file():
        raise SystemExit(f"Missing Source2Viewer or CS2 depot: {cli}, {archive}, {gameinfo}")
    sounds = sound_sources()
    unique_sources = sorted(set(sounds.values()))
    with tempfile.TemporaryDirectory(prefix="cs2-gameplay-audio-") as stage_name:
        stage = Path(stage_name)
        exports: dict[str, Path] = {}
        with ThreadPoolExecutor(max_workers=workers) as pool:
            jobs = {pool.submit(decompile, cli, archive, gameinfo, stage, source): source
                    for source in unique_sources}
            failures = []
            for completed in as_completed(jobs):
                source = jobs[completed]
                try:
                    exports[source] = completed.result()
                except RuntimeError:
                    failures.append(source)
            if failures:
                raise RuntimeError(
                    "Local VPK is missing data for these indexed sounds:\n" +
                    "\n".join(sorted(failures)))

        entries = []
        for destination, source in sorted(sounds.items()):
            output = exports[source]
            relative = Path(destination + output.suffix)
            unity_path = f"{RESOURCE_ROOT}/{relative.as_posix()}"
            wav = target / relative
            wav.parent.mkdir(parents=True, exist_ok=True)
            wav.write_bytes(output.read_bytes())
            write_meta(wav.parent, f"{RESOURCE_ROOT}/{relative.parent.as_posix()}", True)
            write_meta(wav, unity_path)
            entries.append({
                "source": source,
                "unityPath": unity_path,
                "sha256": hashlib.sha256(wav.read_bytes()).hexdigest(),
            })
            print(f"{source} -> {relative.as_posix()}", flush=True)

    try:
        archive_name = archive.relative_to(PROJECT_ROOT).as_posix()
    except ValueError:
        archive_name = archive.as_posix()
    manifest = target / "gameplay-source-manifest.json"
    manifest.write_text(
        json.dumps({"archive": archive_name, "files": entries}, indent=2) + "\n",
        encoding="utf-8", newline="\n",
    )
    write_meta(manifest, f"{RESOURCE_ROOT}/{manifest.name}")
    print(f"Exported {len(entries)} gameplay audio assets to {target}")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path,
                        default=PROJECT_ROOT / ".local/Source2Viewer/Source2Viewer-CLI.exe")
    parser.add_argument("--cs2-install", type=Path,
                        default=PROJECT_ROOT / ".local/dust2-complete")
    parser.add_argument("--output", type=Path,
                        default=PROJECT_ROOT / "UnityProject/Assets/Resources/Sounds")
    parser.add_argument("--workers", type=int, default=4)
    args = parser.parse_args()
    if args.workers < 1:
        parser.error("--workers must be positive")
    game = args.cs2_install.resolve() / "game/csgo"
    export(args.cli.resolve(), (game / "pak01_dir.vpk").resolve(),
           (game / "gameinfo.gi").resolve(), args.output.resolve(), args.workers)


if __name__ == "__main__":
    main()
