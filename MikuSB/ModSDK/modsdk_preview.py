"""Render a trusted Mod's first catalog as a self-contained browser preview."""
from __future__ import annotations

from base64 import b64encode
from html import escape
import json
from pathlib import Path
import re

import modsdk_core as core
import modsdk_debug as debug

UI = core.SDK_ROOT / "ui" / "solo_center"


def add_parser(commands):
    parser = commands.add_parser("preview", help="运行可信 Mod，导出可交互的离线目录 HTML")
    parser.add_argument("paths", type=Path, nargs="+", metavar="目录", help="按顺序加载的 Mod 目录")
    parser.add_argument("--out", type=Path, required=True, help="新的 .html 文件")
    parser.add_argument("--fixture", type=Path, default=debug.DEFAULT_FIXTURE, help="沿用 debug 的活动样本")
    parser.add_argument("--menu", type=int, default=1, help="选择初始菜单的第几项，默认 1")
    parser.add_argument("--movie-icons", type=Path, help="可选的本机 WebP 缩略图目录，按物品四段编号命名")
    parser.set_defaults(run=run, trace=False, breakpoints=())


def read_catalog(args):
    transcript = debug.Transcript(as_json=True)
    preview = debug.Preview(args, transcript)
    try:
        preview.reload()
        if not transcript.failed:
            preview.execute(str(args.menu))
        page = preview.page
    finally:
        preview.close()
    if transcript.failed:
        error = next(event["text"] for event in transcript.events
                     if event.get("level") == "error" or event["event"] == "error")
        raise core.SDKError(f"运行 Mod 失败。{error}")
    if not page or page["kind"] != "catalog":
        raise core.SDKError(f"菜单第 {args.menu} 项没有打开目录。请用 --menu 选择调用 SDK.UI.showCatalog 的入口，"
                            "普通列表和详情可用 debug 预览。")
    return page


def movie_icons(folder: Path) -> dict[str, str]:
    import modsdk_movies
    folder = folder.resolve()
    if not folder.is_dir():
        raise core.SDKError("找不到本机影片缩略图目录")
    result = {}
    for row in modsdk_movies.catalog():
        item = row.get("posterItem") or row["item"]
        filename = "-".join(map(str, item)) + ".webp"
        source = folder / filename
        if not source.is_file():
            continue
        if source.resolve().parent != folder or source.stat().st_size > 100_000:
            raise core.SDKError(f"缩略图超出目录或大于 100 KB，无法使用 {filename}")
        data = source.read_bytes()
        if data[:4] != b"RIFF" or data[8:12] != b"WEBP":
            raise core.SDKError(f"需要 WebP 缩略图 {filename}")
        result[row["id"]] = "data:image/webp;base64," + b64encode(data).decode("ascii")
        if row.get("alt"):
            result[row["id"] + "_a"] = result[row["id"]]
    return result


def catalog_json(page, icons=None):
    # Only renderer-facing data is portable. Do not serialize a transcript,
    # debug state, Lua callback arguments or arbitrary properties.
    data = {key: page[key] for key in ("kind", "title", "group", "index", "query")}
    data["groups"] = []
    for group in page["groups"]:
        entry = {key: group[key] for key in ("label", "short", "empty") if group.get(key) is not None}
        if group.get("direct") is True and len(group["rows"]) == 1:
            entry["direct"] = True
        fields = ("label", "short", "subtitle", "keywords", "detail", "action", "current", "movie", "status")
        entry["rows"] = [{key: row[key] for key in fields if key in row} for row in group["rows"]]
        data["groups"].append(entry)
    if any(row.get("movie") for group in data["groups"] for row in group["rows"]):
        import modsdk_movies
        movies = {m["id"]: m for m in modsdk_movies.snapshots(include_scenes=True)}
        for group in data["groups"]:
            for row in group["rows"]:
                m = movies.get(row.get("movie"))
                if m:
                    edition = "和谐版" if m.get("source") in ("declared", "mapped") else "另版"
                    if m["kind"] == "scene":
                        minutes, seconds = divmod(int(m["seconds"] + 0.5), 60)
                        row["duration"] = f"{minutes}:{seconds:02}"
                    row.update(kind=m["kind"], variant=edition if m["version"] == "alternate" else "主版本",
                               pairId=m.get("pair"))
                    if icons and m["id"] in icons:
                        row["thumbnail"] = icons[m["id"]]
    encoded = json.dumps(data, ensure_ascii=False, separators=(",", ":"))
    return encoded.translate({ord(c): f"\\u{ord(c):04x}" for c in "<>&\u2028\u2029"})


def _section(text, start, end):
    if text.count(start) != 1 or text.count(end) != 1 or text.index(end) <= text.index(start):
        raise core.SDKError(f"离线预览模板已变化，请检查 {start!r} 和 {end!r}。")
    return text[text.index(start):text.index(end)]


def document(page, icons=None):
    def asset(name):
        return (UI / name).read_text(encoding="utf-8")

    # Keep the approved preview chrome, dialog and native navigation. Leave
    # out the sample selector, kit, example data and game transport entirely.
    body = _section(asset("index.html"), "<body>", "</body>")
    body = body.replace(_section(body, '      <a href="?mode=kit">', "    </nav>"), "")
    body = body.replace(_section(body, '    <select id="fixture"', "  </header>"), "")
    body = body.replace("交互原型 · 演示数据", "离线预览 · 操作仅模拟")
    handlers = _section(asset("preview.js"), '  const notice = document.getElementById("notice");', "  function kit()")
    # SoloScreen escapes labels at the rendering boundary, including custom titles.
    handlers = handlers.replace("已退出单机中心", "已退出预览")
    css = "\n".join(asset(name) for name in ("tokens.css", "components.css", "preview.css"))
    script = asset("components.js") + "\n" + asset("center.js") + """
(() => {
  const ui = SoloUI;
  const main = document.getElementById("preview");
  const page = JSON.parse(document.getElementById("catalog-data").textContent);
  const mode = new URLSearchParams(location.search).get("mode") === "wide" ? "wide" : "native";
  document.querySelector('.preview-bar a[href="?mode=' + mode + '"]').setAttribute("aria-current", "page");
""" + handlers + """
  if (mode === "native") native();
  else controller = window.SnowCenter.render(page, pick, leave, () => location.search = "?mode=native");
})();
"""
    rows = [row for group in page["groups"] for row in group["rows"]]
    if rows and all(row.get("movie") for row in rows):
        body = _section(asset("movies.html"), '<body class="has-screen">', "</body>")
        body = body.replace(_section(body, "    <nav>", "  </header>"), "")
        body = body.replace("组件预览 · 演示数据与占位图", "CG 鉴赏 · 离线预览 · 播放仅模拟")
        css += "\n" + asset("movies.css")
        demo = asset("movie_demo.js")
        sample = _section(demo, ' const root=document.querySelector', ' if(!manager) for(const g of groups)')
        demo = demo.replace(sample, """
 const root=document.querySelector("#preview"), manager=false, from=null;
 const groups=JSON.parse(document.getElementById("catalog-data").textContent).groups;
 const indexById=new Map(groups.flatMap(g=>g.rows.map(m=>[m.movie,m])));
 for (const row of indexById.values()) row.pair=indexById.get(row.pairId);
 function returnToSource(){location.reload()}
""")
        script = asset("components.js") + "\n" + asset("movies.js") + "\n" + demo
    if re.search(r"</(?:script|style)\b", css + script, re.I) or re.search(r"@import|url\s*\(", css, re.I):
        raise core.SDKError("离线预览组件包含外链资源或提前结束的标签。")
    return f"""<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8">
  <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
  <meta name="viewport" content="width=device-width,initial-scale=1">
  <title>{escape(page["title"])} · 离线预览</title>
  <style>{css}</style>
</head>
{body}  <script type="application/json" id="catalog-data">{catalog_json(page, icons)}</script>
  <script>{script}</script>
</body>
</html>
"""


def run(args):
    path = args.out
    if path.suffix.lower() != ".html":
        raise core.SDKError("--out 需要一个新的 .html 文件名。")
    if args.menu < 1:
        raise core.SDKError("--menu 序号从 1 开始。")
    if path.exists():
        raise core.SDKError(f"输出已存在，请选择新文件 {path}")
    folder = getattr(args, "movie_icons", None)
    content = document(read_catalog(args), movie_icons(folder) if folder else None)
    path.parent.mkdir(parents=True, exist_ok=True)
    try:
        with path.open("x", encoding="utf-8", newline="\n") as stream:
            stream.write(content)
    except FileExistsError as exc:
        raise core.SDKError(f"输出已存在，请选择新文件 {path}") from exc
    print(f"已生成离线预览 {path.resolve()}。用浏览器打开即可，页面操作仅模拟。")
    return 0
