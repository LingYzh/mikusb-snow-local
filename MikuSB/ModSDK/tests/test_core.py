"""SDK 0.1 author tools. All synthetic projects stay inside a temp directory."""
from contextlib import redirect_stdout, redirect_stderr
import io
import json
from pathlib import Path
import re
import tempfile
import unittest

import modsdk
import modsdk_core as core

EXAMPLES = core.SDK_ROOT / "examples"
HELLO = EXAMPLES / "hello"
SEASONS = EXAMPLES / "season_browser"
BASE = json.loads((HELLO / "manifest.json").read_text(encoding="utf-8"))


class CoreTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = Path(tmp.name) / "扩展 🌌 & SDK"
        self.folder.mkdir()

    def command(self, *args, code=0):
        out, err = io.StringIO(), io.StringIO()
        with redirect_stdout(out), redirect_stderr(err):
            found = modsdk.main([str(a) for a in args])
        self.assertEqual(found, code, out.getvalue() + err.getvalue())
        return out.getvalue(), err.getvalue()

    def example(self, **changes):
        info = BASE | changes
        p = self.folder / "manifest.json"
        p.write_text(json.dumps(info, ensure_ascii=False), encoding="utf-8-sig")
        return p

    def test_validators(self):
        core.validate_manifest(BASE)
        core.validate_manifest(BASE | dict(id="a_b.2-v1", name="夜" * 48, entry="src/test_one-2.lua"))
        for field, bad in {
            "id": ["", "a.", "a..b", "2a", "A", "中文", "a" * 65, "a\n", False],
            "name": ["", " xx", "xxx　", "\ud800", "夜" * 49, "夜\t空", "a\u0085b", []],
            "version": ["01.0.0", "-1.0.0", "1", "v1.0.1", "1.1.1\n", True],
            "api": ["1", True, 2, 1.0, None],
            "entry": ["..\\x.lua", "../A.lua", "/a.lua", "c:/a.lua", "///", "x.luac",
                      "x.LUA", "a.b.lua", "./a.lua", "a//b.lua", "b" * 157 + ".lua"],
            "capabilities": [["game.activities"], ["ui.menu", "write"], ["ui.menu", "ui.menu"], ["ui.menu", 42], {}],
            "future": [0],
        }.items():
            for value in bad:
                with self.subTest(field=field, value=value), self.assertRaises(core.SDKError):
                    core.validate_manifest(BASE | {field: value})
        for field in BASE:
            with self.subTest(missing=field), self.assertRaises(core.SDKError):
                core.validate_manifest({k:v for k, v in BASE.items() if k != field})

    def test_projects_and_syntax(self):
        info = self.example(entry="src/demo.lua")
        with self.assertRaisesRegex(core.SDKError, "demo.lua"):
            core.load_project([self.folder])
        src = self.folder / "src" / "demo.lua"
        src.parent.mkdir()
        src.write_text('error("only when run")\n-- safe tail', encoding="utf-8-sig")
        out, _ = self.command("check", self.folder, "--json")
        self.assertTrue(json.loads(out)["ok"])
        out, _ = self.command("check", self.folder, HELLO, "--json", code=1)
        self.assertIn("重复", json.loads(out)["error"])
        for data in ['{"id":"a","id":"b"}', '{"invalid"', 'null']:
            info.write_text(data, encoding="utf-8")
            with self.assertRaisesRegex(core.SDKError, "manifest.json"):
                core.load_project([self.folder])
        self.example(entry="src/demo.lua")
        for data in (b"  \n", b"\xff", b"\x1bLua"):
            src.write_bytes(data)
            with self.assertRaises(core.SDKError):
                core.load_project([self.folder])

    def test_chinese_syntax_error_location(self):
        self.example()
        (self.folder / "main.lua").write_text('local msg = "测试"\nlocal bad = )\n', encoding="utf-8")
        long_path = self.folder.parent / ("中文目录" * 6 + "x")
        self.folder.rename(long_path)
        out, _ = self.command("check", long_path, "--json", code=1)
        error = json.loads(out)["error"]
        self.assertIn("中文目录", error)
        self.assertIn("example.hello/main.lua:2", error)

    def test_templates_new_project_editor_and_preview(self):
        for template in ("hello", "season_browser", "custom_tab"):
            with self.subTest(template=template):
                folder = self.folder / template
                self.command("new", folder, "--id", f"custom.{template}", "--name", "我的试验", "--template", template)
                config = json.loads((folder / ".luarc.json").read_text(encoding="utf-8"))
                types = Path(config["workspace.library"][0])
                self.assertTrue((types / "SnowSDK.lua").is_file())
                self.assertNotIn("workspace.ignoreDir", config)
                settings = json.loads((folder / ".vscode/settings.json").read_text(encoding="utf-8"))
                self.assertEqual(settings["json.schemas"][0]["url"], (core.SDK_ROOT / "schema/manifest.schema.json").as_uri())
                meta = core.load_project([folder])[0].manifest
                self.assertEqual(meta["id"], f"custom.{template}")
                before = (folder / "main.lua").read_bytes()
                self.command("new", folder, "--template", template, code=1)
                self.assertEqual(before, (folder / "main.lua").read_bytes())
                out, _ = self.command("debug", folder, "--json", "--steps", "1,back,quit")
                transcript = json.loads(out)
                self.assertTrue(transcript["ok"])
                self.assertEqual(transcript["events"][0]["rows"][0]["label"], "我的试验")
        bad = self.folder / "非英文"
        self.command("new", bad, code=1)
        self.assertFalse(bad.exists())

    def test_output_is_deterministic_and_never_overwrites(self):
        first = self.folder / "sub" / "a.lua"
        second = self.folder / "b.lua"
        for path in (first, second):
            self.command("build", SEASONS, HELLO, "--out", path)
        previous = first.read_bytes()
        self.assertEqual(previous, second.read_bytes())
        self.assertNotIn(str(core.SDK_ROOT).encode(), previous)
        self.command("build", HELLO, "--out", first, code=1)
        self.assertEqual(previous, first.read_bytes())
        self.command("build", HELLO, "--out", self.folder / "wrong.pak", code=1)
        self.assertFalse((self.folder / "wrong.pak").exists())
        bad = self.folder / "bad.lua"
        self.command("build", HELLO, HELLO, "--out", bad, code=1)
        self.assertFalse(bad.exists())

    def test_new_prints_an_executable_powershell_command(self):
        import sys
        folder = self.folder / "作者's 项目"
        text, _ = self.command("new", folder, "--id", "offline.test")
        launcher = core.SDK_ROOT / "modsdk.cmd"
        runner = launcher if launcher.is_file() else Path(sys.executable)
        self.assertIn("& '" + str(runner).replace("'", "''") + "'", text)
        self.assertIn("debug '" + str(folder.resolve()).replace("'", "''") + "'", text)

    def test_versions_and_source_entry_line_contract(self):
        out, _ = self.command("doctor")
        self.assertIn("Lua 5.3", out)
        self.assertIn(core.VERSION, out)
        self.example()
        script = ('local s = ...\nlocal m = s.Mod.register()\n'
                  'm:onReady(function() error("diagnostic") end)')
        (self.folder / "main.lua").write_text(script, encoding="utf-8")
        out, _ = self.command("debug", self.folder, "--json", code=1)
        messages = [e["text"] for e in json.loads(out)["events"] if e["event"] == "log"]
        self.assertIn("example.hello/main.lua:3: diagnostic", messages[0])

    def test_documentation_and_type_links(self):
        root = core.SDK_ROOT
        for doc in [root / "README.md", *sorted((root / "docs").glob("*.md"))]:
            for url in re.findall(r"\]\(([^)]+)\)", doc.read_text(encoding="utf-8")):
                if url.startswith(("https://", "http://")):
                    continue
                local, _, anchor = url.partition("#")
                target = doc.parent / local
                self.assertTrue(target.exists(), f"{doc.name} 链接不存在 {url}")
                if re.fullmatch(r"L\d+", anchor):
                    lines = target.read_text(encoding="utf-8").splitlines()
                    self.assertTrue(0 < int(anchor[1:]) <= len(lines))
        settings = json.loads((root / "ModSDK.code-workspace").read_text(encoding="utf-8"))["settings"]
        self.assertTrue((root / settings["json.schemas"][0]["url"]).is_file())

    def test_host_documentation_with_built_bundle(self):
        doc = (core.SDK_ROOT / "docs/Host.md").read_text(encoding="utf-8")
        example = doc.split("```lua\n", 1)[1].split("\n```", 1)[0]
        lua = core.make_lua()
        factory = lua.execute(core.render_bundle(core.load_project([SEASONS, HELLO])))
        # Substitute only file IO. The entire navigation and host are the published example.
        def load_example(path):
            self.assertEqual(path, "out/my-mods.lua")
            return factory
        lua.globals().dofile = load_example
        lua.globals().print = lambda *args: None
        lua.execute(example, name="@docs/Host.md")
