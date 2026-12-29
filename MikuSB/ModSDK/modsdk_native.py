"""Opt-in, source-only bridge for ClientPatch's local solo menu."""
from __future__ import annotations

from dataclasses import dataclass
from functools import partial
from pathlib import Path

import modsdk_core as core
import modsdk_routes as routes

CLIENT_PATCH = core.SDK_ROOT.parent / "ClientPatch"
NATIVE = core.SDK_ROOT / "native"
ONLINE = "Launch/Online/Online.lua"
LOGIC = "DLC/DLC_Logic.lua"
MENU = "adapters/native_menu.inc.lua"
HISTORY = "adapters/history/history.lua"
CENTER = "snow.center"
CANVAS_FRAGMENTS = ("catalog_simple", "search_field", "canvas", "season_images", "season_art", "season_stories",
                    "season_links", "season_pools", "season_preview", "season_gallery", "season_picker",
                    "reader", "movie_player", "catalog_custom")


def _fragment(name: str) -> str:
    return (NATIVE / (name + ".inc.lua")).read_text(encoding="utf-8")


def _once(text: str, anchor: str, replacement: str) -> str:
    count = text.count(anchor)
    if count != 1:
        raise core.SDKError(f"原生适配定位失败，预期匹配 1 处，实际 {count} 处。请检查版本或重复合入。"
                            f"定位内容 {anchor[:72]!r}")
    return text.replace(anchor, replacement, 1)


@dataclass(frozen=True)
class _Edit:
    target: str
    adapter: str
    original: str
    replacement: str
    prefix: str = ""

    def apply(self, previous, text: str) -> str:
        # Match the complete, unmodified local adapter after the existing builder.
        # Put the factory before *all* client locals, outside the menu's scope.
        return self.prefix + _once(previous(text), self.original, self.replacement)


def _edits(mods: list[core.Mod]) -> list[_Edit]:
    if not mods:
        return []
    menu = (CLIENT_PATCH / MENU).read_text(encoding="utf-8-sig")
    history = (CLIENT_PATCH / HISTORY).read_text(encoding="utf-8-sig")
    host = _fragment("host")
    activities = _fragment("activities")
    prefix = "local makeModFactory = function()\n" + core.render_bundle(mods) + "\nend\n\n"

    capabilities = {cap for mod in mods for cap in mod.manifest["capabilities"]}
    has_data = bool(capabilities & {"game.catalog", "game.navigation"})
    has_center = any(m.manifest["id"] == CENTER and "ui.catalog" in m.manifest["capabilities"] for m in mods)
    patched = routes.adapt_menu(menu) if has_data else menu
    if has_data:
        host += "\n" + _fragment("routes")
    # Lists, articles and selectors share the same native renderer. Mods
    # still need to declare ui.catalog to use the catalog API themselves.
    for name in (*CANVAS_FRAGMENTS, "catalog_native", "pages"):
        host += "\n" + _fragment(name)
    invalidate = "function menu.Invalidate()\n"
    patched = _once(patched, invalidate, "local modRuntime\n\n" + invalidate)
    cleared = "    if not advertised then return end\n"
    patched = _once(patched, cleared, "    if menu.ClearArchiveShortcut then menu.ClearArchiveShortcut() end\n"
                    "    if menu.CloseModCatalog then menu.CloseModCatalog() end\n"
                    "    if modRuntime then modRuntime:reset() end\n" + cleared)
    open_menu = "function menu.Open()\n"
    if has_center:
        patched = _once(patched, 'sName = "单机玩法"', 'sName = "单机中心"')
        patched = _once(patched, open_menu, host + "\nfunction menu.OpenClassic()\n")
        patched += "\n" + _fragment("center_entry") + "\n" + _fragment("lobby")
    else:
        patched = _once(patched, open_menu, host + "\n" + open_menu)
    if "game.movies" in capabilities:
        patched += "\n" + _fragment("riki_entry")
    choose = '    menu.Choose("单机玩法 · 选择后点确定", rows, function(_, row)'
    patched = _once(patched, choose, '    local ok, reason = pcall(appendMods, rows)\n'
                    '    if not ok then modHost.log("error", "native", reason) end\n'
                    + choose.replace('    menu.Choose(', '    return menu.Choose('))

    open_history = "function DLC_Logic.OpenOfflineHistory()\n"
    snapshot = _once(history, open_history, activities + "\n" + open_history)
    if has_data:
        snapshot = routes.adapt_history(snapshot)
    return [_Edit(ONLINE, MENU, menu, patched, prefix), _Edit(LOGIC, HISTORY, history, snapshot)]


def extend_transforms(transforms: dict, mods: list[core.Mod]) -> dict:
    """Compose the local adapters without adding or changing any widget assets."""
    result = transforms.copy()
    for edit in _edits(mods):
        if edit.target not in result:
            raise core.SDKError(f"缺少原生适配目标 {edit.target}")
        group, previous = result[edit.target]
        result[edit.target] = (group + "+modsdk", partial(edit.apply, previous))
    import modsdk_movies
    return modsdk_movies.extend(result, mods)


def render_adapters(mods: list[core.Mod]) -> dict[str, str]:
    """Generate only the local fragments. No original client sources are needed."""
    if not mods:
        return {}
    lua = core.make_lua()
    result = {}
    for edit in _edits(mods):
        source = edit.prefix + edit.replacement
        core.check_lua(lua, source, "@" + edit.adapter)
        result[edit.adapter] = source
    import modsdk_movies
    for path, code in modsdk_movies.fragments(mods).items():
        core.check_lua(lua, code, "@" + path)
        result[path] = code
    return result


def run(args) -> int:
    out = args.out.resolve()
    if out.is_relative_to(CLIENT_PATCH.resolve()):
        raise core.SDKError("请在 ClientPatch 以外指定全新源码预览目录。")
    sources = render_adapters(core.load_project(args.mods))
    try:
        out.mkdir(parents=True, exist_ok=False)
    except FileExistsError as exc:
        raise core.SDKError(f"输出已存在，请指定全新目录 {out}") from exc
    for name, source in sources.items():
        path = out / name
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open("x", encoding="utf-8", newline="\n") as stream:
            stream.write(source)
    print(f"已生成 {len(sources)} 份原生适配源码预览到 {out}。未安装或打包。")
    return 0


def add_parser(subparsers) -> None:
    parser = subparsers.add_parser("native", help="在全新目录预览单机玩法适配源码")
    parser.add_argument("mods", type=Path, nargs="+", metavar="MODDIR", help="显式选用的可信 Mod 目录")
    parser.add_argument("--out", type=Path, required=True, help="尚不存在的源码预览目录")
    parser.set_defaults(run=run)
