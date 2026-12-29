"""In-memory build and native widget replay for the opt-in solo center."""
from __future__ import annotations

import argparse
from contextlib import redirect_stdout
import importlib.util
import io
from pathlib import Path
import sys
from types import SimpleNamespace

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE.parent))

import modsdk_core as core
import modsdk_native as native


def assemble(source: Path, extra=()):
    sys.path.insert(0, str(native.CLIENT_PATCH))
    from build_client_scripts import transforms

    mods = core.load_project([core.SDK_ROOT / "mods/solo_center", core.SDK_ROOT / "examples/season_browser", *extra])
    base = transforms()
    candidate = native.extend_transforms(base, mods)
    changed = {name for name, step in candidate.items() if step != base.get(name)}
    expected, added = {native.ONLINE, native.LOGIC}, set()
    import modsdk_movies as movies
    if any("game.movies" in mod.manifest["capabilities"] for mod in mods):
        expected.add(movies.GACHA)
    if movies.provider(mods):
        added.update((movies.ROLE, movies.WEAPON))
        expected.update((movies.SCREEN, *added))
    if changed != expected or set(base) | added != set(candidate):
        raise core.SDKError(f"单机中心变换范围与预期不符 {sorted(changed)}")
    outputs = {}
    lua = core.make_lua()
    with redirect_stdout(io.StringIO()):
        for name, (_, transform) in candidate.items():
            body = transform((source / name).read_text(encoding="utf-8-sig"))
            core.check_lua(lua, body, "@" + name)
            outputs[name] = body
    preview = native.render_adapters(mods)
    menu, history = native._edits(mods)
    parts = movies.fragments(mods)
    if set(preview) != {menu.adapter, history.adapter, *parts}:
        raise core.SDKError(f"单机中心预览范围与预期不符 {sorted(preview)}")
    for edit in (menu, history):
        body = outputs[edit.target]
        if not body.startswith(edit.prefix) or body.count(edit.replacement) != 1:
            raise core.SDKError(f"单机中心合成位置异常 {edit.target}")
        if preview[edit.adapter] != edit.prefix + edit.replacement:
            raise core.SDKError(f"单机中心预览与合成结果不符 {edit.adapter}")
    for path, code in parts.items():
        target = movies.GACHA if path.endswith("movie_api.inc.lua") else movies.SCREEN
        if outputs[target].count(code) != 1 or preview[path] != code:
            raise core.SDKError(f"影片适配预览与合成结果不符 {path}")
    print(f"单机中心已在内存合成，{len(outputs)} 个 Lua 脚本编译通过，{len(preview)} 个预览片段均匹配。")
    return outputs, menu.prefix, history.replacement


def replay(source: Path, review: Path, outputs: dict[str, str], prefix: str, history: str, movies=False):
    # The maintained offline harness parses its arguments on import. It only
    # needs an in-memory path facade when running an individual UI case.
    path = review / "review.py"
    spec = importlib.util.spec_from_file_location("center_review", path)
    harness = importlib.util.module_from_spec(spec)
    saved = sys.argv
    try:
        sys.argv = [str(path), "--client", str(source)]
        spec.loader.exec_module(harness)
    finally:
        sys.argv = saved

    class MemoryReview:
        def __truediv__(self, name):
            return SimpleNamespace(exists=lambda: name in outputs, read_text=lambda encoding: outputs[name])

    extract = harness.part

    def with_factory(text, start, end):
        snippet = extract(text, start, end)
        if text is outputs[native.ONLINE] and start.startswith("-- Local client capability"):
            return prefix + snippet
        return snippet

    harness.part = with_factory
    # The current-period accessor must share the history chunk's offlinePeriod local.
    current = extract(outputs[native.LOGIC], "function DLC_Logic.GetCurConf()",
                      "function DLC_Logic.GetCurFormerActID()")
    device_back = extract(harness.raw("UMG/UI.lua"), "function UI.GamepadDeviceBack()", "function UI.OpenExitUI()")
    load_widget = extract(harness.raw("Misc/UE4.lua"), "function LoadWidget(InPath)", "function GoToMainLevel(")
    search_field = (HERE / "search_field.inc.lua").read_text(encoding="utf-8")
    scenario = (HERE / "verify_center_widgets.lua").read_text(encoding="utf-8")
    canvas = (HERE / "verify_canvas.lua").read_text(encoding="utf-8")

    if movies:
        gacha = outputs["Gacha/Gacha.lua"]
        api = extract(gacha, "function Gacha.GetMediaPath(", "function Gacha.CollectNewPoolRes()")
        api += "\n" + extract(gacha, "-- Generated from the local inventory.", "function Gacha.PullOpenTime()")
        movie_test = (HERE / "verify_movies.lua").read_text(encoding="utf-8")
        archive_test = (HERE / "verify_riki.lua").read_text(encoding="utf-8")
        music = extract(harness.raw("UMG/UI.lua"), "function UI.PlayMusicByName(uiName)", "function UI.SnapShoot(")
        skin = extract(harness.raw("Preview/PreviewMain.lua"), "function PreviewMain.IsSkinMain()", "local sNewSceneKey")

    def cross(lua):
        lua.execute(history + "\n" + current, name="@center-history.lua")
        lua.globals().Edit = lua.execute(harness.raw("UMG/Edit/umg_edit.lua"), name="@umg_edit.lua")
        lua.execute("local EnquireExit = false\n" + device_back, name="@UI.lua:OnDeviceBack")
        lua.globals().nativeLoadWidget = lua.execute(
            "local LoadWidget\n" + load_widget + "\nreturn LoadWidget", name="@UE4.lua:LoadWidget")
        lua.globals().testSearchField = lua.execute(search_field + "\nreturn mountSearch", name="@search_field.inc.lua")
        lua.globals().legacyMode = renderer == "分级兼容"
        lua.globals().canvasFailure = renderer == "画布中断回退"
        if movies:
            lua.execute("Gacha = Gacha or {}\n" + api, name="@Gacha.lua:movies")
            lua.execute(music, name="@UI.lua:PlayMusicByName")
            lua.execute("PreviewMain=PreviewMain or {}\n" + skin, name="@PreviewMain.lua:IsSkinMain")
            lua.globals().RikiMain = lua.execute(harness.raw("UMG/riki/umg_riki_main.lua"), name="@umg_riki_main.lua")
            lua.globals().archiveReplay = lua.execute(archive_test, name="@verify_riki.lua")
            lua.globals().movieReplay = lua.execute(movie_test, name="@verify_movies.lua")
        if renderer in ("自绘窗口", "画布中断回退", "CG 鉴赏"):
            lua.globals().canvasReplay = lua.execute(canvas, name="@verify_canvas.lua")
        lua.execute(scenario, name="@verify_center_widgets.lua")

    renderers = ("CG 鉴赏",) if movies else ("多行列表", "分级兼容", "画布中断回退", "自绘窗口")
    for renderer in renderers:
        for mobile in (False, True):
            mode = ("触屏" if mobile else "桌面") + renderer
            result = harness.run_case(MemoryReview(), True, mobile=mobile, cross=cross)
            if result != {"extraRequests": 0, "selected": 23, "writes": 0, "shop": 0 if movies else 23}:
                raise core.SDKError(f"单机中心{mode}回放失败 {result}")
            print(f"{mode}及同窗输入组件通过。浏览额外请求 0，选期写入 0，仍选中第 23 期。")
            if movies:
                print("通过 33 部武器影片重播、19 组角色对照、97 个过场文件与 24 组过场切换。")
                print("已模拟延迟打开、超时重试、全屏时调整窗口、取消音效和返回片库。")
                print("通过原生大厅选曲、自选曲、互动皮肤、禁用切换和中断过场恢复。")
                print("通过图鉴首页直达、停用、遮挡避让、返回与图鉴音乐恢复。")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="已有明文 Game/Content/Script 目录")
    parser.add_argument("--review", type=Path, help="可选，可信的 native_review 回放工具目录")
    parser.add_argument("--movies", action="store_true", help="合成 CG 模组，回放鉴赏、版本切换和模组管理")
    args = parser.parse_args()
    try:
        source = args.source.resolve()
        output = assemble(source, [core.SDK_ROOT / "mods/cg_gallery"] if args.movies else [])
        if args.review:
            replay(source, args.review.resolve(), *output, movies=args.movies)
    except (ImportError, OSError, ValueError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="backslashreplace")
    main()
