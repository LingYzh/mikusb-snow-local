"""Exercise the real CLI, host callbacks and Lua 5.3 line hook offline."""
from __future__ import annotations

from contextlib import redirect_stdout
import io
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import modsdk
import modsdk_core as core
import modsdk_debug as debug


HELLO = core.SDK_ROOT / "examples" / "hello"
SOURCE = """local SDK = ...
local mod = SDK.Mod.register()
mod:onReady(function()
    SDK.UI.addMenu({
        title = mod.name,
        onClick = function()
            local stage = "测试"
            local count = 42
            SDK.UI.showDetail(stage, tostring(count))
        end
    })
end)
mod:onUnload(function() SDK.Log.info("卸载") end)
"""


class DebugTests(unittest.TestCase):
    def project(self, source=SOURCE, folder="带 空格的预览"):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        path = Path(temp.name) / folder
        path.mkdir()
        (path / "manifest.json").write_bytes((HELLO / "manifest.json").read_bytes())
        (path / "main.lua").write_text(source, encoding="utf-8")
        return path

    def invoke(self, *args, commands=()):
        output = io.StringIO()
        with redirect_stdout(output), patch("builtins.input", side_effect=commands):
            code = modsdk.main(["debug", *map(str, args)])
        return code, output.getvalue()

    def replay(self, *args, ok=True):
        code, text = self.invoke(*args, "--json")
        self.assertEqual(code, 0 if ok else 1, text)
        data = json.loads(text)
        self.assertIs(data["ok"], ok)
        return data["events"]

    def test_json_only_is_noninteractive_and_no_line_hook_by_default(self):
        with patch.object(debug, "install_hook") as install:
            events = self.replay(HELLO)
        install.assert_not_called()
        self.assertEqual([(e["event"], e["title"]) for e in events], [("page", "扩展功能")])

    def test_back_open_reset_and_reload(self):
        project = self.project()
        with patch.object(core, "load_project", wraps=core.load_project) as read:
            events = self.replay(project, "--steps", "1,show,back,back,open,reset,1,reload,quit")
        self.assertEqual(read.call_count, 2)
        self.assertEqual([e["title"] for e in events if e["event"] == "page"],
                         ["扩展功能", "测试", "测试", "扩展功能", "扩展功能", "扩展功能", "测试", "扩展功能"])
        self.assertEqual([e["text"] for e in events if e["event"] == "log"], ["卸载"] * 3)
        self.assertEqual(sum(e["event"] == "leave" for e in events), 1)

    def test_interactive_retry_and_reload_after_file_edit(self):
        project = self.project()

        def commands():
            yield "错字"
            yield "0"
            yield "1"
            yield "1"
            (project / "main.lua").write_text(SOURCE.replace("测试", "改后"), encoding="utf-8")
            yield "reset"
            yield "1"
            yield "reload"
            yield "1"
            yield "quit"

        code, text = self.invoke(project, commands=commands())
        self.assertEqual(code, 0, text)
        self.assertIn("无法识别", text)
        self.assertIn("序号 0 无效", text)
        self.assertIn("详情页没有选项", text)
        self.assertEqual(text.count("【测试】"), 2)
        self.assertEqual(text.count("【改后】"), 1)

    def test_invalid_replay_fails_on_the_offending_step(self):
        for steps, index in (("0", 1), ("2", 1), ("1,1", 2), ("1,,back", 2), ("back,1", 2),
                             ("open", 1), ("quit,1", 1), ("oops", 1), ("", 1)):
            with self.subTest(steps=steps):
                events = self.replay(HELLO, "--steps", steps, ok=False)
                self.assertEqual(events[-1]["event"], "error")
                self.assertIn(f"第 {index} 步", events[-1]["text"])

    def test_invalid_project_and_fixtures(self):
        missing = HELLO / "absent"
        for args in ((missing,), (HELLO, "--fixture", missing)):
            error = self.replay(*args, ok=False)[-1]
            self.assertIn("absent", error["text"])
        path = self.project() / "活动.json"
        for raw, field in (("{", "活动.json"), ("[]", "activities"),
                           ('{"activities":[null]}', "第 1 项"),
                           ('{"activities":[{"id":true}]}', "id"),
                           ('{"activities":[{"id":1,"name":2}]}', "name"),
                           (r'{"activities":[{"id":1,"name":"\ud800"}]}', "name"),
                           ('{"activities":[{"id":1,"hasMain":0}]}', "hasMain"),
                           ('{"activities":[{"id":1,"hasMain":true}]}', "current")):
            with self.subTest(raw=raw):
                path.write_text(raw, encoding="utf-8-sig")
                event = self.replay(HELLO, "--fixture", path, ok=False)[-1]
                self.assertIn(field, event["text"])

    def test_script_error_in_long_chinese_path_keeps_location_and_returns_to_menu(self):
        # Lua may otherwise truncate the absolute path in the middle of a UTF-8 character.
        source = SOURCE.replace("SDK.UI.showDetail(stage, tostring(count))", 'error("有意报错")')
        project = self.project(source, "中文目录" * 5 + "x")
        events = self.replay(project, "--steps", "1,quit", ok=False)
        error = next(e for e in events if e.get("level") == "error")
        self.assertEqual(error["modId"], "example.hello")
        self.assertIn("example.hello/main.lua:9", error["text"])
        self.assertIn("有意报错", error["text"])
        self.assertEqual([e["title"] for e in events if e["event"] == "page"], ["扩展功能", "扩展功能"])

    def test_trace_uses_only_original_source_lines_and_named_locals(self):
        events = self.replay(self.project(), "--steps", "1", "--trace")
        trace = [e for e in events if e["event"] == "trace"]
        self.assertTrue(all(e["source"] == "example.hello/main.lua" and
                            1 <= e["line"] <= len(SOURCE.splitlines()) for e in trace))
        self.assertEqual(next(e for e in trace if e["line"] == 9)["locals"], {"stage": "测试", "count": "42"})

    def test_error_log_fails_replay_without_aborting_the_callback(self):
        for level in ("warn", "error"):
            with self.subTest(level=level):
                source = SOURCE.replace("local count = 42",
                                        f'SDK.Log.{level}("主动记录")\n'
                                        '            SDK.UI.notify("继续执行")\n'
                                        '            local count = 42')
                events = self.replay(self.project(source), "--steps", "1", ok=level != "error")
                log = next(e for e in events if e.get("level") == level)
                self.assertEqual(log["text"], "主动记录")
                self.assertTrue(any(e.get("text") == "继续执行" for e in events if e["event"] == "notify"))
                self.assertTrue(any(e.get("title") == "测试" for e in events))

    def test_trace_is_bounded_and_safe_with_binary_locals(self):
        source = ('local raw = string.char(237,160,128)\nlocal long = string.rep("🌌", 262144)\n'
                  'for i = 1, 1500 do local n = i end\n' + SOURCE)
        events = self.replay(self.project(source), "--trace", "--steps", "1")
        trace = [e for e in events if e["event"] == "trace"]
        self.assertEqual(len(trace), 1000)
        self.assertEqual(trace[1]["locals"]["raw"], "<binary>")
        self.assertEqual(trace[2]["locals"]["long"], "🌌" * 64 + "…")
        self.assertTrue(any(e.get("title") == "测试" for e in events))

    def test_break_step_locals_continue_disable(self):
        commands = ("1", "locals", "step", "locals", "continue", "back", "1", "disable", "back", "1", "quit")
        code, text = self.invoke(self.project(), "--break", "example.hello:8", commands=commands)
        self.assertEqual(code, 0, text)
        self.assertEqual(text.count("[暂停]"), 3)
        self.assertIn("example.hello/main.lua:9", text)
        self.assertIn("stage=测试", text)
        self.assertIn("count=42", text)
        self.assertEqual(text.count("【测试】"), 3)

    def test_breakpoint_never_blocks_batch_commands(self):
        for args in (("--break", "example.hello:3", "--steps", "1"),
                     ("--break", "example.hello:3", "--json"), ("--break", "example.hello:900"),
                     ("--break", "unknown:1"), ("--break", "example.hello:x")):
            with self.subTest(args=args):
                code, text = self.invoke(HELLO, *args)
                self.assertEqual(code, 1, text)


if __name__ == "__main__":
    unittest.main()
