"""Optional local QA with an existing readable client tree. All assembly stays in RAM."""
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


def assemble(source: Path):
    if not (native.CLIENT_PATCH / "build_client_scripts.py").is_file():
        raise core.SDKError("完整联测需要工作区里的 ClientPatch 构建工具。便携包可直接使用 native 预览。")
    sys.path.insert(0, str(native.CLIENT_PATCH))
    from build_client_scripts import transforms

    mods = core.load_project([core.SDK_ROOT / "examples" / name for name in ("season_browser", "hello")])
    base = transforms()
    candidate = native.extend_transforms(base, mods)
    changed = {path for path, patch in candidate.items() if patch != base[path]}
    if changed != {native.ONLINE, native.LOGIC}:
        raise core.SDKError("变更范围与预期不符")
    lua = core.make_lua()
    outputs = {}
    with redirect_stdout(io.StringIO()):
        for name, (_, transform) in candidate.items():
            raw = (source / name).read_text(encoding="utf-8-sig")
            text = transform(raw)
            core.check_lua(lua, text, "@" + name)
            outputs[name] = text
    preview = native.render_adapters(mods)
    menu, history = native._edits(mods)
    for edit in (menu, history):
        body = outputs[edit.target]
        if not body.startswith(edit.prefix) or body.count(edit.replacement) != 1:
            raise core.SDKError(f"合成位置异常 {edit.target}")
        if preview[edit.adapter] != edit.prefix + edit.replacement:
            raise core.SDKError(f"预览片段与合成结果不符 {edit.adapter}")
    print(f"已在内存中合成并编译 {len(outputs)} 个 Lua 脚本，两个预览片段均与合成结果相符。")
    return outputs, menu.prefix, preview[native.HISTORY]


def replay(source: Path, review: Path, outputs: dict[str, str], prefix: str, history: str):
    # The project's existing replay module parses CLI arguments at import time.
    spec = importlib.util.spec_from_file_location("native_review", review / "review.py")
    harness = importlib.util.module_from_spec(spec)
    saved = sys.argv
    try:
        sys.argv = [str(review / "review.py"), "--client", str(source)]
        spec.loader.exec_module(harness)
    finally:
        sys.argv = saved

    class MemoryReview:
        def __truediv__(self, name):
            return SimpleNamespace(exists=lambda: name in outputs, read_text=lambda encoding: outputs[name])

    # The old harness extracts only the local section of Online.lua. Include
    # the factory that now precedes the client's own file-level locals as well.
    extract = harness.part

    def with_factory(text, start, end):
        snippet = extract(text, start, end)
        if text is outputs[native.ONLINE] and start.startswith("-- Local client capability"):
            return prefix + snippet
        return snippet

    harness.part = with_factory
    scenario = (HERE / "verify_widgets.lua").read_text(encoding="utf-8")

    def cross(lua):
        lua.execute(history, name="@history.lua")
        lua.execute(scenario, name="@verify_widgets.lua")

    for mobile in (False, True):
        result = harness.run_case(MemoryReview(), True, mobile=mobile, cross=cross)
        if result != {"extraRequests": 0, "selected": 23}:
            raise core.SDKError(f"原生控件回放失败 {result}")
        print(f"{'触屏' if mobile else '桌面'}控件回放通过。浏览额外请求 0，仍选中第 23 期。")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="已有明文 Game/Content/Script 目录")
    parser.add_argument("--review", type=Path, help="可选，可信的 native_review 回放工具目录")
    args = parser.parse_args()
    try:
        source = args.source.resolve()
        output = assemble(source)
        if args.review:
            replay(source, args.review.resolve(), *output)
    except (ImportError, OSError, ValueError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="backslashreplace")
    main()
