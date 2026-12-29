"""Build the optional Windows x64 offline kit from pre-fetched, pinned inputs."""
from __future__ import annotations

import argparse
from hashlib import sha256
from pathlib import Path
import sys
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

SDK = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SDK))
from modsdk_core import VERSION

# https://www.python.org/downloads/release/python-31317/ (x64 embeddable package)
PYTHON_SHA = "9e35319bffedab8b36ad44d8f377cb4f1733bcec257a0b6d04d94f01486ddb38"
LUPA_FILES = {
    "lupa/__init__.py": "0ffWWbu7gE5Yz46ttkgGCYWNuGgBd_S-6BmS-lWm640",
    "lupa/version.py": "m9pgJUH5CV3r6jnXV2LyxpdJFAwrGQHJacGa5WQGID0",
    "lupa/lua53.cp313-win_amd64.pyd": "Ulg5-EsFYW-FuGmdustCRZUyyuUYEhpC0RVN67C7euM",
    "lupa-2.9.dist-info/licenses/LICENSE.txt": "voW_Xgot6luR5fNKVcDkOuyOwp9PpbWFjmcntgoA8iw",
}
KIT = f"SnowModSDK-{VERSION}-win-x64"
SDK_FILES = (
    "README.md", ".luarc.json", "ModSDK.code-workspace", "requirements.txt", "runtime.lua",
    "modsdk.py", "modsdk_core.py", "modsdk_native.py", "modsdk_debug.py", "modsdk_preview.py", "modsdk_routes.py",
    "modsdk_movies.py", "native/movies.json", "native/scenes.json", "native/verify_movies.lua", "native/verify_riki.lua",
    "mods/cg_gallery/main.lua", "mods/cg_gallery/manifest.json",
    "schema/manifest.schema.json", "types/SnowSDK.lua",
    "native/verify_client.py", "native/verify_widgets.lua", "native/verify_center.py", "native/verify_center_widgets.lua",
    "native/verify_canvas.lua", "tools/season_links.py",
    "mods/solo_center/main.lua", "mods/solo_center/manifest.json",
)
EXTRA_FILES = ("docs/*.md", "tests/test_*.py", "native/*.inc.lua",
               "ui/solo_center/*.js", "ui/solo_center/*.css", "ui/solo_center/*.html", "ui/solo_center/*.md")
ADAPTERS = ("native_menu.inc.lua", "history/history.lua")


def collect(python_zip: Path, libs: Path):
    from base64 import urlsafe_b64encode
    from io import BytesIO
    data = python_zip.read_bytes()
    if sha256(data).hexdigest() != PYTHON_SHA:
        raise ValueError("需要校验通过的 python-3.13.17-embed-amd64.zip")
    files = {}
    with ZipFile(BytesIO(data)) as src:
        for name in src.namelist():
            files["Runtime/" + name] = src.read(name)
    files["Runtime/python313._pth"] = b"python313.zip\r\n.\r\n..\\ModSDK\r\n"
    for name, expected in LUPA_FILES.items():
        content = (libs / name).read_bytes()
        if urlsafe_b64encode(sha256(content).digest()).decode().rstrip("=") != expected:
            raise ValueError("Lupa 2.9 cp313-win_amd64 校验失败 " + name)
        files["Runtime/" + name] = content
    for name in SDK_FILES:
        files["ModSDK/" + name] = (SDK / name).read_bytes()
    for template in ("hello", "season_browser", "custom_tab"):
        for name in ("main.lua", "manifest.json"):
            rel = f"examples/{template}/{name}"
            files["ModSDK/" + rel] = (SDK / rel).read_bytes()
    for name in ("default", "edge", "empty"):
        rel = f"fixtures/{name}.json"
        files["ModSDK/" + rel] = (SDK / rel).read_bytes()
    for pattern in EXTRA_FILES:
        for path in SDK.glob(pattern):
            files["ModSDK/" + path.relative_to(SDK).as_posix()] = path.read_bytes()
    for name in ADAPTERS:
        rel = "ClientPatch/adapters/" + name
        files[rel] = (SDK.parent / rel).read_bytes()
    files["LICENSE"] = (SDK.parent / "LICENSE").read_bytes()
    files["Demo.cmd"] = (
        '@echo off\r\nsetlocal\r\n'
        '"%~dp0Runtime\\python.exe" -B -X utf8 "%~dp0ModSDK\\modsdk.py" debug '
        '"%~dp0ModSDK\\examples\\season_browser" "%~dp0ModSDK\\examples\\hello"\r\n'
        'if errorlevel 1 pause\r\n'
    ).encode("ascii")
    files["ModSDK/modsdk.cmd"] = (
        '@echo off\r\nsetlocal\r\n'
        '"%~dp0..\\Runtime\\python.exe" -B -X utf8 "%~dp0modsdk.py" %*\r\n'
        'exit /b %errorlevel%\r\n'
    ).encode("ascii")
    files["Center.cmd"] = (
        '@echo off\r\nsetlocal\r\n'
        '"%~dp0Runtime\\python.exe" -B -X utf8 "%~dp0ModSDK\\modsdk.py" debug '
        '"%~dp0ModSDK\\mods\\solo_center" "%~dp0ModSDK\\examples\\season_browser" "%~dp0ModSDK\\mods\\cg_gallery"\r\n'
        'if errorlevel 1 pause\r\n'
    ).encode("ascii")
    files["START-HERE.md"] = (
        f"# Lua Mod SDK {VERSION} · Windows x64\n\n"
        "先解压整个目录，双击 Center.cmd，输入 1 进入单机中心的离线调试菜单。"
        "输入 group 4 直接打开 CG 鉴赏。调试器仅模拟播放，完整流程见 [影片和模组开关](ModSDK/docs/Movies.md)。"
        "回到中心输入 group 5 管理启停。要体验一个模组提供两个独立功能，请看[自定义分类](ModSDK/examples/custom_tab/main.lua)。"
        "也可以双击 Demo.cmd，在终端依次输入 1、1、1 查看示例活动。"
        "输入 back 返回，quit 退出。示例使用合成的离线数据。\n\n"
        "用 VS Code 打开 [ModSDK.code-workspace](ModSDK/ModSDK.code-workspace)。"
        "在 ModSDK 目录的 PowerShell 中运行下列命令。\n\n"
        "~~~powershell\n.\\modsdk.cmd doctor\n.\\modsdk.cmd new my.first --name 我的菜单\n"
        ".\\modsdk.cmd debug my.first\n"
        ".\\modsdk.cmd new my.tools --template custom_tab --name 我的工具\n"
        ".\\modsdk.cmd debug mods/solo_center my.tools\n~~~\n\n"
        "文档中的 python modsdk.py 可替换为 .\\modsdk.cmd。"
        "见[单机中心](ModSDK/docs/Center.md)、[完整指南](ModSDK/README.md)、[中文 API](ModSDK/docs/API.md)和[调试指南](ModSDK/docs/Debug.md)。\n\n"
        "工具不会自动安装到游戏目录。调试时只运行信任的本地脚本。保留三个同级文件夹，"
        "不需要安装 Python。Runtime 包含 [CPython 3.13.17](https://www.python.org/downloads/release/python-31317/) "
        "和 Lupa 2.9 的 Lua 5.3 运行库。"
        "许可见 [Python](Runtime/LICENSE.txt)、[Lupa 和 Lua](Runtime/lupa-2.9.dist-info/licenses/LICENSE.txt) "
        "与[本地项目](LICENSE)。\n"
    ).encode("utf-8")
    return files


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--python-zip", required=True, type=Path)
    p.add_argument("--libs", required=True, type=Path, help="Root of the extracted Lupa wheel")
    p.add_argument("--out", required=True, type=Path, help="Directory for a new ZIP")
    args = p.parse_args()
    files = collect(args.python_zip, args.libs)
    files["SHA256SUMS.txt"] = "".join(f"{sha256(files[n]).hexdigest()}  {n}\n" for n in sorted(files)).encode()
    args.out.mkdir(exist_ok=True, parents=True)
    archive = args.out / (KIT + ".zip")
    with ZipFile(archive, "x") as output:
        for name in sorted(files):
            item = ZipInfo(KIT + "/" + name, date_time=(2026, 12, 27, 0, 0, 0))
            item.compress_type = ZIP_DEFLATED
            output.writestr(item, files[name], compresslevel=9)
    print(archive, len(files), "files", sha256(archive.read_bytes()).hexdigest())


if __name__ == "__main__":
    main()
