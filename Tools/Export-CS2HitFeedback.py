"""Export verified CS2 hit feedback resources from the local pak01 VPK.

Source 2 particles and materials are retained as decompiled definitions plus
their recursively referenced textures. They are not Unity particle prefabs.
Sounds become WAVs and Panorama vectors become PNGs. The JSON sound-event
table has a small runtime schema and keeps the complete Source 2 properties.

Run from the repository root with ``python Tools/Export-CS2HitFeedback.py``.
The source VPK and Source2Viewer paths can be overridden on the command line.
"""

from __future__ import annotations

import argparse
import ast
import hashlib
import json
import re
import subprocess
import sys
import tempfile
from collections import deque
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
DEFAULT_GAME = ROOT / ".local/dust2-complete/game/csgo"
DEFAULT_OUTPUT = ROOT / "UnityProject/Assets/Resources/HitFeedback"
DEFAULT_SOURCE_OUTPUT = ROOT / "UnityProject/Assets/CS2Source/HitFeedback"
SOUND_EVENT = "soundevents/game_sounds_player.vsndevts_c"

# All roots below were found in the installed pak01 directory. Their runtime
# selection is deliberately left to gameplay integration and reference checks.
PARTICLE_ROOTS = (
    "particles/blood_impact/blood_impact_basic.vpcf_c",
    "particles/blood_impact/blood_impact_low.vpcf_c",
    "particles/blood_impact/blood_impact_med.vpcf_c",
    "particles/blood_impact/blood_impact_high.vpcf_c",
    "particles/blood_impact/blood_impact_headshot.vpcf_c",
    "particles/blood_impact/blood_impact_low_ground_decal.vpcf_c",
    "particles/blood_impact/blood_impact_med_ground_decal.vpcf_c",
    "particles/blood_impact/blood_impact_high_ground_decal.vpcf_c",
    "particles/impact_fx/impact_helmet_headshot.vpcf_c",
    "particles/impact_fx/impact_armor_ricochet.vpcf_c",
    "particles/impact_fx/impact_hit_effect.vpcf_c",
    "particles/impact_fx/impact_hit_effect_kill.vpcf_c",
)

MATERIAL_ROOTS = (
    "materials/decals/bloodstain_001.vmat_c",
    "materials/decals/bloodstain_003.vmat_c",
    "materials/decals/bloodstain_003b.vmat_c",
    "materials/decals/blood/blood_decals_spray_low.vmat_c",
    "materials/decals/blood/blood_decals_spray_med.vmat_c",
    "materials/decals/blood/blood_decals_spray_high.vmat_c",
    "materials/effects/blood.vmat_c",
    "materials/particle/blood_drop.vmat_c",
)

HUD_ROOTS = (
    "panorama/images/hud/armor.vsvg_c",
    "panorama/images/hud/armor_helmet.vsvg_c",
    "panorama/images/hud/health_cross.vsvg_c",
    "panorama/images/hud/deathnotice/icon_headshot.vsvg_c",
    "panorama/images/hud/deathnotice/penetrate.vsvg_c",
    "panorama/images/hud/deathnotice/smoke_kill.vsvg_c",
)

# Panorama draws the damage indicator from CSS gradients, not an image asset.
# Keep the official layouts and styles as source text for the Unity UI port.
PANEL_SOURCE_ROOTS = (
    "panorama/layout/hud/huddamageindicator.vxml_c",
    "panorama/styles/hud/huddamageindicator.vcss_c",
    "panorama/layout/hud/huddeathpanel.vxml_c",
    "panorama/styles/hud/huddeathpanel.vcss_c",
    "panorama/scripts/hud/huddeathpanel.vts_c",
)

PANEL_TEXTURE_ROOTS = (
    "panorama/images/backgrounds/bluedots_large_png.vtex_c",
    "panorama/images/hud/deathpanel/logo_png.vtex_c",
)

PHYS_ROOTS = (
    "agents/models/ctm_sas/ctm_sas.vmdl_c",
    "agents/models/tm_leet/tm_leet_varianta.vmdl_c",
)

EVENT_NAME = re.compile(r"^\t(Player\.[A-Za-z0-9_.]+) =\s*$")
PROPERTY = re.compile(r"^\t\t([A-Za-z0-9_]+) =\s*(.*)$")
EXTERNAL_REF = re.compile(r"^\s+[A-Fa-f0-9]{16}\s+([^\s]+)")
COMPILED_EXTS = {".vpcf_c", ".vmat_c", ".vtex_c"}


def run_cli(cli: Path, vpk: Path, gameinfo: Path, *args: str) -> str:
    result = subprocess.run(
        [str(cli), "-i", str(vpk), *args, "--game", str(gameinfo)],
        cwd=ROOT, capture_output=True, text=True, errors="replace",
    )
    if result.returncode:
        raise RuntimeError(f"Source2Viewer failed ({result.returncode}): "
                           f"{' '.join(args)}\n{(result.stdout + result.stderr)[-1500:]}")
    return result.stdout


def archive_paths(cli: Path, vpk: Path, gameinfo: Path) -> set[str]:
    listing = run_cli(cli, vpk, gameinfo, "-l")
    return {line.split(" ", 1)[0] for line in listing.splitlines()
            if " CRC:" in line}


def compiled_path(reference: str) -> str:
    """Convert an RERL path to a pak01 compiled path without guessing a name."""
    return reference if reference.endswith("_c") else reference + "_c"


def source_refs(cli: Path, vpk: Path, gameinfo: Path, path: str) -> list[str]:
    report = run_cli(cli, vpk, gameinfo, "-f", path, "-a")
    refs = []
    in_refs = False
    for line in report.splitlines():
        if line.startswith("--- Resource External Refs:"):
            in_refs = True
        elif in_refs and line.startswith("--- Resource Blocks:"):
            break
        elif in_refs:
            match = EXTERNAL_REF.match(line)
            if match:
                refs.append(compiled_path(match.group(1)))
    return sorted(set(refs))


def decode_value(value: str):
    value = re.sub(r"\btrue\b", "True", value)
    value = re.sub(r"\bfalse\b", "False", value)
    value = re.sub(r"\bnull\b", "None", value)
    try:
        return ast.literal_eval(value)
    except (SyntaxError, ValueError):
        return value.strip()


def event_properties(block: str) -> dict:
    lines = block.splitlines()
    properties = {}
    i = 0
    while i < len(lines):
        match = PROPERTY.match(lines[i])
        i += 1
        if not match:
            continue
        key, value = match.groups()
        if not value and i < len(lines):
            value = lines[i].strip()
            i += 1
        if value.startswith("["):
            depth = value.count("[") - value.count("]")
            while depth > 0 and i < len(lines):
                next_line = lines[i].strip()
                value += "\n" + next_line
                depth += next_line.count("[") - next_line.count("]")
                i += 1
        properties[key] = decode_value(value)
    return properties


def event_blocks(source: str):
    lines = source.splitlines(keepends=True)
    i = 0
    while i < len(lines):
        match = EVENT_NAME.match(lines[i].rstrip("\r\n"))
        if not match:
            i += 1
            continue
        name, first = match.group(1), i
        depth = 0
        saw_brace = False
        i += 1
        while i < len(lines):
            depth += lines[i].count("{") - lines[i].count("}")
            saw_brace |= "{" in lines[i]
            i += 1
            if saw_brace and depth == 0:
                break
        yield name, "".join(lines[first:i])


def as_sound_list(value) -> list[str]:
    if not isinstance(value, list):
        return []
    return [item for item in value if isinstance(item, str) and item]


def event_role(name: str) -> str:
    if ".AttackerFeedback" in name:
        return "attacker"
    if ".Victim" in name:
        return "victim"
    if ".Onlooker" in name:
        return "onlooker"
    if ".Spectator" in name:
        return "spectator"
    return "world"


def sound_events(source: str, available: set[str]) -> tuple[list[dict], set[str]]:
    events = []
    sounds = set()
    for name, raw in event_blocks(source):
        if not re.match(r"^Player\.(Damage|Death)(Body|HeadShot)", name):
            continue
        if ".Knife." in name:
            continue
        props = event_properties(raw)
        references = []
        for key, value in props.items():
            if key.startswith("vsnd_files_track_"):
                references.extend(as_sound_list(value))
        source_paths = []
        clip_paths = []
        for reference in dict.fromkeys(references):
            compiled = compiled_path(reference)
            if compiled not in available:
                raise FileNotFoundError(f"Missing sound-event dependency: {compiled}")
            source_paths.append(compiled)
            clip_paths.append("HitFeedback/" + reference.removesuffix(".vsnd"))
            sounds.add(compiled)
        volume = float(props.get("volume", 1.0))
        pitch = float(props.get("pitch", 1.0))
        volume_min = volume + float(props.get("volume_random_min", 0.0))
        volume_max = volume + float(props.get("volume_random_max", 0.0))
        pitch_min = pitch + float(props.get("pitch_random_min", 0.0))
        pitch_max = pitch + float(props.get("pitch_random_max", 0.0))
        role = event_role(name)
        curve = props.get("distance_volume_mapping_curve", [])
        source_max = curve[-1][0] if isinstance(curve, list) and curve else None
        distance_curve = [
            {"distanceMeters": round(point[0] * 0.0254, 6),
             "volume": point[1]}
            for point in curve if isinstance(point, list) and len(point) >= 2
            and isinstance(point[0], (int, float))
            and isinstance(point[1], (int, float))
        ] if isinstance(curve, list) else []
        children = []
        for key, value in props.items():
            if key.startswith("soundevent_"):
                children.extend(as_sound_list(value))
        events.append({
            "name": name,
            "role": role,
            "clips": clip_paths,
            "sourcePaths": source_paths,
            "volumeMin": volume_min,
            "volumeMax": volume_max,
            "pitchMin": pitch_min,
            "pitchMax": pitch_max,
            "delay": float(props.get("delay", 0.0)),
            "blockDuration": float(props.get("block_duration", 0.0)),
            "instanceLimit": int(props["instance_limit"])
            if "instance_limit" in props else None,
            "blockDistanceMeters": round(props["block_distance"] * 0.0254, 6)
            if isinstance(props.get("block_distance"), (int, float)) else None,
            "blockOtherEventPrefix": props.get("block_other_name")
            if props.get("block_other") else None,
            "blockOtherDuration": float(props.get("block_other_duration", 0.0))
            if props.get("block_other") else None,
            "blockOtherDistanceMeters": round(props["block_other_distance"] * 0.0254, 6)
            if props.get("block_other") and isinstance(props.get("block_other_distance"),
                                                       (int, float)) else None,
            # This adapter decision follows the event's named listener role.
            "spatial": role in ("onlooker", "spectator", "world"),
            "maxDistance": round(source_max * 0.0254, 6)
            if isinstance(source_max, (int, float)) else None,
            "sourceMaxDistance": source_max,
            "distanceCurve": distance_curve,
            "childEvents": list(dict.fromkeys(children)),
            "parameters": props,
            "rawDefinition": raw,
        })
    if not events:
        raise RuntimeError("No ballistic Player sound events were parsed")
    return events, sounds


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write_visual_manifest(runtime_root: Path, source_root: Path) -> Path:
    """Expose representative official images without mistaking variants for frames."""
    images = {
        "bodyTexture": "HitFeedback/materials/particle/fluids/blood/blood_spray_top_seq0_0",
        "bodySmokeTexture": "HitFeedback/materials/particle/smoke/static/static_smoke_seq1",
        "headTexture": "HitFeedback/materials/particle/headshot/headshot_seq5",
        "helmetTexture": "HitFeedback/materials/particle/sparks/sparks_seq0",
        "bloodDecalTexture": "HitFeedback/materials/decals/blood/blood_decals_15_color.15_tga_cf2de627",
    }
    for key, resource in images.items():
        image = ROOT / "UnityProject/Assets/Resources" / (resource + ".png")
        if not image.is_file():
            raise FileNotFoundError(f"{key}: {image}")

    def source_text(relative: str) -> str:
        path = source_root / (relative + ".txt")
        return path.read_text(encoding="utf-8-sig")

    body_mks = source_text("materials/particle/fluids/blood/blood_spray_top.mks")
    smoke_mks = source_text("materials/particle/smoke/static/static_smoke.mks")
    head_mks = source_text("materials/particle/headshot/headshot.mks")
    helmet_mks = source_text("materials/particle/sparks/sparks.mks")

    def sequence_count(mks: str) -> int:
        return len(re.findall(r"^sequence \d+$", mks, re.M))

    def frame_count(mks: str, sequence: int) -> int:
        match = re.search(rf"^sequence {sequence}\n(.*?)(?=^sequence \d+|\Z)",
                          mks.replace("\r\n", "\n"), re.M | re.S)
        if not match:
            raise ValueError(f"Missing sequence {sequence} in MKS")
        return len(re.findall(r"^frame ", match.group(1), re.M))

    def source_number(text: str, field: str) -> float:
        match = re.search(rf"\b{re.escape(field)} = ([\d.]+)", text)
        if not match:
            raise ValueError(f"Missing {field} in particle definition")
        return float(match.group(1))

    def field_one_range(text: str) -> tuple[float, float]:
        """Read the random life-duration initializer (particle field 1)."""
        for match in re.finditer(r"m_nOutputField = 1\b", text):
            start = text.rfind('_class = "C_INIT_InitFloat"', 0, match.start())
            if start < 0 or "\n\t\t}," in text[start:match.start()]:
                continue
            initializer = text[start:match.start()]
            minimum = re.search(r"m_flRandomMin = ([\d.]+)", initializer)
            maximum = re.search(r"m_flRandomMax = ([\d.]+)", initializer)
            if minimum and maximum:
                return float(minimum.group(1)), float(maximum.group(1))
        raise ValueError("Missing random lifetime initializer for field 1")

    def literal_emitter_count(text: str) -> int:
        match = re.search(r'm_nParticlesToEmit\s*=\s*\{\s*'
                          r'm_nType = "PF_TYPE_LITERAL"\s*'
                          r'm_flLiteralValue = ([\d.]+)', text)
        if not match:
            raise ValueError("No literal instantaneous-emitter count")
        return int(float(match.group(1)))

    body = source_text("particles/blood_impact/blood_impact_low.vpcf")
    body_leaf = source_text("particles/blood_impact/blood_impact_low_forw_spray.vpcf")
    head = source_text("particles/blood_impact/blood_impact_headshot.vpcf")
    helmet = source_text("particles/impact_fx/impact_helmet_headshot.vpcf")
    body_lifetime_min, body_lifetime_max = field_one_range(body_leaf)
    smoke_sequence_start = int(source_number(body_leaf, "m_nSequenceMin"))
    smoke_sequence_end = int(source_number(body_leaf, "m_nSequenceMax"))
    if sequence_count(smoke_mks) <= smoke_sequence_end:
        raise ValueError("Blood smoke sequence range exceeds imported frames")
    head_lifetime_min, head_lifetime_max = field_one_range(head)
    helmet_lifetime_min, helmet_lifetime_max = field_one_range(helmet)
    head_sequence_start = int(source_number(head, "m_nSequenceMin"))
    head_sequence_end = int(source_number(head, "m_nSequenceMax"))
    helmet_sequence_start = 0  # m_nSequenceMin is omitted (default 0) in root VPCF.
    helmet_sequence_end = int(source_number(helmet, "m_nSequenceMax"))
    data = {
        **images,
        "bodySource": "particles/blood_impact/blood_impact_low.vpcf_c",
        "headSource": "particles/blood_impact/blood_impact_headshot.vpcf_c",
        "helmetSource": "particles/impact_fx/impact_helmet_headshot.vpcf_c",
        "bloodDecalSource": "materials/decals/blood/blood_decals_spray_med.vmat_c",
        "bloodDecalParticleSource": "particles/blood_impact/blood_impact_med_ground_decal.vpcf_c",
        "bodyTextureSource": "materials/particle/fluids/blood/blood_spray_top.vtex_c",
        "bodySmokeTextureSource": "materials/particle/smoke/static/static_smoke.vtex_c",
        "headTextureSource": "materials/particle/headshot/headshot.vtex_c",
        "helmetTextureSource": "materials/particle/sparks/sparks.vtex_c",
        "bloodDecalTextureSource": "materials/decals/blood/blood_decals_15_color.15_tga_cf2de627.vtex_c",
        "bodyFrameCount": frame_count(body_mks, 0),
        "headFrameCount": frame_count(head_mks, 5),
        "helmetFrameCount": frame_count(helmet_mks, 0),
        "bodyVariantCount": sequence_count(body_mks),
        "bodySmokeVariantCount": smoke_sequence_end - smoke_sequence_start + 1,
        "headVariantStart": head_sequence_start,
        "headVariantCount": head_sequence_end - head_sequence_start + 1,
        "headAvailableVariantCount": sequence_count(head_mks),
        "helmetVariantStart": helmet_sequence_start,
        "helmetVariantCount": helmet_sequence_end - helmet_sequence_start + 1,
        "helmetAvailableVariantCount": sequence_count(helmet_mks),
        "bodyLifetimeMin": body_lifetime_min,
        "bodyLifetimeMax": body_lifetime_max,
        "headLifetimeMin": head_lifetime_min,
        "headLifetimeMax": head_lifetime_max,
        "helmetLifetimeMin": helmet_lifetime_min,
        "helmetLifetimeMax": helmet_lifetime_max,
        "headParticleCount": literal_emitter_count(head),
        "helmetParticleCount": literal_emitter_count(helmet),
        "bodySpawnRadiusSourceUnits": source_number(body_leaf, "m_fRadiusMax"),
        "headSpawnRadiusSourceUnits": source_number(head, "m_fRadiusMax"),
        "helmetRadiusSourceUnits": source_number(helmet, "m_flConstantRadius"),
        "sourceParameters": {
            "bodyRootMaxParticles": int(source_number(body, "m_nMaxParticles")),
            "bodySprayMaxParticles": int(source_number(body_leaf, "m_nMaxParticles")),
            "bodySpraySpawnRadiusMaxSourceUnits": source_number(body_leaf, "m_fRadiusMax"),
            "bodySprayLifetimeMinSeconds": body_lifetime_min,
            "bodySprayLifetimeMaxSeconds": body_lifetime_max,
            "headRootMaxParticles": int(source_number(head, "m_nMaxParticles")),
            "headSpawnRadiusMaxSourceUnits": source_number(head, "m_fRadiusMax"),
            "headRootLifetimeMinSeconds": head_lifetime_min,
            "headRootLifetimeMaxSeconds": head_lifetime_max,
            "helmetRootMaxParticles": int(source_number(helmet, "m_nMaxParticles")),
            "helmetConstantRadiusSourceUnits": source_number(helmet, "m_flConstantRadius"),
            "helmetMaxDrawDistanceSourceUnits": source_number(helmet, "m_flMaxDrawDistance"),
            "helmetRootLifetimeMinSeconds": helmet_lifetime_min,
            "helmetRootLifetimeMaxSeconds": helmet_lifetime_max,
        },
        "notes": [
            "MKS defines body sequences 0-2 as 16-frame animations.",
            "The mapped body spray child declares sequence min=1 and max=3; seq0_0 is a representative exported animation, not an exact sequence selection.",
            "The body spray child also draws static_smoke sequences 1-3 with its own red lookup and half-radius renderer.",
            "The helmet headshot graph includes a blood_impact_friendly_flash child; Unity uses the available red static-smoke sprite for its brief flash because the child flame texture is absent from this archive.",
            "MKS defines headshot sequences 0-10 as one-frame variants; the root VPCF selects 5-9.",
            "MKS defines sparks sequences 0-8 as one-frame variants; the helmet root selects 0-1 and child VPCFs may select other variants.",
            "Body spray particle count varies with particle detail level (LOD 1, 2, 3, 3); the root max-particle value is a cap, not an emission count.",
            "The body and head m_fRadiusMax values describe spawn radius, not rendered sprite size.",
            "Source 2 particle definitions are retained under Assets/CS2Source/HitFeedback; Unity does not load VPCF directly.",
        ],
    }
    target = runtime_root / "visuals.json"
    target.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    return target


def copy_exports(stage: Path, source_path: str, source_root: Path,
                 runtime_root: Path) -> list[str]:
    base = Path(source_path.removesuffix("_c"))
    source_dir = stage / base.parent
    prefix = base.stem
    # VTEX may yield an mks/vtex descriptor and multiple sequence PNGs.
    candidates = sorted(source_dir.glob(prefix + ".*"))
    candidates += sorted(source_dir.glob(prefix + "_seq*.png"))
    outputs = []
    for item in dict.fromkeys(candidates):
        if not item.is_file():
            continue
        if item.suffix.lower() in (".png", ".wav"):
            destination = runtime_root / item.relative_to(stage)
        else:
            destination = source_root / item.relative_to(stage)
            destination = destination.with_name(destination.name + ".txt")
        destination.parent.mkdir(parents=True, exist_ok=True)
        destination.write_bytes(item.read_bytes())
        outputs.append(destination.relative_to(ROOT).as_posix())
    if not outputs:
        raise RuntimeError(f"No decompiled outputs for {source_path}")
    return outputs


def export_resource(cli: Path, vpk: Path, gameinfo: Path, stage: Path,
                    source_path: str, source_root: Path, runtime_root: Path) -> list[str]:
    run_cli(cli, vpk, gameinfo, "-f", source_path, "-o", str(stage), "-d")
    return copy_exports(stage, source_path, source_root, runtime_root)


def export_hud(cli: Path, vpk: Path, gameinfo: Path, stage: Path,
               path: str, source_root: Path, runtime_root: Path) -> list[str]:
    run_cli(cli, vpk, gameinfo, "-f", path, "-o", str(stage), "-d")
    svg = stage / path.removesuffix("_c").replace(".vsvg", ".svg")
    if not svg.is_file():
        raise RuntimeError(f"No SVG output for {path}")
    source_target = source_root / svg.relative_to(stage)
    source_target = source_target.with_name(source_target.name + ".txt")
    source_target.parent.mkdir(parents=True, exist_ok=True)
    source_target.write_bytes(svg.read_bytes())

    sys.path.insert(0, str(ROOT / ".local/hud-python"))
    import resvg_py  # type: ignore[import-not-found]

    png = runtime_root / svg.relative_to(stage).with_suffix(".png")
    png.parent.mkdir(parents=True, exist_ok=True)
    contents = svg.read_text(encoding="utf-8-sig")
    dimensions = re.search(
        r'<svg\b[^>]*width="([\d.]+)(?:px)?"[^>]*height="([\d.]+)(?:px)?"',
        contents, re.S,
    )
    if not dimensions:
        raise RuntimeError(f"Could not read SVG dimensions for {path}")
    width, height = (float(item) for item in dimensions.groups())
    scale = 256.0 / max(width, height)
    png.write_bytes(resvg_py.svg_to_bytes(
        svg_path=str(svg), width=max(1, round(width * scale)),
        height=max(1, round(height * scale)),
    ))
    return [source_target.relative_to(ROOT).as_posix(),
            png.relative_to(ROOT).as_posix()]


def export_phys(cli: Path, vpk: Path, gameinfo: Path,
                path: str, source_root: Path) -> str:
    report = run_cli(cli, vpk, gameinfo, "-f", path, "-b", "PHYS")
    marker = '--- Data for block "PHYS" ---'
    if marker not in report:
        raise RuntimeError(f"No PHYS block for {path}")
    target = source_root / (path.removesuffix("_c") + ".PHYS.txt")
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(report.partition(marker)[2].strip() + "\n", encoding="utf-8")
    return target.relative_to(ROOT).as_posix()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path,
                        default=ROOT / ".local/Source2Viewer/Source2Viewer-CLI.exe")
    parser.add_argument("--game", type=Path, default=DEFAULT_GAME)
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    parser.add_argument("--source-output", type=Path, default=DEFAULT_SOURCE_OUTPUT)
    parser.add_argument("--events-only", action="store_true",
                        help="Refresh runtime JSON from the archive and existing exports")
    args = parser.parse_args()
    cli, game = args.cli.resolve(), args.game.resolve()
    vpk, gameinfo = game / "pak01_dir.vpk", game / "gameinfo.gi"
    runtime_root, source_root = args.output.resolve(), args.source_output.resolve()
    for item in (cli, vpk, gameinfo):
        if not item.is_file():
            raise FileNotFoundError(item)

    available = archive_paths(cli, vpk, gameinfo)
    roots = [*PARTICLE_ROOTS, *MATERIAL_ROOTS, *HUD_ROOTS,
             *PANEL_SOURCE_ROOTS, *PANEL_TEXTURE_ROOTS,
             *PHYS_ROOTS, SOUND_EVENT]
    missing_roots = [p for p in roots if p not in available]
    if missing_roots:
        raise FileNotFoundError(f"Root resources absent from VPK: {missing_roots}")

    with tempfile.TemporaryDirectory(prefix="cs2-hit-feedback-") as stage_name:
        stage = Path(stage_name)
        run_cli(cli, vpk, gameinfo, "-f", SOUND_EVENT, "-o", str(stage), "-d")
        events_file = stage / "soundevents/game_sounds_player.vsndevts"
        events, sounds = sound_events(events_file.read_text(encoding="utf-8-sig"),
                                      available)
        event_target = runtime_root / "soundevents/game_sounds_player.json"
        event_target.parent.mkdir(parents=True, exist_ok=True)
        event_target.write_text(json.dumps({"events": events}, indent=2) + "\n",
                                encoding="utf-8")
        if args.events_only:
            write_visual_manifest(runtime_root, source_root)
            print(f"Refreshed {len(events)} sound events and visuals.json")
            return

        queue = deque([*PARTICLE_ROOTS, *MATERIAL_ROOTS])
        seen = set()
        readable = set()
        refs_by_path = {}
        missing_dependencies = set()
        while queue:
            path = queue.popleft()
            if path in seen:
                continue
            seen.add(path)
            try:
                refs = source_refs(cli, vpk, gameinfo, path)
            except RuntimeError:
                # The directory can name an archive chunk that was not
                # downloaded into this partial local install.
                missing_dependencies.add(path)
                print(f"UNAVAILABLE {path}", file=sys.stderr)
                continue
            readable.add(path)
            refs_by_path[path] = refs
            for ref in refs:
                if ref not in available:
                    missing_dependencies.add(ref)
                elif Path(ref).suffix in COMPILED_EXTS and ref not in seen:
                    queue.append(ref)

        export_paths = sorted(readable | sounds | {SOUND_EVENT})
        manifest_entries = []
        exported = set()
        for n, path in enumerate(export_paths, 1):
            try:
                outputs = export_resource(cli, vpk, gameinfo, stage, path,
                                          source_root, runtime_root)
            except RuntimeError:
                missing_dependencies.add(path)
                print(f"UNAVAILABLE {path}", file=sys.stderr)
                continue
            exported.add(path)
            manifest_entries.append({
                "source": path,
                "dependencies": refs_by_path.get(path, []),
                "outputs": [{"path": output,
                             "sha256": digest(ROOT / output)} for output in outputs],
            })
            print(f"[{n}/{len(export_paths)}] {path}")

        # A partial archive must never advertise nonexistent clips to Unity.
        for event in events:
            present = [(source, clip) for source, clip in
                       zip(event["sourcePaths"], event["clips"])
                       if source in exported]
            event["sourcePaths"] = [source for source, _ in present]
            event["clips"] = [clip for _, clip in present]
        event_target.write_text(json.dumps({"events": events}, indent=2) + "\n",
                                encoding="utf-8")

        for path in HUD_ROOTS:
            outputs = export_hud(cli, vpk, gameinfo, stage, path,
                                 source_root, runtime_root)
            manifest_entries.append({
                "source": path, "dependencies": [],
                "outputs": [{"path": output,
                             "sha256": digest(ROOT / output)} for output in outputs],
            })
            print(f"HUD {path}")

        for path in (*PANEL_SOURCE_ROOTS, *PANEL_TEXTURE_ROOTS):
            outputs = export_resource(cli, vpk, gameinfo, stage, path,
                                      source_root, runtime_root)
            manifest_entries.append({
                "source": path, "dependencies": [],
                "outputs": [{"path": output,
                             "sha256": digest(ROOT / output)} for output in outputs],
            })
            print(f"PANEL {path}")

        for path in PHYS_ROOTS:
            output = export_phys(cli, vpk, gameinfo, path, source_root)
            manifest_entries.append({
                "source": path, "sourceBlock": "PHYS", "dependencies": [],
                "outputs": [{"path": output, "sha256": digest(ROOT / output)}],
            })
            print(f"PHYS {path}")

    write_visual_manifest(runtime_root, source_root)

    manifest = {
        "archive": str(vpk),
        "soundEventSource": SOUND_EVENT,
        "runtimeSoundEvents": event_target.relative_to(ROOT).as_posix(),
        "particleRoots": list(PARTICLE_ROOTS),
        "materialRoots": list(MATERIAL_ROOTS),
        "hudRoots": list(HUD_ROOTS),
        "panelSourceRoots": list(PANEL_SOURCE_ROOTS),
        "panelTextureRoots": list(PANEL_TEXTURE_ROOTS),
        "physicsRoots": list(PHYS_ROOTS),
        "missingDependencies": sorted(missing_dependencies),
        "files": sorted(manifest_entries, key=lambda entry: entry["source"]),
    }
    manifest_target = source_root / "source-manifest.json"
    manifest_target.parent.mkdir(parents=True, exist_ok=True)
    manifest_target.write_text(json.dumps(manifest, indent=2) + "\n",
                               encoding="utf-8")
    print(f"Exported {len(manifest_entries)} resources and "
          f"{len(events)} sound events; unresolved references: "
          f"{len(missing_dependencies)}")


if __name__ == "__main__":
    main()
