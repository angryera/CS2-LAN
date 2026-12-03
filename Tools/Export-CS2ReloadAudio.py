"""Export the exact sound events in the selected CS2 viewmodel reload clips.

The existing gameplay audio exporter keeps a small, generic set of reload
fragments. CS2's actual reloads have weapon-specific sound event tracks, with
more than three events and sometimes multiple randomized sound variants. This
exporter reads the official compiled .vnmclip and .vsndevts resources and
writes a Unity-friendly event timeline plus every referenced .vsnd clip.

Run after Export-CS2Viewmodels.ps1. Its staged source-manifest.json files are
used to identify the first-person reload actions selected for this viewer and
their exact durations. By default, all staged manifests are combined, so
single-weapon follow-up exports (such as AUG) are included. Pass one or more
--viewmodel-manifest paths to select a specific set instead.
"""

from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import hashlib
import importlib.util
import json
import math
from pathlib import Path
import re
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parents[1]
RESOURCE_ROOT = "Assets/Resources/Sounds"
MANIFEST_NAME = "reload-event-manifest.json"
ACTIONS = ("reload", "reload_empty", "reload_silent")
WEAPON_IDS = {"glock18": "weapon_glock"}


def load_gameplay_exporter():
    path = Path(__file__).with_name("Export-CS2GameplayAudio.py")
    spec = importlib.util.spec_from_file_location("cs2_gameplay_audio_export", path)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"Could not load {path}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def viewmodel_sources(paths: list[Path]) -> dict[str, dict[str, tuple[str, Path]]]:
    """Return selected reload source clips and their staged glTF durations."""
    sources: dict[str, dict[str, tuple[str, Path]]] = {}
    for manifest_path in sorted(paths, key=lambda path: path.stat().st_mtime):
        document = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
        for weapon, entry in document["weapons"].items():
            actions = entry.get("actions", {})
            selected = {}
            for action in ACTIONS:
                relative = actions.get(action)
                if relative is None:
                    continue
                marker = "/animation/"
                if marker not in "/" + relative:
                    raise RuntimeError(f"No animation source path in {relative}")
                source = "animation/" + relative.split(marker, 1)[1]
                source = source.removesuffix(".gltf") + ".vnmclip_c"
                gltf = (manifest_path.parent / relative).resolve()
                if not gltf.is_file():
                    raise RuntimeError(f"Missing exported viewmodel clip: {gltf}")
                selected[action] = (source, gltf)
            if selected:
                # A later single-weapon export supersedes an older staged copy.
                sources[weapon] = selected
    if not sources:
        raise RuntimeError("No first-person reload clips found in staged manifests")
    return sources


def clip_duration(gltf_path: Path) -> tuple[float, int]:
    document = json.loads(gltf_path.read_text(encoding="utf-8"))
    times = [
        document["accessors"][sampler["input"]]["max"][0]
        for animation in document.get("animations", [])
        for sampler in animation["samplers"]
    ]
    if not times:
        raise RuntimeError(f"No animation times in {gltf_path}")
    seconds = max(times)
    frame_span = round(seconds * 30.0)  # Official viewmodel clips are 30 fps.
    if frame_span <= 0 or abs(seconds * 30.0 - frame_span) > 0.01:
        raise RuntimeError(f"Unexpected viewmodel frame rate in {gltf_path}: {seconds}")
    return seconds, frame_span


def decompile_text(cli: Path, archive: Path, gameinfo: Path,
                   stage: Path, source: str, extension: str) -> str:
    result = subprocess.run(
        [str(cli), "-i", str(archive), "-f", source, "-o", str(stage),
         "-d", "--game", str(gameinfo)],
        capture_output=True, text=True,
    )
    output = stage.joinpath(*source.removesuffix("_c").split("/"))
    if result.returncode or not output.is_file() or output.suffix != extension:
        detail = (result.stdout + result.stderr).strip()
        raise RuntimeError(f"Could not decompile {source}: {detail[-1200:]}")
    return output.read_text(encoding="utf-8")


def parse_sound_events(text: str) -> dict[str, dict]:
    """Map Source 2 sound event names to clips and scalar mix parameters."""
    result = {}
    for match in re.finditer(
            r"^\t([^\r\n=]+?) =\s*\n\t\{(.*?)^\t\}", text, re.M | re.S):
        name, body = match.groups()
        clips = re.findall(r'"(sounds/[^"\r\n]+\.vsnd)"', body)
        if not clips:
            continue
        volume = re.search(r"^\t\tvolume = ([0-9.]+)$", body, re.M)
        pitch = re.search(r"^\t\tpitch = ([0-9.]+)$", body, re.M)
        pitch_random_min = re.search(
            r"^\t\tpitch_random_min = ([-0-9.]+)$", body, re.M)
        pitch_random_max = re.search(
            r"^\t\tpitch_random_max = ([-0-9.]+)$", body, re.M)
        volume_random_min = re.search(
            r"^\t\tvolume_random_min = ([-0-9.]+)$", body, re.M)
        volume_random_max = re.search(
            r"^\t\tvolume_random_max = ([-0-9.]+)$", body, re.M)
        delay = re.search(r"^\t\tdelay = ([0-9.]+)$", body, re.M)
        position_offset = re.search(
            r"^\t\tposition_offset = \[ ([-0-9.]+), ([-0-9.]+), ([-0-9.]+) \]$",
            body, re.M)
        result[name.lower()] = {
            "sourceSounds": [path + "_c" for path in dict.fromkeys(clips)],
            "volume": float(volume.group(1)) if volume else 1.0,
            "pitch": float(pitch.group(1)) if pitch else 1.0,
            "pitchRandomMin": float(pitch_random_min.group(1))
                if pitch_random_min else 0.0,
            "pitchRandomMax": float(pitch_random_max.group(1))
                if pitch_random_max else 0.0,
            "volumeRandomMin": float(volume_random_min.group(1))
                if volume_random_min else 0.0,
            "volumeRandomMax": float(volume_random_max.group(1))
                if volume_random_max else 0.0,
            "delaySeconds": float(delay.group(1)) if delay else 0.0,
            "positionOffset": [float(position_offset.group(index)) for index in (1, 2, 3)]
                if position_offset else [0.0, 0.0, 0.0],
        }
    return result


def parse_clip_events(text: str) -> list[tuple[float, str]]:
    events = []
    for match in re.finditer(
            r'_class = "CNmClipDocEvent_Sound"(?P<body>.*?)\n\s*\}',
            text, re.S):
        body = match.group("body")
        frame = re.search(r"m_flStartTime = ([0-9.]+)", body)
        name = re.search(r'm_name = "([^"]+)"', body)
        if frame and name:
            events.append((float(frame.group(1)), name.group(1)))
    return sorted(events, key=lambda event: event[0])


def resource_name(sound_event: str) -> str:
    slug = re.sub(r"[^a-z0-9]+", "_", sound_event.lower()).strip("_")
    return f"Sounds/Weapons/ReloadEvents/{slug}"


def export(cli: Path, archive: Path, gameinfo: Path, target: Path,
           viewmodel_manifests: list[Path], workers: int) -> None:
    if not cli.is_file() or not archive.is_file() or not gameinfo.is_file():
        raise RuntimeError("Source2Viewer CLI or CS2 depot files are missing")
    selected = viewmodel_sources(viewmodel_manifests)
    helper = load_gameplay_exporter()

    with tempfile.TemporaryDirectory(prefix="cs2-reload-audio-") as stage_name:
        stage = Path(stage_name)
        event_source = "soundevents/game_sounds_weapons.vsndevts_c"
        sound_events = parse_sound_events(decompile_text(
            cli, archive, gameinfo, stage, event_source, ".vsndevts"))

        jobs = []
        for weapon, actions in selected.items():
            for action, (source, gltf) in actions.items():
                jobs.append((weapon, action, source, gltf))

        def read_clip(job):
            weapon, action, source, gltf = job
            text = decompile_text(cli, archive, gameinfo, stage, source, ".vnmclip")
            duration, frame_span = clip_duration(gltf)
            return weapon, action, source, duration, frame_span, parse_clip_events(text)

        clips = []
        with ThreadPoolExecutor(max_workers=workers) as pool:
            futures = [pool.submit(read_clip, job) for job in jobs]
            for future in as_completed(futures):
                clips.append(future.result())

        files_by_name: dict[str, str] = {}
        weapons: dict[str, dict] = {}
        for weapon, action, source, duration, frame_span, clip_events in sorted(clips):
            weapon_id = WEAPON_IDS.get(weapon, "weapon_" + weapon)
            # Some Source 2 clips (notably M249 and XM1014 reloads) carry
            # authored sound events after the last bone key in the exported
            # glTF. Preserve every event by scaling its full event timeline
            # over the viewer's reload progress.
            event_span = max(frame_span, math.ceil(max(
                (frame for frame, _ in clip_events), default=0.0)))
            if event_span > frame_span:
                print(f"Extended {weapon} {action} sound timeline "
                      f"from {frame_span} to {event_span} frames")
            output_events = []
            for frame, event_name in clip_events:
                definition = sound_events.get(event_name.lower())
                if definition is None:
                    raise RuntimeError(
                        f"Official sound event missing: {source} -> {event_name}")
                if frame < 0 or frame > event_span:
                    raise RuntimeError(
                        f"Sound event frame outside timeline: {source} frame {frame}/{event_span}")
                base = resource_name(event_name)
                source_sounds = definition["sourceSounds"]
                variants = []
                for index, sound_source in enumerate(source_sounds, 1):
                    resource = base if index == 1 else f"{base}_{index}"
                    previous = files_by_name.setdefault(resource, sound_source)
                    if previous != sound_source:
                        raise RuntimeError(f"Resource collision: {resource}")
                    variants.append(resource)
                output_events.append({
                    "time": round(frame / event_span, 7),
                    "path": base,
                    "variants": variants,
                    "soundEvent": event_name,
                    "sourceSound": source_sounds[0],
                    "sourceSounds": source_sounds,
                    "volume": definition["volume"],
                    "pitch": definition["pitch"],
                    "pitchRandomMin": definition["pitchRandomMin"],
                    "pitchRandomMax": definition["pitchRandomMax"],
                    "volumeRandomMin": definition["volumeRandomMin"],
                    "volumeRandomMax": definition["volumeRandomMax"],
                    "delaySeconds": definition["delaySeconds"],
                    "positionOffset": definition["positionOffset"],
                })
            weapon_entry = weapons.setdefault(weapon_id, {
                "weaponId": weapon_id, "actions": [],
            })
            weapon_entry["actions"].append({
                "action": action,
                "sourceClip": source,
                "durationSeconds": round(duration, 5),
                "frameSpan": event_span,
                "events": output_events,
            })

        exports = {}
        with ThreadPoolExecutor(max_workers=workers) as pool:
            futures = {
                pool.submit(helper.decompile, cli, archive, gameinfo, stage, source): source
                for source in sorted(set(files_by_name.values()))
            }
            for future in as_completed(futures):
                exports[futures[future]] = future.result()

        files = []
        for resource, source in sorted(files_by_name.items()):
            relative = resource.removeprefix("Sounds/") + exports[source].suffix
            destination = target / relative
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes(exports[source].read_bytes())
            unity_path = f"{RESOURCE_ROOT}/{relative}"
            helper.write_meta(destination.parent,
                              f"{RESOURCE_ROOT}/{Path(relative).parent.as_posix()}", True)
            helper.write_meta(destination, unity_path)
            files.append({
                "source": source,
                "unityPath": unity_path,
                "sha256": hashlib.sha256(destination.read_bytes()).hexdigest(),
            })

        try:
            archive_name = archive.relative_to(ROOT).as_posix()
        except ValueError:
            archive_name = archive.as_posix()
        document = {
            "format": 1,
            "archive": archive_name,
            "soundEventsSource": event_source,
            "weapons": [weapons[key] for key in sorted(weapons)],
            "files": files,
        }
        manifest_path = target / MANIFEST_NAME
        manifest_path.write_text(json.dumps(document, indent=2) + "\n",
                                 encoding="utf-8", newline="\n")
        helper.write_meta(manifest_path, f"{RESOURCE_ROOT}/{MANIFEST_NAME}")
        print(f"Exported {len(files)} reload cue assets and "
              f"{len(jobs)} action timelines to {target}")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path,
                        default=ROOT / ".local/Source2Viewer/Source2Viewer-CLI.exe")
    parser.add_argument("--cs2-install", type=Path,
                        default=ROOT / ".local/dust2-complete")
    parser.add_argument("--output", type=Path,
                        default=ROOT / "UnityProject/Assets/Resources/Sounds")
    parser.add_argument("--viewmodel-manifest", type=Path, action="append")
    parser.add_argument("--workers", type=int, default=4)
    args = parser.parse_args()
    if args.workers < 1:
        parser.error("--workers must be positive")
    manifests = args.viewmodel_manifest or list(
        (ROOT / ".local/viewmodel-exports").glob("*/source-manifest.json"))
    if not manifests:
        parser.error("No staged viewmodel source-manifest.json files found")
    game = args.cs2_install.resolve() / "game/csgo"
    export(args.cli.resolve(), (game / "pak01_dir.vpk").resolve(),
           (game / "gameinfo.gi").resolve(), args.output.resolve(),
           [path.resolve() for path in manifests], args.workers)


if __name__ == "__main__":
    main()
