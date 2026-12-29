"""Local Mod SDK. Validate explicitly selected projects and assemble Lua 5.3 source."""
from __future__ import annotations

from dataclasses import dataclass
import importlib
import json
from pathlib import Path
import re
import sys
from typing import Iterable

SDK_ROOT = Path(__file__).resolve().parent
RUNTIME = SDK_ROOT / "runtime.lua"
VERSION = "0.6.0"
API_VERSION = 1
CAPABILITIES = ("ui.menu", "game.activities", "ui.catalog", "game.catalog", "game.navigation", "game.movies", "game.poolMovies")
FIELDS = {"id", "name", "version", "api", "entry", "capabilities"}
ID = re.compile(r"[a-z][a-z0-9]*(?:[._-][a-z0-9]+)*")
RELEASE = re.compile(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}")
ENTRY = re.compile(r"(?:[a-zA-Z0-9_-]+/)*[a-zA-Z0-9_-]+\.lua")


class SDKError(ValueError):
    """A diagnostic suitable for showing directly to the author."""


@dataclass(frozen=True)
class Mod:
    path: Path
    manifest: dict
    source: str

    @property
    def chunk(self) -> str:
        # Lua's short_src truncates by byte, which can split a UTF-8 folder name.
        return "@" + self.manifest["id"] + "/" + self.manifest["entry"]


def _lua53():
    """Prefer an installed binding. Offline builds may keep it next to the SDK."""
    try:
        return importlib.import_module("lupa.lua53")
    except ImportError as exc:
        reason = str(exc)
    locations = [SDK_ROOT / "vendor"]
    if SDK_ROOT.parent.name == "MikuSB":
        locations.append(SDK_ROOT.parents[1] / "Tools/activity-art-audit/rewards-20261225/validation-libs")
    for folder in locations:
        if not (folder / "lupa").is_dir():
            continue
        sys.path.insert(0, str(folder))
        try:
            return importlib.import_module("lupa.lua53")
        except ImportError as exc:
            reason = str(exc)
        finally:
            sys.path.pop(0)
    raise SDKError(f"此 Python 找不到可用的 lupa.lua53（{reason}）。"
                   f'请在当前虚拟环境运行 python -m pip install -r "{SDK_ROOT / "requirements.txt"}"。')


def make_lua():
    return _lua53().LuaRuntime(unpack_returned_tuples=True, register_eval=False, register_builtins=False)


def _unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise SDKError(f"重复的 JSON 字段 {key!r}")
        result[key] = value
    return result


def validate_manifest(data: dict) -> None:
    if not isinstance(data, dict):
        raise SDKError("清单应为 JSON 对象")
    if missing := FIELDS - data.keys():
        raise SDKError("缺少字段 " + "、".join(sorted(missing)))
    if extra := data.keys() - FIELDS:
        raise SDKError("未知字段 " + "、".join(repr(k) for k in sorted(extra)))
    for field in ("id", "name", "entry", "version"):
        if type(data[field]) is not str:
            raise SDKError(f"{field} 应为字符串")
    if len(data["id"]) > 64 or not ID.fullmatch(data["id"]):
        raise SDKError("id 以小写字母开头，限 64 个字符，字母和数字之间可用单个 . - _ 分隔")
    name = data["name"]
    if (not 1 <= len(name) <= 48 or name != name.strip()
            or re.search(r"[\x00-\x1f\x7f-\x9f\u2028\u2029\ud800-\udfff]", name)):
        raise SDKError("name 须为 1 至 48 个字符的单行名称，不能有首尾空白和控制字符")
    if not RELEASE.fullmatch(data["version"]):
        raise SDKError("version 应为三段数字，如 1.0.0，各段不能有多余前导零")
    if type(data["api"]) is not int or data["api"] != API_VERSION:
        raise SDKError(f"api 必须是整数 {API_VERSION}，当前 SDK {VERSION}")
    if len(data["entry"]) > 160 or not ENTRY.fullmatch(data["entry"]):
        raise SDKError("entry 需为相对的 .lua 文件名，各段仅支持英文字母、数字、_ 和 -，全长不超过 160")
    caps = data["capabilities"]
    if not isinstance(caps, list) or not all(isinstance(c, str) for c in caps):
        raise SDKError("capabilities 应为字符串数组")
    if len(set(caps)) != len(caps):
        raise SDKError("capabilities 不能重复")
    if unknown := set(caps) - set(CAPABILITIES):
        raise SDKError("当前 SDK 不支持能力 " + "、".join(repr(c) for c in sorted(unknown)))
    if "game.poolMovies" in caps and "game.movies" not in caps:
        raise SDKError("game.poolMovies 需要 game.movies")
    if "ui.menu" not in caps:
        raise SDKError("capabilities 缺少 ui.menu")


def read_local(folder: Path, name: str) -> str:
    path = folder / name
    try:
        if not path.resolve().is_relative_to(folder):
            raise SDKError(f"文件位于 Mod 目录之外，已停止读取 {path}")
        return path.read_text(encoding="utf-8-sig")
    except UnicodeDecodeError as exc:
        raise SDKError(f"{path} 需要 UTF-8，字节位置 {exc.start}") from exc
    except (OSError, RuntimeError) as exc:
        raise SDKError(f"无法读取 {path}（{exc}）") from exc


def check_lua(lua, source: str, name: str):
    try:
        return lua.compile(source, name=name, mode="t")
    except _lua53().LuaError as exc:
        raise SDKError(f"Lua 语法错误，{exc}") from exc


def load_project(paths: Iterable[str | Path]) -> list[Mod]:
    """Read only the manifests and named entries. Never run author code here."""
    mods = []
    known = {}
    for path in paths:
        folder = Path(path).resolve()
        if not folder.is_dir():
            raise SDKError(f"找不到 Mod 目录 {folder}")
        try:
            info = json.loads(read_local(folder, "manifest.json"), object_pairs_hook=_unique)
            validate_manifest(info)
        except (ValueError, RecursionError) as exc:
            raise SDKError(f"{folder / 'manifest.json'} · {exc}") from exc
        ident = info["id"]
        if ident in known:
            raise SDKError(f"重复的 Mod ID「{ident}」来自 {known[ident]} 与 {folder}")
        known[ident] = folder
        source = read_local(folder, info["entry"])
        if not source.strip():
            raise SDKError(f"{folder / info['entry']} 入口为空")
        mods.append(Mod(folder, info, source))
    if not mods:
        raise SDKError("请显式指定至少一个 Mod 目录")
    lua = make_lua()
    for mod in mods:
        try:
            check_lua(lua, mod.source, mod.chunk)
        except SDKError as exc:
            raise SDKError(f"{mod.path / mod.manifest['entry']} · {exc}") from exc
    if sum("game.poolMovies" in m.manifest["capabilities"] for m in mods) > 1:
        raise SDKError("一个安装包只允许一个卡池 CG 播放提供方")
    return mods


def build_runtime(lua, mods: list[Mod], host):
    """Give entries stable logical filenames and preserve their original line numbers."""
    runtime = lua.execute(RUNTIME.read_text(encoding="utf-8"), name="@runtime.lua", mode="t")
    instance = runtime.new(host)
    for mod in mods:
        # No newline before the first line of source. _ENV is private to this Mod.
        compile_entry = check_lua(lua, "return function(_ENV, ...) " + mod.source + "\nend", mod.chunk)
        instance.add(instance, lua.table_from(mod.manifest, recursive=True), compile_entry())
    return instance


def _literal(value) -> str:
    """Encode the validated manifest subset, with no interpolation into Lua code."""
    if isinstance(value, dict):
        return "{" + ",".join(f"[{_literal(k)}]={_literal(value[k])}" for k in sorted(value)) + "}"
    if isinstance(value, list):
        return "{" + ",".join(_literal(item) for item in value) + "}"
    return json.dumps(value, ensure_ascii=False)


def render_bundle(mods: list[Mod]) -> str:
    """Produce one Lua source chunk that returns a factory(host), without dynamic loading."""
    parts = [
        f"-- Local Mod SDK {VERSION} / API {API_VERSION}",
        # Author functions in the argument list cannot capture the host or runtime.
        "return (function(entries)",
        "local Runtime = (function()",
        RUNTIME.read_text(encoding="utf-8"),
        "end)()",
        "return function(host)",
        "local instance = Runtime.new(host)",
        "for _, entry in ipairs(entries) do instance:add(entry[1], entry[2]) end",
        "return instance",
        "end",
        "end)({",
    ]
    for mod in mods:
        parts.extend((
            "-- " + mod.manifest["id"] + " / " + mod.manifest["entry"],
            "{" + _literal(mod.manifest) + ", function(_ENV, ...)",
            mod.source,
            "end},",
        ))
    parts.extend(("})", ""))
    result = "\n".join(parts)
    check_lua(make_lua(), result, "@modsdk-bundle.lua")
    return result
