"""Export the local CS2 depot's firing sounds to Unity-compatible WAV files.

The paths below are compiled Source 2 sound resources. Source2Viewer-CLI
decompiles each resource to a WAV; it also emits a text .vsnd file, which is
not copied to Unity. The JSON manifest records every copied source and hash.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import subprocess
import tempfile
from pathlib import Path


PROJECT_ROOT = Path(__file__).resolve().parents[1]
SOUNDS = {
    # Catalog firearms. Keep destination basenames aligned with
    # Cs2ShotEffects.GetGunshotClip's Sounds/Shots/{weaponId} lookup.
    "Shots/weapon_ak47": "sounds/weapons/ak47/ak47_01.vsnd_c",
    "Shots/weapon_galilar": "sounds/weapons/galilar/galil_01.vsnd_c",
    "Shots/weapon_sg556": "sounds/weapons/sg556/sg556_01.vsnd_c",
    "Shots/weapon_ssg08": "sounds/weapons/ssg08/ssg08_01.vsnd_c",
    "Shots/weapon_awp": "sounds/weapons/awp/awp_01.vsnd_c",
    "Shots/weapon_famas": "sounds/weapons/famas/famas_01.vsnd_c",
    "Shots/weapon_aug": "sounds/weapons/aug/aug_01.vsnd_c",
    "Shots/weapon_m4a1": "sounds/weapons/m4a1/m4a1_01.vsnd_c",
    "Shots/weapon_m4a1_silencer": "sounds/weapons/m4a1/m4a1_silencer_01.vsnd_c",
    "Shots/weapon_mac10": "sounds/weapons/mac10/mac10_01.vsnd_c",
    "Shots/weapon_mp7": "sounds/weapons/mp7/mp7_01.vsnd_c",
    "Shots/weapon_ump45": "sounds/weapons/ump45/ump45_02.vsnd_c",
    "Shots/weapon_p90": "sounds/weapons/p90/p90_01.vsnd_c",
    "Shots/weapon_mp9": "sounds/weapons/mp9/mp9_01.vsnd_c",
    "Shots/weapon_sawedoff": "sounds/weapons/sawedoff/sawedoff-1.vsnd_c",
    "Shots/weapon_mag7": "sounds/weapons/mag7/mag7_01.vsnd_c",
    "Shots/weapon_glock": "sounds/weapons/glock18/glock_01.vsnd_c",
    "Shots/weapon_usp_silencer": "sounds/weapons/usp/usp_01.vsnd_c",
    "Shots/weapon_elite": "sounds/weapons/elite/elites_01.vsnd_c",
    "Shots/weapon_p250": "sounds/weapons/p250/p250_01.vsnd_c",
    "Shots/weapon_tec9": "sounds/weapons/tec9/tec9_02.vsnd_c",
    "Shots/weapon_fiveseven": "sounds/weapons/fiveseven/fiveseven_01.vsnd_c",
    "Shots/weapon_deagle": "sounds/weapons/deagle/deagle_01.vsnd_c",
    "Shots/weapon_bizon": "sounds/weapons/bizon/bizon_01.vsnd_c",
    "Shots/weapon_cz75a": "sounds/weapons/cz75a/cz75_01.vsnd_c",
    "Shots/weapon_g3sg1": "sounds/weapons/g3sg1/g3sg1_01.vsnd_c",
    "Shots/weapon_hkp2000": "sounds/weapons/hkp2000/hkp2000_01.vsnd_c",
    "Shots/weapon_m249": "sounds/weapons/m249/m249_01.vsnd_c",
    "Shots/weapon_mp5sd": "sounds/weapons/mp5/mp5_01.vsnd_c",
    "Shots/weapon_negev": "sounds/weapons/negev/negev_01.vsnd_c",
    "Shots/weapon_nova": "sounds/weapons/nova/nova-1.vsnd_c",
    "Shots/weapon_revolver": "sounds/weapons/revolver/revolver-1_01.vsnd_c",
    "Shots/weapon_scar20": "sounds/weapons/scar20/scar20_01.vsnd_c",
    "Shots/weapon_xm1014": "sounds/weapons/xm1014/xm1014-1.vsnd_c",
    "Shots/weapon_taser": "sounds/weapons/taser/taser_shoot.vsnd_c",
    # Rotated variants for frequent weapons. The suffix is a Unity Resources
    # filename suffix, independent of Valve's own numbering convention.
    "Shots/weapon_ak47_2": "sounds/weapons/ak47/ak47_02.vsnd_c",
    "Shots/weapon_ak47_3": "sounds/weapons/ak47/ak47_03.vsnd_c",
    "Shots/weapon_galilar_2": "sounds/weapons/galilar/galil_02.vsnd_c",
    "Shots/weapon_m4a1_2": "sounds/weapons/m4a1/m4a1_02.vsnd_c",
    "Shots/weapon_m4a1_3": "sounds/weapons/m4a1/m4a1_03.vsnd_c",
    "Shots/weapon_glock_2": "sounds/weapons/glock18/glock_02.vsnd_c",
    "Shots/weapon_deagle_2": "sounds/weapons/deagle/deagle_02.vsnd_c",
    "Shots/weapon_bizon_2": "sounds/weapons/bizon/bizon_02.vsnd_c",
    "Shots/weapon_cz75a_2": "sounds/weapons/cz75a/cz75_02.vsnd_c",
    "Shots/weapon_cz75a_3": "sounds/weapons/cz75a/cz75_03.vsnd_c",
    "Shots/weapon_g3sg1_2": "sounds/weapons/g3sg1/g3sg1_02.vsnd_c",
    "Shots/weapon_g3sg1_3": "sounds/weapons/g3sg1/g3sg1_03.vsnd_c",
    "Shots/weapon_hkp2000_2": "sounds/weapons/hkp2000/hkp2000_02.vsnd_c",
    "Shots/weapon_hkp2000_3": "sounds/weapons/hkp2000/hkp2000_03.vsnd_c",
    "Shots/weapon_m249_2": "sounds/weapons/m249/m249_02.vsnd_c",
    "Shots/weapon_m249_3": "sounds/weapons/m249/m249_03.vsnd_c",
    "Shots/weapon_negev_2": "sounds/weapons/negev/negev_02.vsnd_c",
    "Shots/weapon_scar20_2": "sounds/weapons/scar20/scar20_02.vsnd_c",
    "Shots/weapon_scar20_3": "sounds/weapons/scar20/scar20_03.vsnd_c",
    # Presentation's Sounds/Impacts/{material} lookup.
    "Impacts/concrete": "sounds/physics/concrete/concrete_impact_bullet1.vsnd_c",
    "Impacts/metal": "sounds/physics/metal/metal_solid_impact_bullet1.vsnd_c",
    "Impacts/wood": "sounds/physics/wood/wood_solid_impact_bullet1.vsnd_c",
    "Impacts/dirt": "sounds/physics/surfaces/dirt_impact_bullet_01.vsnd_c",
    "Impacts/glass": "sounds/physics/glass/glass_impact_bullet1.vsnd_c",
    "Impacts/water": "sounds/physics/surfaces/underwater_impact_bullet1.vsnd_c",
    "Impacts/flesh": "sounds/physics/flesh/flesh_impact_bullet1.vsnd_c",
    "Impacts/armor": "sounds/player/kevlar_01.vsnd_c",
    "Impacts/casing": "sounds/weapons/fx/tink/bullet_casing_01.vsnd_c",
    "Impacts/nearmiss": "sounds/weapons/fx/nearmiss/bulletby_supersonic_crack_01.vsnd_c",
    "Impacts/concrete_2": "sounds/physics/concrete/concrete_impact_bullet2.vsnd_c",
    "Impacts/concrete_3": "sounds/physics/concrete/concrete_impact_bullet3.vsnd_c",
    "Impacts/metal_2": "sounds/physics/metal/metal_solid_impact_bullet2.vsnd_c",
    "Impacts/wood_2": "sounds/physics/wood/wood_solid_impact_bullet2.vsnd_c",
    "Impacts/dirt_2": "sounds/physics/surfaces/dirt_impact_bullet_02.vsnd_c",
    "Impacts/glass_2": "sounds/physics/glass/glass_impact_bullet2.vsnd_c",
    "Impacts/flesh_2": "sounds/physics/flesh/flesh_impact_bullet2.vsnd_c",
    "Impacts/casing_2": "sounds/weapons/fx/tink/bullet_casing_02.vsnd_c",
    "Impacts/nearmiss_2": "sounds/weapons/fx/nearmiss/bulletby_supersonic_crack_02.vsnd_c",
}


def export(cli: Path, vpk: Path, gameinfo: Path, target: Path) -> None:
    if not cli.is_file() or not vpk.is_file() or not gameinfo.is_file():
        raise SystemExit(f"Missing Source2Viewer or CS2 depot: {cli}, {vpk}, {gameinfo}")

    entries = []
    with tempfile.TemporaryDirectory(prefix="cs2-shot-audio-") as stage_name:
        stage = Path(stage_name)
        for destination, source in SOUNDS.items():
            exported = stage.joinpath(*source.removesuffix(".vsnd_c").split("/"))
            exported = exported.with_suffix(".wav")
            result = subprocess.run(
                [str(cli), "-i", str(vpk), "-f", source, "-o", str(stage),
                 "-d", "--game", str(gameinfo)],
                capture_output=True, text=True,
            )
            if result.returncode or not exported.is_file():
                detail = (result.stdout + result.stderr).strip()
                raise RuntimeError(f"Could not export {source}: {detail[-1200:]}")

            wav = target / f"{destination}.wav"
            wav.parent.mkdir(parents=True, exist_ok=True)
            wav.write_bytes(exported.read_bytes())
            entries.append({
                "source": source,
                "unityPath": f"Assets/Resources/Sounds/{destination}.wav",
                "sha256": hashlib.sha256(wav.read_bytes()).hexdigest(),
            })
            print(f"{source} -> {wav.name}")

    (target / "source-manifest.json").write_text(
        json.dumps({"archive": str(vpk), "files": entries}, indent=2) + "\n",
        encoding="utf-8",
    )
    print(f"Exported {len(entries)} CS2 audio files to {target}")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path,
                        default=PROJECT_ROOT / ".local/Source2Viewer/Source2Viewer-CLI.exe")
    parser.add_argument("--cs2-install", type=Path,
                        default=PROJECT_ROOT / ".local/dust2-complete")
    parser.add_argument("--output", type=Path,
                        default=PROJECT_ROOT / "UnityProject/Assets/Resources/Sounds")
    args = parser.parse_args()
    game = args.cs2_install / "game/csgo"
    export(args.cli.resolve(), (game / "pak01_dir.vpk").resolve(),
           (game / "gameinfo.gi").resolve(), args.output.resolve())


if __name__ == "__main__":
    main()
