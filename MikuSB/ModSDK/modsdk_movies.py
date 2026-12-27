"""Local pool and cutscene media. Hooks are emitted only for installed capabilities."""
from __future__ import annotations

import json
import re
from functools import partial

import modsdk_core as core

NATIVE = core.SDK_ROOT / "native"
GACHA = "Gacha/Gacha.lua"
SCREEN = "UMG/Gacha/umg_gacha.lua"
ROLE = "UMG/Gacha/Widgets/uw_gacha_roleup.lua"
WEAPON = "UMG/Gacha/Widgets/uw_gacha_weaponup.lua"


def catalog():
    entries = json.loads((NATIVE / "movies.json").read_text(encoding="utf-8"))
    keys = set()
    for row in entries:
        key = row["id"]
        if (not re.fullmatch(r"[a-z0-9_ ]{1,64}", key) or key in keys
                or row["kind"] not in ("role", "weapon") or row.get("alt") not in (None, "mapped", "extra")):
            raise core.SDKError(f"影片目录有重复或无效项目 {key!r}")
        keys.add(key)
        if row.get("alt"):
            if key + "_a" in keys:
                raise core.SDKError(f"另版影片重复 {key}")
            keys.add(key + "_a")
    return entries


def scenes():
    """A local fixed inventory. Callers only supply an opaque id, never a path or an audio event."""
    rows = json.loads((NATIVE / "scenes.json").read_text(encoding="utf-8"))
    by_id = {}
    for row in rows:
        key = row["id"]
        if (not re.fullmatch(r"[A-Za-z0-9_]{1,58}", row["clip"])
                or key != "scene_" + row["clip"].lower() or key in by_id
                or row["folder"] not in {"win", "boss205", "boss501", "prologue"}
                or row["collection"] not in {"story", "event", "boss"}
                or row["version"] not in {"main", "alternate"}
                or row["source"] not in {"cutscene", "declared", "single"}
                or row["sound"] not in {"timeline", "both", "embedded", "unconfirmed"}
                or (row["sound"] in {"timeline", "both"}) != bool(row.get("cues"))
                or not 0 < row["seconds"] < 3600):
            raise core.SDKError(f"过场目录项目无效 {key!r}")
        by_id[key] = row
        for at, event in row.get("cues", []):
            if not 0 <= at < row["seconds"] or not re.fullmatch(r"Play_[a-zA-Z0-9_]{1,120}", event):
                raise core.SDKError(f"过场音频事件无效 {key!r}")
    for key, row in by_id.items():
        pair = by_id.get(row.get("pair"))
        if row["source"] == "single" and not row.get("pair") and row["version"] == "main":
            continue
        if (row["source"] == "single" or not pair or pair.get("pair") != key or pair["version"] == row["version"]
                or pair["collection"] != row["collection"] or pair["source"] != row["source"]
                or pair["name"] != row["name"]):
            raise core.SDKError(f"过场版本不匹配 {key!r}")
    return rows


def snapshots(include_scenes=False):
    """Same public fields as the native catalog, for offline debug. No paths or player handles."""
    for row in catalog():
        key = row["id"]
        for alternate in (False, True) if row.get("alt") else (False,):
            result = {k: row[k] for k in ("name", "kind", "pool", "poolId")}
            result.update(id=key + ("_a" if alternate else ""), version="alternate" if alternate else "main")
            if row.get("alt"):
                result.update(pair=key if alternate else key + "_a", source=row["alt"])
            yield result
    if include_scenes:
        for row in scenes():
            yield dict(kind="scene", **{key: row[key] for key in (
                "id", "name", "collection", "version", "source", "pair", "caption", "keywords", "seconds", "sound",
            ) if key in row})


def provider(mods):
    ids = [m.manifest["id"] for m in mods if "game.poolMovies" in m.manifest["capabilities"]]
    if len(ids) > 1:
        raise core.SDKError("一个安装包只允许一个卡池 CG 播放提供方")
    return ids[0] if ids else None


def _compose(target, previous, code, text):
    from modsdk_native import _once

    if previous:
        text = previous(text)

    def swap(anchor, value):
        nonlocal text
        text = _once(text, anchor, value)

    if target == GACHA:
        anchor = "function Gacha.PullOpenTime()"
        swap(anchor, code + "\n\n" + anchor)
    elif target == SCREEN:
        anchor = "local function showPoolMedia(self, cfg, realCfg)\n"
        swap(anchor, anchor + "    if tryPoolMovie(self, cfg, realCfg) then return end\n")
        anchor = "function tbClass:OnClose()"
        swap(anchor, code + "\n\n" + anchor)
        anchor = "    local manual = self.localView and self.localView.manualReplayId == self.nId"
        swap(anchor, anchor + "\n    local movie = self.localView and self.localView.movie\n"
             "    manual = manual or (movie and movie.id == self.nId)")
        anchor = '                print("[LocalGacha] replay", self.nId, self.localView.manualReplayId == self.nId)'
        swap(anchor, "                if self.localView.movie then return clickPoolReplay(self) end\n" + anchor)
        for name in ("OnDisable", "OnClose"):
            anchor = f"function tbClass:{name}()\n"
            swap(anchor, anchor + "    stopPoolMovie(self)\n")
        anchor = "        self.pCurrentRes:OnHide()\n        WidgetUtils.Collapsed(self.pCurrentRes)"
        swap(anchor, "        stopPoolMovie(self)\n" + anchor)
        anchor = "    self.nDelayReStartTimer = UE4.Timer.Add(0.1, function()"
        swap(anchor, "    local priorMovie = self.localView and self.localView.movie\n" + anchor)
        anchor = "            elseif cfg == self:GetLinkCfg() then\n                showPoolMedia"
        swap(anchor, anchor.replace("elseif cfg", "elseif priorMovie == self.localView.movie and cfg"))
    else:
        swap("function tbClass:OnShow(cfg, realCfg)", "function tbClass:OnShow(cfg, realCfg, localIntro)")
        test = "self.sCoverPath and Gacha.IsPlayMedia(cfg.nId)" if target == ROLE else "cfg.sWeaponSpine"
        swap(f"    if {test} then", f"    if localIntro then\n        localIntro(self)\n    elseif {test} then")
    return text


def fragments(mods):
    if not any("game.movies" in m.manifest["capabilities"] for m in mods):
        return {}
    owner = provider(mods)
    code = (NATIVE / "movie_api.inc.lua").read_text(encoding="utf-8")
    code = code.replace("__MOVIE_ROWS__", core._literal(catalog()))
    code = code.replace("__SCENE_ROWS__", core._literal(scenes()))
    code = code.replace("__MOVIE_PROVIDER__", core._literal(owner) if owner else "nil")
    parts = {"adapters/movies/movie_api.inc.lua": code}
    if owner:
        parts["adapters/movies/pool_movies.inc.lua"] = (NATIVE / "pool_movies.inc.lua").read_text(encoding="utf-8")
    return parts


def extend(result, mods):
    parts = fragments(mods)
    if not parts:
        return result
    sources = {GACHA: parts["adapters/movies/movie_api.inc.lua"]}
    if "adapters/movies/pool_movies.inc.lua" in parts:
        sources.update({SCREEN: parts["adapters/movies/pool_movies.inc.lua"], ROLE: "", WEAPON: ""})
    for target, source in sources.items():
        if target in (GACHA, SCREEN):
            if target not in result:
                raise core.SDKError(f"缺少卡池适配目标 {target}")
            group, previous = result[target]
        else:
            if target in result:
                raise core.SDKError(f"卡池组件已被其他适配占用 {target}")
            group, previous = "pools", None
        result[target] = (group + "+movies", partial(_compose, target, previous, source))
    return result
