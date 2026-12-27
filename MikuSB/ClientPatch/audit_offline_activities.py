"""Compare published activity rows with installed UI packages and server data."""

import argparse
import csv
import json
import re
from collections import defaultdict
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
ACTIVITY_FILES = ROOT / "GameServer/Game/Activity"
PATCHED_ACTIVITY = Path(__file__).parent / "OfflineActivities/Game/Content/Settings/activity/activities.txt"


def read_table(path: Path) -> list[dict[str, str]]:
    return list(csv.DictReader(path.read_text(encoding="utf-8-sig").splitlines()[1:], delimiter="\t"))


def read_json(path: Path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def read_ids(value: str) -> list[int]:
    return [int(part) for part in value.strip().strip("{}").split(",") if part.strip()]


def read_art_review(path: Path) -> dict[int, list[dict[str, str]]]:
    by_activity = defaultdict(list)
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for ref in csv.DictReader(stream, delimiter="\t"):
            by_activity[int(ref["activity_id"])].append(ref)
    return by_activity


def read_asset_index(path: Path) -> set[str]:
    return {line.removeprefix("[File] ").casefold()
            for line in path.read_text(encoding="utf-8-sig").splitlines() if line.endswith(".uasset")}


def trial_art_check(content: Path, girls: dict[int, dict], art: set[str], spine: set[str]):
    references = {row["ID"]: row["path"] for row in read_table(content / "Settings/resource/resource.txt")}
    counts, missing = {}, defaultdict(list)
    for girl, row in girls.items():
        count = 0
        for field in ("Spine", "Pose", "Bg", "TitleBg", "JumpBtnImg"):
            value = row[field]
            if not value or value == "0" or field == "Spine" and not spine:
                continue
            count += 1
            reference = value if field == "Spine" else references.get(value, "")
            relative = reference[6:] if reference.startswith("/Game/") else "UI/" + reference
            package = ("Game/Content/" + relative.split(".", 1)[0] + ".uasset").casefold()
            if not reference or package not in (spine if field == "Spine" else art):
                missing[girl].append(f"{field}={value}")
        counts[girl] = count
    return counts, missing


def behavior_status(row: dict[str, str], reward_days: dict[str, set[int]], quest_catalog: dict[int, dict],
                    seven_day_ids: set[int], extra_mission_ids: set[int]):
    mode, kind, activity_id = row["ModeId"], row["Class"], row["Id"]
    if kind == "gacha_try":
        return ("Trial roster linked to levels", "Battle settlement implemented", "Configured first clear and linked claims")
    if kind == "signin_monthly":
        days = len(reward_days.get(activity_id, ()))
        progress = "Monthly reset at 04:00 UTC+8" if mode == "1001" else "One sign-in tier per day, resetting at 04:00 UTC+8"
        makeup = "make-up price configured" if row["CashID"] else "no make-up price in client table"
        return ("Reward calendar or short-sign template", progress, f"{days} configured sign-in tiers; {makeup}")
    if mode == "1036":
        fields = row["CustomData"]
        if "PhotoStudio = true" in fields:
            return ("Verified in game through confirmation and travel to the studio", "None on guide page", "None on guide page")
        if "PubTransPos2" in fields:
            return ("Verified travel request in game", "Pub minigame settlement implemented; requires play test", "Pub rewards require play test")
        if "BeachTransPos2" in fields:
            return ("Verified travel request in game", "Beach rounds earn configured experience and record challenge high scores",
                    "Level and achievement claims implemented")
        return ("Check configured route in game", "None on guide page", "None on guide page")
    if kind == "energy_exchange":
        return ("Current activity ID passed through graph widgets", "Stage and sweep progress from configured vigor cost",
                "22 nodes; balance, prerequisite and one-time claim implemented")
    if kind == "mult_drop":
        return ("Supply stage shortcut", "First four eligible battles or sweeps per day", "Double base drops at settlement")
    if kind == "diy_ssr":
        return ("Character choice with confirmation", "Specific chapter clear and one-time claim checked",
                "Configured character or existing-character conversion")
    if activity_id == "418":
        return ("Latest configured calendar shown with original dates", "None on calendar page", "No claims on calendar page")
    if kind == "free_items":
        if activity_id == "283":
            return ("Minigame entered and settled in game", "Minigame settlement verified", "Invitation and tree claims implemented")
        return ("Invitation page", "One-time claim tracked", "Configured invitation rewards")
    if kind in {"activity_quest", "activity_quest_return", "daily_mission", "extra_mission"}:
        columns = ("CustomData1",) if kind == "extra_mission" else ("Daily", "Weekly", "Normal")
        ids = {int(value) for column in columns for value in re.findall(r"\d+", row[column])}
        quest_types = {quest_catalog[i]["Type"] for i in ids if i in quest_catalog}
        implemented = {4, 8, 10, 11, 48, 67, 68, 78, 100, 113, 139, 187, 337, 338, 339, 350}
        pending_types = sorted(quest_types - implemented)
        if any(quest_catalog[i]["Type"] == 100 and quest_catalog[i].get("Param") for i in ids if i in quest_catalog):
            pending_types.append(100)
        progress = "Configured tasks have a progress source"
        if kind == "daily_mission":
            pending_ids = sorted(i for i in ids if i not in quest_catalog or (
                quest_catalog[i]["Type"] != 11 and (i not in extra_mission_ids or quest_catalog[i]["Type"] not in implemented)
            ))
            if pending_ids:
                progress = "Progress sources pending for task IDs " + ", ".join(map(str, pending_ids))
        elif pending_types:
            progress = "Progress sources pending for task types " + ", ".join(map(str, pending_types))
        if not ids:
            progress = "Task IDs or progress need review"
        rewards = sum(bool(quest_catalog[i].get("Rewards")) for i in ids if i in quest_catalog)
        claim = f"{rewards}/{len(ids)} tasks have individual rewards"
        if kind == "daily_mission":
            claim += "; aggregate claim pending"
        elif kind == "extra_mission":
            claim = "Separate task and aggregate rewards in activity configuration"
        return ("Task page linked to task configuration", progress, claim)
    if kind == "jigsaw_puzzle":
        return ("Entry targets the configured season", "Keys, draws, placement, hints and tuning implemented",
                "Role, piece and mission rewards implemented")
    if kind == "seven_day":
        supported = {4, 8, 10, 11, 23, 30, 31, 43, 46, 47, 48, 50, 67, 68, 72, 74, 75, 92, 100, 104, 113, 187, 350}
        pending = sorted({quest_catalog[i]["Type"] for i in seven_day_ids} - supported)
        progress = "Day unlocks and supported stage, inventory and purchase events"
        if pending:
            progress += "; progress pending for task types " + ", ".join(map(str, pending))
        return ("Activity ID selects the newcomer page", progress, "Single task, points tiers and batch claim implemented")
    if kind == "limited_role":
        return ("Activity ID selects the matching role package", "Permanent owned items show as received",
                "Role, weapon and support rewards check existing inventory")
    if mode == "1020" and kind == "dorm_cpfur_off":
        return ("Opens DormCPFurShop; verify theme and selection", "None on guide page", "Verify furniture shop pricing and purchase")
    return ("Requires manual verification", "Check activity conditions", "Check configured rewards and claim response")


def validation_scope(activity: dict[str, str]) -> str:
    mode, kind = activity["ModeId"], activity["Class"]
    if mode == "1036":
        return "Area guide: check artwork, destination, and minigame settlement"
    if mode == "1039":
        return "DreamCard: check entry, stage availability, progress and reward tiers"
    if kind == "gacha_try":
        return "Trial: verify entry, battle settlement, and linked trial claims"
    if kind == "signin_monthly":
        return "Sign-in: verify daily rollover, claim marks and actual reward"
    if kind == "extra_mission":
        return "Extra missions: open, progress events, task and total reward"
    if kind in {"activity_quest", "activity_quest_return", "daily_mission"}:
        return "Quests: verify sources of progress, individual and batch rewards"
    if kind == "free_items":
        return "Invitation: verify one-time reward" + (" and minigame" if activity["Id"] == "283" else "")
    if kind == "jigsaw_puzzle":
        return "Puzzle: verify the season page, piece animations and tuning in game"
    if kind == "energy_exchange":
        return "Energy: verify stage progress, graph redraw and reward pop-up in game"
    if kind == "seven_day":
        return "Seven-day: verify day tabs, reward marks and remaining task events"
    if kind in {"first_recharge", "recharge", "monthcard_reward"} or mode == "1012":
        return "Pending: offline recharge entitlement, tier and claim behavior"
    if kind == "former_dlc":
        return "DLC guide: verify destinations, chapters and shop data"
    if kind == "dorm_cpfur_off":
        return "Dorm guide: verify furniture or room destination and unlock conditions"
    if kind == "limited_role":
        return "Limited role: verify role, weapon and support lifecycle"
    return "Manual verification: follow this template's actions and check return/claim"


def main(content: Path, resources: Path, ui_index: Path, output: Path,
         art_review: Path | None, trial_spine_index: Path | None) -> None:
    templates = {row["ModeId"]: row["Path"] for row in read_table(content / "Settings/activity/activitytemplate.txt")}
    ui_assets = read_asset_index(ui_index)
    assets = {Path(path).stem for path in ui_assets}
    published = set(read_json(ACTIVITY_FILES / "offline_activity_ids.json"))
    server_activities = {row["Id"] for row in read_json(resources / "activity/activities.json")}
    server_trials = {row["ActId"]: row["TryGirl"] for row in (
        read_json(resources / "activity/gacha_try/gacha_try.json")
        + read_json(ACTIVITY_FILES / "offline_gacha_try_additions.json")
    )}
    patched_trials = PATCHED_ACTIVITY.parent / "gacha_try/gacha_try.txt"
    client_trials = {
        int(row["ActId"]): read_ids(row["TryGirl"])
        for row in read_table(patched_trials if patched_trials.exists() else content / "Settings/activity/gacha_try/gacha_try.txt")
        if row["ActId"].isdigit()
    }
    server_girls = {row["ID"]: row["LevelId"] for row in read_json(resources / "activity/gacha_try/try_girl.json")}
    server_levels = {row["ID"] for row in read_json(resources / "activity/gacha_try/level.json")}
    client_levels = {int(row["ID"]) for row in read_table(content / "Settings/activity/gacha_try/level.txt")
                     if row["ID"].isdigit()}
    girl_rows = {
        int(row["ID"]): row for row in read_table(content / "Settings/activity/gacha_try/try_girl.txt")
        if row["ID"].isdigit() and row["LevelId"].isdigit()
    }
    client_girls = {girl: int(row["LevelId"]) for girl, row in girl_rows.items()}
    active_girls = {girl for id, girls in client_trials.items() if id in published for girl in girls}
    trial_references, missing_trial_art = trial_art_check(
        content, {girl: girl_rows[girl] for girl in active_girls if girl in girl_rows}, ui_assets,
        read_asset_index(trial_spine_index) if trial_spine_index else set(),
    )
    reward_days = defaultdict(set)
    for name in ("signshort", "signday"):
        for row in read_json(resources / f"activity/sign/{name}.json"):
            if row["SignReward"] and all(len(reward) >= 4 for reward in row["SignReward"]):
                reward_days[str(row["ActivityId"])].add(row["DayId"])
    original_art = read_art_review(art_review) if art_review else {}
    quest_catalog = {row["ID"]: row for row in read_json(resources / "achievement/activity_quest.json")}
    seven_day_ids = {task for day in read_json(resources / "activity/seven_day/seven_day_achievements.json")
                     if day["ActId"] == 5 for task in day["AchieveId"]}
    activity_rows = read_table(PATCHED_ACTIVITY)
    extra_mission_ids = {int(value) for row in activity_rows if row["Class"] == "extra_mission"
                         and row["Id"].isdigit() and int(row["Id"]) in published
                         for value in re.findall(r"\d+", row["CustomData1"])}
    settings_graph = read_table(content / "Settings/activity/energy_exchange/graph.txt")
    client_graph = [
        [json.loads(value.replace("{", "[").replace("}", "]")) if value else None for value in column]
        for column in zip(*(row.values() for row in settings_graph), strict=True)
    ]
    energy_graph_matches = client_graph == read_json(ACTIVITY_FILES / "offline_energy_exchange_graph.json")

    report = []
    for row in activity_rows:
        if not row["Id"].isdigit() or (activity_id := int(row["Id"])) not in published:
            continue
        template = templates.get(row["ModeId"], "")
        issues = []
        if not template or template.casefold() not in assets:
            issues.append("UI asset missing from index")
        if activity_id not in server_activities and row["ModeId"] != "1020":
            issues.append("Server activity row missing")
        trial_art = ""
        if row["Class"] == "gacha_try":
            girls = client_trials.get(activity_id)
            if not girls or girls != server_trials.get(activity_id):
                issues.append("Trial character list mismatch")
            elif any(girl not in client_girls or client_girls[girl] != server_girls.get(girl) for girl in girls):
                issues.append("Trial level ID mismatch")
            elif any(client_girls[girl] not in client_levels or client_girls[girl] not in server_levels for girl in girls):
                issues.append("Trial mission not installed on both sides")
            if girls:
                missing = [f"trial {girl} {ref}" for girl in girls for ref in missing_trial_art.get(girl, ())]
                trial_art = ", ".join(missing) or f"{sum(trial_references.get(girl, 0) for girl in girls)} trial art references located"
        if row["Class"] == "signin_monthly":
            days = reward_days[row["Id"]]
            if not days or days != set(range(1, len(days) + 1)):
                issues.append("Sign-in reward table missing a day")
        if row["Class"] == "energy_exchange" and not energy_graph_matches:
            issues.append("Energy graph differs from installed client")
        if row["ModeId"] == "1036" and "ImgPic" not in row["CustomData"]:
            issues.append("Four-picture fields missing")

        refs = original_art.get(activity_id, [])
        art_notes = [f'{ref["field"]}: {ref["resolution"] or ref["status"]}' for ref in refs
                     if ref["resolution"] or ref["status"] == "missing package"]
        artwork = " | ".join(art_notes) if art_notes else f"{len(refs)} original image references checked" if refs else "Template checked"
        if trial_art:
            artwork += "; " + trial_art
        report.append((
            activity_id, row["Tab"], row["GroupId"], row["TitleDes"] or row["GroupName"], row["Class"],
            row["ModeId"], template, "; ".join(issues), artwork,
            *behavior_status(row, reward_days, quest_catalog, seven_day_ids, extra_mission_ids),
            validation_scope(row),
        ))

    if {row[0] for row in report} != published:
        raise ValueError("Published IDs differ between activity table and manifest")
    with output.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream, delimiter="\t")
        writer.writerow(("id", "tab", "group_id", "title_key", "class", "mode", "template", "static_issues",
                         "artwork", "entry", "progress", "reward", "play_test"))
        writer.writerows(sorted(report))
    print(f"{len(report)} activity rows audited, {sum(bool(row[7]) for row in report)} static mismatches")
    print(f"{len(trial_references)} trial configurations, {sum(trial_references.values())} art references, "
          f"{sum(len(items) for items in missing_trial_art.values())} missing")
    for result in report:
        if result[7]:
            print(result[0], result[7])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("content", "resources", "ui_index", "output"):
        parser.add_argument(arg, type=Path)
    parser.add_argument("--art-review", type=Path)
    parser.add_argument("--trial-spine-index", type=Path)
    main(**vars(parser.parse_args()))
