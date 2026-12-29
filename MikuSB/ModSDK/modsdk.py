"""Run from any directory. Project and output arguments are relative to the caller."""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import sys

import modsdk_core as core
import modsdk_debug
import modsdk_native
import modsdk_preview


def new(args):
    folder = args.folder.resolve()
    name = args.name if args.name is not None else folder.name
    template = core.SDK_ROOT / "examples" / args.template
    manifest = json.loads((template / "manifest.json").read_text(encoding="utf-8"))
    manifest.update(id=args.id if args.id is not None else folder.name, name=name, version="0.1.0")
    core.validate_manifest(manifest)
    source = core.read_local(template, manifest["entry"])
    settings = json.loads((core.SDK_ROOT / ".luarc.json").read_text(encoding="utf-8"))
    settings.pop("workspace.ignoreDir", None)
    settings["workspace.library"] = [(core.SDK_ROOT / "types").as_posix()]
    schema = (core.SDK_ROOT / "schema" / "manifest.schema.json").as_uri()
    editor = {"json.schemas": [{"fileMatch": ["**/manifest.json"], "url": schema}]}
    files = {
        "manifest.json": json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
        "main.lua": source,
        ".luarc.json": json.dumps(settings, ensure_ascii=False, indent=2) + "\n",
        ".vscode/settings.json": json.dumps(editor, ensure_ascii=False, indent=2) + "\n",
    }
    try:
        folder.mkdir(parents=True)
    except FileExistsError as exc:
        raise core.SDKError(f"目录已存在，请指定一个新目录 {folder}") from exc
    (folder / ".vscode").mkdir()
    for filename, content in files.items():
        with (folder / filename).open("x", encoding="utf-8", newline="\n") as out:
            out.write(content)
    print(f"已创建 {manifest['id']}  ·  {name}\n{folder}")
    # Produce a command that also works without Python on PATH in the portable kit.
    def quote(path):
        return "'" + str(path).replace("'", "''") + "'"
    runner = core.SDK_ROOT / "modsdk.cmd"
    command = quote(runner) if runner.is_file() else f"{quote(sys.executable)} -B -X utf8 {quote(Path(__file__).resolve())}"
    print(f"PowerShell 预览  & {command} debug {quote(folder)}")
    return 0


def check(args):
    mods = core.load_project(args.paths)
    if args.json:
        print(json.dumps({"ok": True, "sdk": core.VERSION, "api": core.API_VERSION,
                          "mods": [mod.manifest for mod in mods]}, ensure_ascii=False))
    else:
        for mod in mods:
            meta = mod.manifest
            print(f"通过  {meta['id']} {meta['version']}  ·  {meta['name']}  ·  {meta['entry']}")
        print(f"共检查 {len(mods)} 个清单和 Lua 5.3 入口。未执行 Mod 代码。")
    return 0


def build(args):
    path = args.out
    if path.suffix.lower() != ".lua":
        raise core.SDKError("--out 需要一个新的 .lua 文件名")
    mods = core.load_project(args.paths)
    source = core.render_bundle(mods)
    path.parent.mkdir(parents=True, exist_ok=True)
    try:
        with path.open("x", encoding="utf-8", newline="\n") as stream:
            stream.write(source)
    except FileExistsError as exc:
        raise core.SDKError(f"输出已存在，请选择新文件 {path}") from exc
    print(f"已合并 {len(mods)} 个 Mod 到 {path.resolve()}。仅生成 Lua 源码。")
    return 0


def doctor(args):
    lua = core.make_lua()
    runtime = lua.execute(core.RUNTIME.read_text(encoding="utf-8"), mode="t")
    if not callable(runtime.new):
        raise core.SDKError("运行时缺少 new 入口")
    print(f"本地 Mod SDK {core.VERSION}  ·  API {core.API_VERSION}")
    print(f"Python {sys.version.split()[0]}  ·  {sys.executable}")
    print(f"{lua.eval('_VERSION')}  ·  {core._lua53().__file__}")
    print("能力  " + "、".join(core.CAPABILITIES))
    print("运行时已就绪。")
    return 0


def main(argv=None):
    parser = argparse.ArgumentParser(prog="modsdk.py", description="本地 Lua Mod SDK · 创建、检查、预览与构建")
    parser.add_argument("--version", action="version", version=f"%(prog)s {core.VERSION} / API {core.API_VERSION}")
    commands = parser.add_subparsers(required=True, title="命令", dest="command")
    commands.add_parser("doctor", help="检查本机 Lua 运行库").set_defaults(run=doctor)
    create = commands.add_parser("new", help="创建示例工程和编辑器类型配置")
    create.add_argument("folder", type=Path, help="新工程目录，默认取末级目录名作为 ID 和显示名")
    create.add_argument("--id", help="稳定的扩展 ID，例如 local.demo")
    create.add_argument("--name", help="显示名")
    create.add_argument("--template", choices=("hello", "season_browser", "custom_tab"), default="hello", help="选择示例模板")
    create.set_defaults(run=new)
    verify = commands.add_parser("check", help="检查清单、重复 ID、能力声明和 Lua 语法")
    verify.add_argument("paths", type=Path, nargs="+", metavar="目录")
    verify.add_argument("--json", action="store_true", help="输出 JSON 报告")
    verify.set_defaults(run=check)
    modsdk_debug.add_parser(commands)
    modsdk_preview.add_parser(commands)
    build_cmd = commands.add_parser("build", help="生成只依赖宿主的单份 Lua 源码")
    build_cmd.add_argument("paths", type=Path, nargs="+", metavar="目录")
    build_cmd.add_argument("--out", type=Path, required=True, help="新的 .lua 文件")
    build_cmd.set_defaults(run=build)
    modsdk_native.add_parser(commands)
    args = parser.parse_args(argv)
    try:
        return args.run(args)
    except (core.SDKError, OSError, UnicodeError) as exc:
        if getattr(args, "json", False):
            print(json.dumps({"ok": False, "error": str(exc)}, ensure_ascii=False))
        else:
            print(f"错误  {exc}", file=sys.stderr)
        return 1
    except KeyboardInterrupt:
        return 130


if __name__ == "__main__":
    # Windows pipes may otherwise inherit a legacy code page and corrupt JSON.
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="backslashreplace")
    sys.exit(main())
