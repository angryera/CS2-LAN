"""Build a checked, source-path catalog for CS2 third-person agent clips.

Every generated path must occur in the local official VPK index. The catalog is
the single input to Export-CS2BotAgents.ps1 and Prepare-CS2BotAgents.py.
"""

from __future__ import annotations

import argparse
import json
import re
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
INDEX = ROOT / ".local/pak01-index.txt"
CATALOG = ROOT / "Tools/CS2BotAnimationCatalog.json"
WORLD = "animation/anims/world"
DIRECTIONS = ("n", "ne", "e", "se", "s", "sw", "w", "nw")
AIR_DIRECTIONS = ("n", "e", "s", "w", "stand")


def build() -> dict:
    clips: list[dict] = []
    names: set[str] = set()

    def add(name: str, source: str, purpose: str, family: str,
            layer: str = "base", loop: bool = False,
            alias_of: str | None = None, note: str = "") -> None:
        if name in names:
            raise ValueError(f"Duplicate imported name: {name}")
        names.add(name)
        entry = dict(name=name, source=source, purpose=purpose, family=family,
                     layer=layer, loop=loop)
        if alias_of:
            entry["aliasOf"] = alias_of
        if note:
            entry["note"] = note
        clips.append(entry)

    for family in ("rifle", "pistol"):
        base = f"{WORLD}/{family}/_default_{family}"
        add(f"idle_{family}", f"{base}/idle_{family}.vnmclip_c",
            "standing locomotion idle", family, loop=True)
        add(f"idle_crouch_{family}",
            f"{base}/idle_crouch_{family}.vnmclip_c",
            "crouched locomotion idle", family, loop=True)
        for gait, purpose in (("walk", "walking"), ("run", "running"),
                              ("crouch", "crouch moving")):
            for direction in DIRECTIONS:
                name = f"{gait}_{direction}_{family}"
                add(name, f"{base}/{name}.vnmclip_c",
                    f"{purpose} {direction}", family, loop=True)
        for stance in ("", "crouch_"):
            for phase in ("jump", "inair"):
                for direction in AIR_DIRECTIONS:
                    name = f"{phase}_{stance}{direction}_{family}"
                    add(name, f"{base}/{name}.vnmclip_c",
                        f"{stance or 'standing '}{phase} {direction}", family,
                        loop=phase == "inair")
        for stance in ("", "crouch_"):
            for side in ("left", "right"):
                for angle in ("45", "loop_90", "loop_180"):
                    name = f"turn_{side}_{angle}_{stance}{family}"
                    add(name, f"{base}/{name}.vnmclip_c",
                        f"{stance or 'standing '}turn {side} {angle}", family,
                        loop=angle.startswith("loop_"))

    # Graph references use original additive jump accents. Keep these as delta
    # clips; consumers must use additive composition rather than replace a pose.
    for family in ("rifle", "pistol"):
        for stance in ("", "crouch_"):
            for phase in ("start", "land"):
                name = f"jump_additive_{stance}{phase}_{family}"
                add(name, f"{WORLD}/shared/{name}.vnmclip_c",
                    f"{stance or 'standing '}jump {phase} accent", family,
                    layer="additive",
                    note="Original Source 2 additive clip; reference pose and Unity composition require validation.")

    for family, folder, suffix in (("rifle", "rifle/rifle_ak", "ak"),
                                   ("pistol", "pistol/pistol_glock", "glock")):
        base = f"{WORLD}/{folder}"
        for crouched in (False, True):
            stance = "crouch_" if crouched else ""
            idle_name = f"idle_{stance}{suffix}"
            # The ordinary idle clip is additive. The official +non_additive
            # companion is a complete pose suitable for direct clip playback.
            add(idle_name,
                f"{base}/{idle_name}.vnmclip+non_additive.vnmclip_c",
                f"{suffix} {stance or 'standing '}hold pose", family,
                layer="upper", loop=True,
                note="Official non-additive companion of an additive hold pose.")
            draw_name = f"draw_{stance}{suffix}"
            add(draw_name, f"{base}/{draw_name}.vnmclip_c",
                f"{suffix} {stance or 'standing '}equip", family,
                layer="upper")
            reload_name = f"reload_{stance}{suffix}"
            add(reload_name, f"{base}/{reload_name}.vnmclip_c",
                f"{suffix} {stance or 'standing '}reload", family,
                layer="upper")
        shoot_name = f"shoot_{suffix}"
        add(shoot_name,
            f"{base}/{shoot_name}.vnmclip+non_additive.vnmclip_c",
            f"{suffix} firing gesture", family, layer="upper",
            note="Official non-additive companion of an additive firing clip.")

    add("shoot_rifle",
        f"{WORLD}/rifle/_default_rifle/shoot_rifle.vnmclip+non_additive.vnmclip_c",
        "generic rifle firing gesture", "rifle", layer="upper",
        note="Official non-additive companion of an additive firing clip.")
    add("flinch_chest_pistol",
        f"{WORLD}/shared/flinch_chest_pistol.vnmclip+non_additive.vnmclip_c",
        "chest hit response", "shared", layer="upper",
        note="Official non-additive companion of an additive flinch clip.")
    add("death_chest_a", f"{WORLD}/shared/death_chest_a.vnmclip_c",
        "chest death response", "shared")

    knife_base = f"{WORLD}/knife/_default_knife"
    for stance in ("", "crouch_"):
        idle = f"idle_{stance}knife"
        add(idle, f"{knife_base}/{idle}.vnmclip_c",
            f"knife {stance or 'standing '}hold", "knife", loop=True)
        draw = f"draw_{stance}knife"
        add(draw, f"{knife_base}/{draw}.vnmclip_c",
            f"knife {stance or 'standing '}draw", "knife", layer="upper")
    for gait in ("walk", "run", "crouch"):
        for direction in DIRECTIONS:
            name = f"{gait}_{direction}_knife"
            add(name, f"{knife_base}/{name}.vnmclip_c",
                f"knife {gait} {direction}", "knife", loop=True)
    for name in (
            "frontswing_knife", "frontswing_b_knife", "frontstab_knife",
            "backstab_knife", "frontswing_crouching_knife",
            "frontswing_b_crouching_knife", "frontstab_crouching_knife",
            "backstab_crouching_knife"):
        add(name, f"{knife_base}/{name}.vnmclip_c",
            "knife melee action", "knife", layer="upper")

    grenade_base = f"{WORLD}/grenade/_default_grenade"
    for name in ("idle_grenade", "idle_crouch_grenade"):
        add(name, f"{grenade_base}/{name}.vnmclip+non_additive.vnmclip_c",
            "grenade hold", "grenade", layer="upper", loop=True,
            note="Official non-additive companion of an additive hold pose.")
    for name in (
            "draw_grenade", "draw_crouch_grenade", "pullpin_grenade",
            "pullpin_crouch_grenade", "throw_overhand_grenade",
            "throw_underhand_grenade", "crouch_throw_far_grenade",
            "crouch_throw_near_grenade"):
        add(name, f"{grenade_base}/{name}.vnmclip_c",
            "grenade draw, pin, or release", "grenade", layer="upper")

    c4_base = f"{WORLD}/equipment/c4"
    for name in ("idle_c4", "idle_crouch_c4"):
        add(name, f"{c4_base}/{name}.vnmclip+non_additive.vnmclip_c",
            "C4 hold", "c4", layer="upper", loop=True,
            note="Official non-additive companion of an additive hold pose.")
    for name in ("draw_c4", "draw_crouch_c4", "planting",
                 "planting_crouch"):
        add(name, f"{c4_base}/{name}.vnmclip_c",
            "C4 draw or plant", "c4", layer="upper")

    defuse_base = f"{WORLD}/shared/defuse"
    for stance in ("", "crouch_"):
        for phase in ("enter", "loop"):
            for family in ("rifle", "pistol"):
                name = f"defuse_{stance}{phase}_{family}"
                add(name, f"{defuse_base}/{name}.vnmclip_c",
                    f"{stance or 'standing '}defuse {phase}", family,
                    layer="upper", loop=phase == "loop")

    # The official archive has no generic rifle/pistol draw or reload world
    # clips. Export the catalog's concrete weapon actions under ResourceKey
    # names so the runtime can resolve each weapon without guessing a folder.
    # Source suffixes differ from ResourceKey for several existing weapons.
    weapons = (
        ("rifle", "rifle_ak", "ak", "ak47"),
        ("rifle", "rifle_aug", "aug", "aug"),
        ("rifle", "rifle_awp", "awp", "awp"),
        ("rifle", "rifle_bizon", "bizon", "bizon"),
        ("rifle", "rifle_famas", "famas", "famas"),
        ("rifle", "rifle_g3sg1", "g3sg1", "g3sg1"),
        ("rifle", "rifle_galilar", "galilar", "galilar"),
        ("rifle", "rifle_m249", "m249", "m249"),
        ("rifle", "rifle_m4a1_silencer", "m4a1s", "m4a1_silencer"),
        ("rifle", "rifle_m4a4", "m4a4", "m4a1"),
        ("rifle", "rifle_mac10", "mac10", "mac10"),
        ("rifle", "rifle_mag7", "mag7", "mag7"),
        ("rifle", "rifle_mp5sd", "mp5sd", "mp5sd"),
        ("rifle", "rifle_mp7", "mp7", "mp7"),
        ("rifle", "rifle_mp9", "mp9", "mp9"),
        ("rifle", "rifle_negev", "negev", "negev"),
        ("rifle", "rifle_nova", "nova", "nova"),
        ("rifle", "rifle_p90", "p90", "p90"),
        ("rifle", "rifle_sawedoff", "sawedoff", "sawedoff"),
        ("rifle", "rifle_scar", "scar20", "scar20"),
        ("rifle", "rifle_sg556", "sg556", "sg556"),
        ("rifle", "rifle_ssg08", "ssg08", "ssg08"),
        ("rifle", "rifle_ump45", "ump45", "ump45"),
        ("rifle", "rifle_xm1014", "xm1014", "xm1014"),
        ("pistol", "pistol_cz75a", "cz75a", "cz75a"),
        ("pistol", "pistol_deagle", "deagle", "deagle"),
        ("pistol", "pistol_elite", "elite", "elite"),
        ("pistol", "pistol_fiveseven", "fiveseven", "fiveseven"),
        ("pistol", "pistol_glock", "glock", "glock18"),
        ("pistol", "pistol_hkp2000", "hkp", "hkp2000"),
        ("pistol", "pistol_p250", "p250", "p250"),
        ("pistol", "pistol_revolver", "revolver", "revolver"),
        ("pistol", "pistol_tec9", "tec9", "tec9"),
        ("pistol", "pistol_usp", "usp", "usp_silencer"),
    )
    for family, folder, suffix, key in weapons:
        base = f"{WORLD}/{family}/{folder}"
        for action in ("idle", "draw", "reload", "shoot"):
            imported = f"{action}_{key}"
            if imported in names:
                continue
            source_action = "shoot_right1_elite" if (action == "shoot" and
                                                      suffix == "elite") else (
                "shoot_cz75" if (action == "shoot" and suffix == "cz75a")
                else f"{action}_{suffix}")
            extension = (".vnmclip+non_additive.vnmclip_c"
                         if action in ("idle", "shoot") else ".vnmclip_c")
            source = f"{base}/{source_action}{extension}"
            original = next((item for item in clips
                             if item["source"] == source), None)
            note = (f"Official source action is {source_action}."
                    if source_action != imported else "")
            if action in ("idle", "shoot"):
                note += " Official non-additive companion of an additive pose."
            add(imported, source, f"{key} {action}", family,
                layer="upper", loop=action == "idle",
                alias_of=original["name"] if original else None,
                note=note.strip())

    # Keep the names used by the existing bot presentation while it migrates
    # to the precise directional and weapon-specific names above.
    for family in ("rifle", "pistol"):
        for gait in ("walk", "run"):
            canonical = f"{gait}_n_{family}"
            original = next(item for item in clips if item["name"] == canonical)
            add(f"{gait}_{family}", original["source"],
                f"compatibility alias for {canonical}", family,
                loop=True, alias_of=canonical)
    for alias, canonical in (("fire_pistol", "shoot_glock"),
                             ("fire_rifle", "shoot_rifle"),
                             ("hit", "flinch_chest_pistol"),
                             ("death", "death_chest_a")):
        original = next(item for item in clips if item["name"] == canonical)
        add(alias, original["source"],
            f"compatibility alias for {canonical}", original["family"],
            original["layer"], alias_of=canonical)

    return {
        "schema": 1,
        "sourceArchive": "game/csgo/pak01_dir.vpk",
        "characterSkeleton":
            "animation/skeletons/characters/worldmodel.vnmskel_c",
        "models": [
            {"name": "Leet", "side": "t",
             "source": "agents/models/tm_leet/tm_leet_varianta.vmdl_c"},
            {"name": "SAS", "side": "ct",
             "source": "agents/models/ctm_sas/ctm_sas.vmdl_c"},
        ],
        "graphSources": [
            "animation/graphs/worldmodel/worldmodel.vnmgraph_c",
            "animation/graphs/worldmodel/worldmodel_locomotion.vnmgraph+rifle.vnmgraph_c",
            "animation/graphs/worldmodel/worldmodel_locomotion.vnmgraph+pistol.vnmgraph_c",
            "animation/graphs/worldmodel/worldmodel_gun.vnmgraph+ak47.vnmgraph_c",
            "animation/graphs/worldmodel/worldmodel_gun.vnmgraph+glock.vnmgraph_c",
        ],
        "clips": clips,
    }


def indexed_paths(index: Path) -> set[str]:
    pattern = re.compile(r"^(\S+)\s+crc=0x[0-9a-f]+\s+metadatasz=\d+\s+fnumber=", re.I)
    available = set()
    with index.open(encoding="utf-8", errors="replace") as stream:
        for line in stream:
            if match := pattern.match(line):
                available.add(match.group(1))
    return available


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--index", type=Path, default=INDEX)
    parser.add_argument("--output", type=Path, default=CATALOG)
    args = parser.parse_args()
    data = build()
    available = indexed_paths(args.index)
    sources = {data["characterSkeleton"],
               *(item["source"] for item in data["models"]),
               *data["graphSources"],
               *(item["source"] for item in data["clips"])}
    missing = sorted(sources - available)
    if missing:
        raise SystemExit("Unverified official resources:\n" + "\n".join(missing))
    args.output.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    print(f"Cataloged {len(data['clips'])} imported names, "
          f"{len(sources)} exact official source resources")


if __name__ == "__main__":
    main()
