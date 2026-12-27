"""Build the offline activity and trial tables from the current client's PAK."""

import argparse
import json
import re
from pathlib import Path


START = "[202501010400]"
END = "[203512310400]"

# The current four-picture template expects names. Older rows supply
# mini title, illustration and location marker in that order.
LEGACY_AREA_DESTINATIONS = {
    "284": "PhotoStudio = true",
    "336": 'ImgGo = 1603048, TransPos = "PubTransPos2", AreaId = 70',
    "353": 'ImgGo = 1603049, TransPos = "BeachTransPos2", AreaId = 80',
}


def main(source: Path, output: Path, manifest: Path) -> None:
    lines = source.read_text(encoding="utf-8-sig").splitlines()
    if len(lines) < 3:
        raise ValueError("activities.txt is empty")
    marker, header, *data = lines
    fields = header.split("\t")
    if "Id" not in fields or "StartTime" not in fields:
        raise ValueError("unexpected activities.txt header")
    columns = {name: index for index, name in enumerate(fields)}
    rows = [line.split("\t") for line in data]
    if any(len(row) != len(fields) for row in rows):
        raise ValueError("activities.txt has an unexpected row width")

    published = []
    tabs = {"1": 0, "2": 0}
    for row in rows:
        activity_id = row[columns["Id"]]
        if not activity_id.isdigit() or row[columns["Hide"]] == "1":
            continue
        tab = row[columns["Tab"]]
        if tab not in ("", "1", "2", "3"):
            continue
        tab = "2" if tab == "" else ("1" if tab == "3" else tab)
        row[columns["Tab"]] = tab
        row[columns["StartTime"]] = START
        row[columns["EndTime"]] = END
        row[columns["CloseFlag"]] = "0"
        row[columns["Condition"]] = ""
        row[columns["Lifelong"]] = "0"
        if row[columns["Class"]] == "daily_mission" and row[columns["ModeId"]] == "1027":
            # This archived row uses template 22 with reward data instead of its
            # required seven dated tasks. The generic quest page can show it.
            row[columns["ModeId"]] = "1013"
            task_lists = re.fullmatch(r"\s*\{\s*(\{[\d, ]+\})\s*,\s*(\{[\d, ]+\})\s*\}\s*",
                                      row[columns["CustomData1"]])
            if not task_lists:
                raise ValueError(f"unexpected daily mission task lists for activity {activity_id}")
            row[columns["Daily"]], row[columns["Normal"]] = task_lists.groups()
            row[columns["CustomData1"]] = ""
        legacy_destination = LEGACY_AREA_DESTINATIONS.get(activity_id)
        if row[columns["ModeId"]] == "1036" and legacy_destination:
            match = re.fullmatch(r"\{\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\}", row[columns["CustomData"]])
            if not match:
                raise ValueError(f"unexpected four-picture data for activity {activity_id}")
            mini_title, picture, marker_id = match.groups()
            detail = json.dumps(row[columns["ContentDes"]], ensure_ascii=False)
            row[columns["CustomData"]] = (
                f'{{ImgTitle = {row[columns["TitleImg"]]}, ImgMiniTitle = {mini_title}, '
                f'ImgPic = {picture}, ImgDot = {marker_id}, TxtDetail = {detail}, {legacy_destination}}}'
            )
        if activity_id == "283":
            # Nita's base character is the invitation reward; the monopoly
            # minigame remains available after she joins the roster.
            row[columns["CantRecvAward"]] = "0"
        if activity_id == "69":
            # Use template 16's installed background. The original title's
            # texture dependency and the original illustration are missing.
            row[columns["BG"]] = "1602169"
            row[columns["TitleImg"]] = "0"
            row[columns["ImgPic"]] = "0"
        if activity_id == "97":
            # The complete invitation set is preserved under DLC10.
            row[columns["BG"]] = "1602437"
            row[columns["TitleImg"]] = "1602436"
            row[columns["ImgPic"]] = "1602439"
        published.append(int(activity_id))
        tabs[tab] += 1

    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(("\r\n".join([marker, header, *("\t".join(row) for row in rows)]) + "\r\n").encode("utf-8"))

    manifest.parent.mkdir(parents=True, exist_ok=True)
    manifest.write_text(json.dumps(sorted(published), separators=(",", ":")) + "\n", encoding="ascii")
    print(f"published {len(published)} activities: limited={tabs['1']}, permanent={tabs['2']}")


def add_missing_trials(source: Path, output: Path, additions: Path) -> None:
    marker, header, *rows = source.read_text(encoding="utf-8-sig").splitlines()
    if header.split("\t") != ["ActId", "TryGirl", "Desc", "UI", "IfOptional"]:
        raise ValueError("unexpected gacha_try.txt header")
    existing = {line.split("\t", 1)[0] for line in rows}
    added = 0
    for entry in json.loads(additions.read_text(encoding="utf-8-sig")):
        id = str(entry["ActId"])
        if id in existing:
            continue
        girls = ",".join(map(str, entry["TryGirl"]))
        rows.append("\t".join([id, "{" + girls + "}", "activity.try_girl_test1", "Dlc1Try", ""]))
        added += 1
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(("\r\n".join([marker, header, *rows]) + "\r\n").encode("utf-8"))
    print(f"added {added} client trial rows")


def build_energy_graph(source: Path, output: Path) -> None:
    _, header, *data = source.read_text(encoding="utf-8-sig").splitlines()
    columns = header.split("\t")
    rows = [row.split("\t") for row in data]
    if len(rows) != 3 or any(len(row) != len(columns) for row in rows):
        raise ValueError("unexpected energy exchange graph dimensions")
    graph = [
        [json.loads(cell.replace("{", "[").replace("}", "]")) if cell else None for cell in column]
        for column in zip(*rows, strict=True)
    ]
    output.write_text("[\n" + ",\n".join(f"  {json.dumps(column)}" for column in graph) + "\n]\n", encoding="ascii")
    print(f"generated energy exchange graph with {len(graph)} columns")


if __name__ == "__main__":
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("source", type=Path)
    args.add_argument("output", type=Path)
    args.add_argument("manifest", type=Path)
    args.add_argument("--trials", nargs=2, type=Path, metavar=("SOURCE", "OUTPUT"))
    args.add_argument("--energy-graph", type=Path, metavar="SOURCE")
    options = args.parse_args()
    main(options.source, options.output, options.manifest)
    if options.trials:
        add_missing_trials(*options.trials, options.manifest.with_name("offline_gacha_try_additions.json"))
    if options.energy_graph:
        build_energy_graph(options.energy_graph, options.manifest.with_name("offline_energy_exchange_graph.json"))
