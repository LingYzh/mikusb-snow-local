"""Reuse the native solo menu's rows and actions in the opt-in center."""
from __future__ import annotations

import modsdk_core as core


def _split(source: str, anchor: str) -> tuple[str, str]:
    if source.count(anchor) != 1:
        raise core.SDKError(f"单机中心原生适配需要唯一定位点 {anchor[:64]!r}，请检查版本或重复合入。")
    before, after = source.split(anchor)
    return before, after


def adapt_menu(menu: str) -> str:
    """Extract from the unmodified adapter before inserting the SDK host."""
    opening = "function menu.Open()\n"
    choose = '    menu.Choose("单机玩法 · 选择后点确定", rows, function(_, row)\n'
    dispatch = "        if row.open then row.open() else inspect(row) end\n"
    before, body = _split(menu, opening)
    body, after = _split(body, choose + dispatch)
    start = "    local rows = {\n"
    guards, rows = _split(body, start)
    # The DLC picker stays in the original menu, with no destination id.
    for label, key in (("历期招募", "gacha"), ("原问卷", "survey-original")):
        marker = f'label = "{label}", open = function()'
        left, right = _split(rows, marker)
        rows = left + f'id = "{key}", ' + marker + right
    return (before + "local function soloMenuRows()\n" + start + rows
            + "    return rows\nend\n\nlocal function openSoloRow(row)\n"
            + dispatch[4:] + "end\n\n" + opening + guards + "    local rows = soloMenuRows()\n"
            + choose + "        openSoloRow(row)\n" + after)


def adapt_history(history: str) -> str:
    """Keep the original activity snapshot compatible and add richer data separately."""
    opening = "function DLC_Logic.OpenOfflineHistory()\n"
    before, after = _split(history, opening)
    if "function DLC_Logic.GetOfflineModCatalog()" in before:
        raise core.SDKError("单机中心活动目录已合入。")
    catalog = (core.SDK_ROOT / "native" / "catalog_data.inc.lua").read_text(encoding="utf-8")
    return before + catalog + "\n" + opening + after
