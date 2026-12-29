"""Offline terminal host for the same Lua runtime used by the client."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
import re

import modsdk_core as core


DEFAULT_FIXTURE = Path(__file__).resolve().parent / "fixtures" / "default.json"
HELP = ("输入序号选择，目录中用 group 序号 切换分类、query 关键词 搜索、enter 确认详情。"
        "back 返回，open 重新进入，show 重看，reset 模拟重登，"
        "reload 重读文件并重启预览，help 帮助，quit 退出。")
DESTINATIONS = {
    "gacha": "历期招募", "meal": "体力补给", "house": "基地总览", "pass": "通行证",
    "resign": "补签", "wish": "星愿", "board": "棋盘任务", "boss": "世界首领",
    "dark": "暗区", "records": "战绩里程", "survey": "本机问卷", "inbox": "反馈记录",
    "dream": "纷愿绮梦", "rogue": "悖论迷宫",
}
SPECIAL_ROUTES = {"default": "恢复默认期", "legacy": "经典菜单"}
FULLWIDTH_DIGITS = str.maketrans("０１２３４５６７８９", "0123456789")


def add_parser(subparsers):
    parser = subparsers.add_parser("debug", help="使用本地样本交互预览或回放 Mod 菜单")
    parser.add_argument("paths", nargs="+", type=Path, metavar="目录", help="按顺序加载的 Mod 目录")
    parser.add_argument("--fixture", type=Path, default=DEFAULT_FIXTURE, metavar="PATH",
                        help="活动样本，默认使用 SDK 的 fixtures/default.json")
    parser.add_argument("--steps", metavar="操作序列", help='依次回放并退出，例如 "1,1,1,back,quit"')
    parser.add_argument("--json", action="store_true", help="输出 JSON 事件记录，省略 --steps 时只看首页")
    parser.add_argument("--trace", action="store_true", help="跟踪 Mod 源码执行行和局部变量摘要")
    parser.add_argument("--break", dest="breakpoints", action="append", default=[], metavar="ID:行号",
                        help="在指定 Mod 的源码行暂停，仅供交互使用，可重复指定")
    parser.set_defaults(run=run)


def read_fixture(path: Path) -> list[dict]:
    try:
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError, RecursionError) as exc:
        raise core.SDKError(f"读取活动样本失败 {path}。{exc}") from exc
    if not isinstance(data, dict) or not isinstance(data.get("activities"), list):
        raise core.SDKError(f"{path} 需要包含 activities 数组的 JSON 对象。")
    records = []
    for i, row in enumerate(data["activities"], 1):
        where = f"{path} 的 activities 第 {i} 项"
        if not isinstance(row, dict):
            raise core.SDKError(f"{where} 应为对象。")
        if type(row.get("id")) is not int or not 0 < row["id"] < 2**63:
            raise core.SDKError(f"{where} 的 id 应为正整数（Lua 64 位整数范围内）。")
        for key in ("name", "summary", "condition"):
            value = row.get(key)
            if value is not None and (not isinstance(value, str) or re.search(r"[\ud800-\udfff]", value)):
                raise core.SDKError(f"{where} 的 {key} 应为有效的 UTF-8 字符串，也可省略或填 null。")
        for key in ("hasMain", "current"):
            if not isinstance(row.get(key), bool):
                raise core.SDKError(f"{where} 的 {key} 应为布尔值 true 或 false。")
        records.append({key: row.get(key) for key in ("id", "name", "hasMain", "current", "summary", "condition")})
    return records


def parse_command(raw):
    # Only the verb is case insensitive. Preserve the original query for the callback.
    parts = raw.strip().split(maxsplit=1)
    if not parts:
        return ""
    return " ".join([parts[0].lower(), *parts[1:]])


def normalized(text):
    return "".join(text.lower().split()).translate(FULLWIDTH_DIGITS)


def matching_rows(rows, query):
    """Return original 1-based indices, in snapshot order."""
    term = normalized(query)
    if not term:
        return list(range(1, len(rows) + 1))
    number = re.fullmatch(r"第?([0-9]+)期?", term)
    result = []
    for index, row in enumerate(rows, 1):
        if number:
            period = (re.match(r"第([0-9]+)期", normalized(row["label"])) or
                      re.match(r"第([0-9]+)期", normalized(row.get("short", ""))))
            if period:
                if int(period[1]) == int(number[1]):
                    result.append(index)
                continue
        if term in normalized(" ".join(row.get(k, "") for k in ("label", "short", "keywords"))):
            result.append(index)
    return result


class Transcript:
    def __init__(self, as_json: bool):
        self.events = [] if as_json else None
        self.failed = False

    def emit(self, event, display, **data):
        if self.events is None:
            print(display)
        else:
            self.events.append({"event": event, **data})

    def error(self, text):
        self.failed = True
        self.emit("error", f"[错误] {text}", text=text)

    def log(self, level, mod_id, text):
        if level == "error":
            self.failed = True
        label = {"info": "信息", "warn": "警告", "error": "错误"}.get(level, level)
        self.emit("log", f"[{label} · {mod_id}] {text}", level=level, modId=mod_id, text=text)

    def finish(self):
        if self.events is not None:
            print(json.dumps({"ok": not self.failed, "events": self.events}, ensure_ascii=False))
        return int(self.failed)


# Only installed by --trace or --break. Inspect named locals without
# running user-defined __tostring methods or traversing recursive tables.
INSTALL_HOOK = r"""
function(sources, trace, breaks, inspect, notify)
    local count, stepping = 0, false
    local function brief(v)
        local t = type(v)
        if t == "string" then
            -- 64 UTF-8 code points and one extra byte to detect truncation.
            local sample = v:sub(1, 64 * 4 + 1)
            if #sample > 64 then
                local ok, stop = pcall(utf8.offset, sample, 65)
                if not ok then return "<binary>" end
                if stop and stop <= #sample then sample = sample:sub(1, stop - 1) .. "…" end
            end
            if not utf8.len(sample) or sample:find("\237[\160-\191]") then return "<binary>" end
            return sample
        end
        if t == "number" or t == "boolean" or t == "nil" then return tostring(v) end
        return "<" .. t .. ">"
    end
    debug.sethook(function(_, line)
        local source = sources[debug.getinfo(2, "S").source]
        if not source or line > source.last then return end
        local pause = breaks and (stepping or source.stops[line])
        if not trace and not pause then return end
        local values = {}
        for i = 1, 12 do
            local name, value = debug.getlocal(2, i)
            if not name then break end
            if name ~= "_ENV" and name:sub(1, 1) ~= "(" then values[name] = brief(value) end
        end
        local command = inspect(source.path, line, values, pause)
        if pause then
            stepping = command == "step"
            breaks = command ~= "disable"
        end
        if trace then
            count = count + 1
            if count == 1000 then
                trace = false
                notify("已记录 1000 行，停止跟踪，本次预览继续运行。")
            end
        end
        if not trace and not breaks then debug.sethook() end
    end, "l")
end
"""


def install_hook(lua, mods, args, output, notify):
    sources, code, by_id = {}, {}, {}
    for mod in mods:
        mod_id = mod.manifest["id"]
        path = f"{mod_id}/{mod.manifest['entry']}"
        code[path] = mod.source.removesuffix("\n").split("\n")
        sources[mod.chunk] = by_id[mod_id] = {"path": path, "last": len(code[path]), "stops": {}}
    for value in args.breakpoints:
        mod_id, _, number = value.partition(":")
        if not number.isascii() or not number.isdecimal() or len(number) > 9:
            raise core.SDKError(f"断点 {value!r} 格式错误，请用 --break ModID:行号。")
        if mod_id not in by_id:
            raise core.SDKError(f"断点指定的 Mod ID {mod_id!r} 未加载。")
        source = by_id[mod_id]
        if not 1 <= int(number) <= source["last"]:
            raise core.SDKError(f"断点 {value} 越界，入口文件共有 {source['last']} 行。")
        source["stops"][int(number)] = True

    def inspect(path, line, values, pause):
        variables = dict(sorted(values.items()))
        summary = "  ".join(f"{key}={value}" for key, value in variables.items())
        location = f"{path}:{line}  {code[path][line - 1].strip()}"
        if not pause:
            output.emit("trace", f"  {location}  {summary}", source=path, line=line, locals=variables)
            return
        print(f"[暂停] {location}")
        while True:
            try:
                command = input("调试 [locals / step / continue / disable] > ").strip().lower()
            except (EOFError, KeyboardInterrupt):
                return "disable"
            if command in ("locals", "l"):
                print(summary or "当前没有可见的具名局部变量。")
            elif command in ("step", "s"):
                return "step"
            elif command in ("continue", "c", ""):
                return "continue"
            elif command in ("disable", "d"):
                return "disable"
            else:
                print("请输入 locals 查看局部变量、step 单步、continue 继续或 disable 取消本轮断点。")

    lua.eval(INSTALL_HOOK)(lua.table_from(sources, recursive=True), args.trace,
                           bool(args.breakpoints), inspect, notify)


class Preview:
    def __init__(self, args, output):
        self.args = args
        self.out = output
        self.runtime = None
        self.preferences = {}
        self.page = self.reply = None

    def close(self):
        if self.runtime is not None:
            self.runtime.reset(self.runtime)
        # Lua callbacks retain the preview until we drop these references.
        self.lua = self.runtime = self.on_back = self.reply = self.page = None

    def reload(self):
        mods = core.load_project(self.args.paths)
        records = read_fixture(self.args.fixture)
        lua = core.make_lua()
        # Lua sees regular functions, including for libraries checking type(f).
        wrap = lua.eval("function(f) return function(...) return f(...) end end")
        host = lua.table(
            has=wrap(lambda cap: cap in core.CAPABILITIES),
            activities=wrap(self.activities),
            catalog=wrap(self.catalog),
            movies=wrap(self.movies),
            canManage=wrap(lambda: True),
            isModEnabled=wrap(lambda key: self.preferences.get(key, True)),
            setEnabled=wrap(self.set_enabled),
            destinations=wrap(self.destinations),
            navigate=wrap(self.navigate),
            present=wrap(self.present),
            log=wrap(self.out.log),
            notify=wrap(self.notify),
        )
        if self.args.trace or self.args.breakpoints:
            install_hook(lua, mods, self.args, self.out, self.notify)
        runtime = core.build_runtime(lua, mods, host)
        self.close()
        self.lua, self.records = lua, records
        self.on_back = wrap(self.leave)
        self.runtime = runtime
        self.open()

    def set_enabled(self, key, active):
        self.preferences[key] = active
        self.out.emit("preference", f"[模拟模组开关 {key} {active}]", mod=key, enabled=active)
        return True

    def movies(self):
        import modsdk_movies
        return self.lua.table_from(list(modsdk_movies.snapshots(include_scenes=True)), recursive=True)

    def activities(self):
        self.out.emit("activities", f"[读取活动快照，共 {len(self.records)} 期]", count=len(self.records))
        return self.lua.table_from(self.records, recursive=True)

    def catalog(self):
        rows = []
        for row in self.records:
            summary = "有主题首页" if row["hasMain"] else "无主题首页 · 关卡与角色试用"
            condition = "需解锁 DLC 功能。当前为离线预览，进入操作只做模拟。"
            rows.append({**row, "summary": row["summary"] or summary, "condition": row["condition"] or condition})
        self.out.emit("catalog", f"[读取活动目录，共 {len(rows)} 期]", count=len(rows))
        return self.lua.table_from(rows, recursive=True)

    def destinations(self):
        rows = [{"id": key, "label": label} for key, label in DESTINATIONS.items()]
        self.out.emit("destinations", f"[读取模拟入口，共 {len(rows)} 项]", count=len(rows))
        return self.lua.table_from(rows, recursive=True)

    def navigate(self, key, season_id=None):
        label = DESTINATIONS.get(key) or SPECIAL_ROUTES.get(key)
        if key == "season" and any(row["id"] == season_id for row in self.records):
            label = f"第 {season_id} 期 DLC"
        if not label:
            return False, "本地样本没有此入口，请重新选择。"
        text = f"模拟进入「{label}」。未发起请求、扣除资源或修改存档。"
        self.out.emit("navigate", f"[预览] {text}", key=key, id=season_id, label=label, simulated=True, text=text)
        self.leave()
        return True

    def open(self):
        self.page = self.reply = None
        if not self.runtime.available(self.runtime):
            raise core.SDKError("没有可用的模组入口，请检查清单、所需能力和脚本日志。")
        self.runtime.open(self.runtime, self.on_back)

    def leave(self):
        self.page = self.reply = None
        self.out.emit("leave", "已返回上级菜单。输入 open 重新进入，或 quit 退出。")

    def notify(self, text):
        self.out.emit("notify", f"[提示] {text}", text=text)

    def present(self, page, reply):
        self.reply = reply
        self.page = {"kind": page.kind, "title": page.title}
        if page.kind == "list":
            rows = []
            for i in range(1, len(page.rows) + 1):
                row = page.rows[i]
                item = {"label": row.label}
                if row.short is not None:
                    item["short"] = row.short
                rows.append(item)
            self.page["rows"] = rows
        elif page.kind == "catalog":
            groups = []
            for i in range(1, len(page.groups) + 1):
                group = page.groups[i]
                rows = [dict(group.rows[j]) for j in range(1, len(group.rows) + 1)]
                groups.append({"label": group.label, "short": group.short, "empty": group.empty, "rows": rows,
                               "direct": group.direct is True})
            self.page.update(groups=groups, group=page.group, index=page.index, query=page.query)
            self.filter_catalog(page.group, page.query)
        elif page.kind == "movie":
            self.page.update(movie=page.movie, text=f"模拟播放 {page.text} · {page.movie}，用 back 返回片库。")
        else:
            self.page["text"] = page.text
        self.show()

    def filter_catalog(self, group, query):
        page = self.page
        rows = page["groups"][group - 1]["rows"]
        visible = matching_rows(rows, query)
        if group == page["group"] and query == page["query"]:
            index = page["index"]
        elif not normalized(query):
            index = next((i for i, row in enumerate(rows, 1) if row["current"]), 0)
        else:
            index = 0
        if index not in visible:
            index = visible[0] if visible else 0
        page.update(group=group, index=index, query=query, visible=visible, view="list")

    def catalog_body(self):
        page = self.page
        groups = page["groups"]
        group = groups[page["group"] - 1]
        if page["view"] == "detail":
            row = group["rows"][page["index"] - 1]
            return "\n".join(filter(None, [row["label"], row.get("subtitle"), row["detail"],
                                           f"enter {row['action']}（模拟） · back 返回列表"]))
        lines = ["  ".join(f"{i}. {g['label']}" for i, g in enumerate(groups, 1))]
        lines.append(f"当前分类 · {group['label']}" + (f"    搜索 · {page['query']}" if page["query"] else ""))
        for number, index in enumerate(page["visible"], 1):
            row = group["rows"][index - 1]
            current = "（当前）" if row["current"] else ""
            status = f" · {row['status']}" if row.get("status") else ""
            lines.append(f"  {number}. {row['label']}{current}{status}")
        if not page["visible"]:
            lines.append("没有匹配的结果。输入 query 清空搜索。" if page["query"] else group["empty"] or "暂无可用内容。")
        lines.append("group 序号 切换分类 · query 关键词 搜索 · 输入行号查看详情 · back 返回")
        return "\n".join(lines)

    def catalog_command(self, command):
        page = self.page
        verb, _, value = command.partition(" ")
        if command == "back":
            if page["view"] == "detail":
                page["view"] = "list"
            elif page["query"]:
                self.filter_catalog(page["group"], "")
            else:
                return self.respond(None)
        elif command == "enter":
            if page["view"] != "detail":
                raise core.SDKError("请先输入行号查看详情，再用 enter 确认。")
            return self.respond(self.lua.table(group=page["group"], index=page["index"], query=page["query"]))
        elif verb == "group":
            if (not value.isascii() or not value.isdecimal() or len(value) > 18
                    or not 1 <= int(value) <= len(page["groups"])):
                raise core.SDKError(f"分类序号无效，请用 group 1 至 group {len(page['groups'])}。")
            if page["groups"][int(value) - 1]["direct"]:
                return self.respond(self.lua.table(direct=int(value), group=page["group"],
                                                   index=page["index"], query=page["query"]))
            self.filter_catalog(int(value), "")
        elif verb == "query":
            if re.search(r"[\x00-\x1f\x7f-\x9f\u2028\u2029\ud800-\udfff]", value):
                raise core.SDKError("搜索词只接受单行文字。")
            self.filter_catalog(page["group"], value[:64])
        elif command.isascii() and command.isdecimal():
            count = len(page["visible"])
            if len(command) > 18 or not 1 <= int(command) <= count:
                raise core.SDKError(f"序号 {command} 无效，当前列表有 {count} 项。")
            page.update(index=page["visible"][int(command) - 1], view="detail")
        else:
            raise core.SDKError(f"无法识别操作 {command!r}。{HELP}")
        self.show()

    def show(self):
        page = self.page
        if page["kind"] == "list":
            body = "\n".join(f"  {i}. {row['label']}" for i, row in enumerate(page["rows"], 1))
        elif page["kind"] == "catalog":
            body = self.catalog_body()
        else:
            body = page["text"]
        self.out.emit("page", f"\n【{page['title']}】\n{body}", **page)

    def respond(self, choice):
        reply = self.reply
        self.page = self.reply = None
        reply(choice)

    def execute(self, command):
        if command == "help":
            self.out.emit("help", HELP, text=HELP)
        elif command == "reload":
            self.reload()
        elif command == "reset":
            self.runtime.reset(self.runtime)
            self.open()
        elif command == "open":
            if self.page is not None:
                raise core.SDKError("当前菜单已打开。请先用 back 返回上级菜单。")
            self.open()
        elif self.page is None:
            raise core.SDKError("当前已离开模组菜单，请先用 open 进入。")
        elif command == "show":
            self.show()
        elif self.page["kind"] == "catalog":
            self.catalog_command(command)
        else:
            choice = None
            if command != "back":
                if not command.isascii() or not command.isdecimal():
                    raise core.SDKError(f"无法识别操作 {command!r}。{HELP}")
                if self.page["kind"] != "list":
                    raise core.SDKError("详情页没有选项，请用 back 返回。")
                count = len(self.page["rows"])
                if len(command) > 18 or not 1 <= int(command) <= count:
                    raise core.SDKError(f"序号 {command} 无效，当前列表有 {count} 项，序号从 1 开始。")
                choice = int(command)
            self.respond(choice)


def run(args: argparse.Namespace) -> int:
    out = Transcript(args.json)
    preview = Preview(args, out)
    try:
        if args.breakpoints and (args.steps is not None or args.json):
            raise core.SDKError("--break 仅供交互调试，不能与 --steps 或 --json 一起使用。")
        preview.reload()
        if args.steps is not None:
            steps = args.steps.split(",")
            for i, token in enumerate(steps, 1):
                command = parse_command(token)
                out.emit("step", f"> {command}", index=i, command=command)
                try:
                    if command == "quit":
                        if i != len(steps):
                            raise core.SDKError("quit 必须是最后一步。")
                        break
                    preview.execute(command)
                except core.SDKError as exc:
                    raise core.SDKError(f"回放第 {i} 步失败。{exc}") from exc
        elif not args.json:
            print(HELP)
            while True:
                try:
                    command = parse_command(input("> "))
                except (EOFError, KeyboardInterrupt):
                    break
                if command == "quit":
                    break
                try:
                    preview.execute(command)
                except core.SDKError as exc:
                    print(f"[提示] {exc}")
    except (core.SDKError, OSError, UnicodeError) as exc:
        out.error(str(exc))
    finally:
        preview.close()
    return out.finish()
