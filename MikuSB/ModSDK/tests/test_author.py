"""Run the published examples on the real offline host and verify authoring metadata."""

import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
SEASONS = "examples/season_browser"
HELLO = "examples/hello"
LUALS = os.environ.get("LUALS") or shutil.which("lua-language-server")


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


class ExampleTests(unittest.TestCase):
    def preview(self, *projects, steps, fixture="fixtures/default.json"):
        proc = subprocess.run(
            [sys.executable, "-B", "-X", "utf8", "modsdk.py", "debug", *projects,
             "--fixture", fixture, "--steps", steps, "--json"],
            cwd=ROOT, text=True, encoding="utf-8", capture_output=True, timeout=30,
        )
        self.assertEqual(proc.returncode, 0, proc.stderr or proc.stdout)
        result = json.loads(proc.stdout)
        self.assertTrue(result["ok"], result)
        events = result["events"]
        pages = [event for event in events if event["event"] == "page"]
        return pages, events

    def test_quickstart_matches_runnable_hello(self):
        docs = (ROOT / "docs/API.md").read_text(encoding="utf-8")
        for language, filename in (("json", "manifest.json"), ("lua", "main.lua")):
            example = (ROOT / HELLO / filename).read_text(encoding="utf-8").strip()
            self.assertIn(f"```{language}\n{example}\n```", docs)
        pages, events = self.preview(HELLO, steps="1,back,quit")
        self.assertEqual(pages[0], pages[2])
        self.assertEqual(pages[1]["title"], "你好，单机玩法")
        self.assertIn("第一个菜单扩展", pages[1]["text"])
        self.assertFalse(any(e["event"] == "activities" for e in events))

    def test_two_entries_group_order_current_and_back(self):
        pages, events = self.preview(
            SEASONS, HELLO, steps="1,1,1,back,back,2,2,back,back,back,2,quit",
        )
        self.assertEqual([r["label"] for r in pages[0]["rows"]], ["历期速览", "你好，单机玩法"])
        self.assertEqual([r["short"] for r in pages[1]["rows"]], ["有主题首页", "无主题首页"])
        self.assertEqual([r["short"] for r in pages[2]["rows"]], ["当前36期", "第34期"])
        self.assertIn("第 36 期（当前）", pages[3]["title"])
        self.assertIn("名称：星海回响\n主题首页：有\n当前选中：是", pages[3]["text"])
        self.assertEqual([pages[4], pages[5]], [pages[2], pages[1]])
        self.assertEqual([r["short"] for r in pages[6]["rows"]], ["第7期", "第1期"])
        self.assertIn("主题首页：无\n当前选中：否", pages[7]["text"])
        self.assertEqual(pages[10], pages[0])
        self.assertEqual(pages[11]["title"], "你好，单机玩法")
        self.assertEqual(sum(e["event"] == "activities" for e in events), 1)

    def test_missing_and_long_names(self):
        fixture = ROOT / "fixtures/edge.json"
        name = read_json(fixture)["activities"][1]["name"]
        pages, _ = self.preview(SEASONS, fixture=fixture, steps="1,1,2,back,1,back,back,2,1,quit")
        self.assertEqual(len(pages[3]["title"]), 128)
        self.assertTrue(pages[3]["title"].endswith("…"))
        self.assertIn(name, pages[3]["text"])
        self.assertEqual(pages[5]["title"], "第 42 期")
        self.assertEqual(pages[9]["title"], "第 5 期")

    def test_empty_and_only_one_group(self):
        pages, _ = self.preview(SEASONS, fixture="fixtures/empty.json", steps="1,back,quit")
        self.assertEqual(pages[1]["kind"], "detail")
        self.assertIn("没有可浏览的期次", pages[1]["text"])
        self.assertEqual(pages[0], pages[2])
        with tempfile.TemporaryDirectory() as tmp:
            fixture = Path(tmp) / "one.json"
            row = {"id": 12345678, "name": "🌙" * 513, "hasMain": False, "current": True}
            fixture.write_text(json.dumps({"activities": [row]}), encoding="utf-8")
            pages, _ = self.preview(SEASONS, fixture=fixture, steps="1,1,1,quit")
        self.assertEqual([r["short"] for r in pages[1]["rows"]], ["无主题首页"])
        self.assertEqual(len(pages[2]["rows"][0]["short"]), 7)
        self.assertEqual(len(pages[3]["title"]), 128)
        self.assertIn("🌙" * 511 + "…", pages[3]["text"])


class EditorTests(unittest.TestCase):
    def test_manifest_schema(self):
        try:
            from jsonschema import Draft7Validator
        except ImportError:
            self.skipTest("安装 jsonschema 后可校验编辑器清单规则")
        schema = read_json(ROOT / "schema/manifest.schema.json")
        Draft7Validator.check_schema(schema)
        validator = Draft7Validator(schema)
        data = read_json(ROOT / HELLO / "manifest.json")
        validator.validate(data)
        validator.validate(read_json(ROOT / SEASONS / "manifest.json"))
        validator.validate(read_json(ROOT / "examples/custom_tab/manifest.json"))
        validator.validate(dict(data, name="🌙" * 48, entry="src/Sub-dir/menu_1.lua"))
        for field, values in {
            "id": ["a..b", "9x", "a" * 65, "a\n"],
            "name": [" ", " a", "a\u0085b", "a\u2029b", "🌙" * 49],
            "version": ["1.2", "0.01.0", "1.2.3-beta"],
            "api": [True, 2, "1"],
            "entry": ["../main.lua", "main.luac", "/main.lua", "a\\m.lua", "a" * 157 + ".lua"],
            "capabilities": [[], ["game.activities"], ["ui.menu", "ui.menu"], ["ui.menu", "write"]],
            "extra": [True],
        }.items():
            for value in values:
                with self.subTest(field=field, value=value):
                    self.assertFalse(validator.is_valid({**data, field: value}))
        for field in data:
            self.assertFalse(validator.is_valid({k: v for k, v in data.items() if k != field}))

    @unittest.skipUnless(LUALS, "可设置 LUALS 指向 lua-language-server 可执行文件")
    def test_luals_accepts_examples_and_detects_bad_calls(self):
        with tempfile.TemporaryDirectory() as tmp:
            work = Path(tmp)
            project = work / "project"
            shutil.copytree(ROOT / "types", project / "types")
            shutil.copytree(ROOT / "examples", project / "examples")
            shutil.copytree(ROOT / "mods", project / "mods")
            shutil.copy2(ROOT / ".luarc.json", project)
            report = work / "diagnostics.json"
            command = [LUALS, f"--check={project}", f"--logpath={work / 'log'}",
                       f"--metapath={work / 'meta'}", "--check_format=json", f"--check_out_path={report}"]
            good = subprocess.run(command, cwd=work, capture_output=True, timeout=30)
            self.assertEqual(good.returncode, 0, report.read_bytes() if report.exists() else good.stderr)
            (project / "bad.lua").write_text(
                '---@type SnowSDK\nlocal SDK = ...\nSDK.UI.notify(42)\n'
                'SDK.Game.getActivites()\nSDK.UI.showList("x", {{ label = "x" }})\n',
                encoding="utf-8",
            )
            bad = subprocess.run(command, cwd=work, capture_output=True, timeout=30)
            self.assertNotEqual(bad.returncode, 0)
            codes = {d["code"] for diagnostics in read_json(report).values() for d in diagnostics}
            self.assertTrue({"undefined-field", "param-type-mismatch", "missing-fields"} <= codes, codes)
