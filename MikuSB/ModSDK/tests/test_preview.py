"""HTML previews use the real Lua renderer snapshot, never a game connection."""
import argparse
from contextlib import redirect_stdout
import io
import json
from pathlib import Path
import re
from tempfile import TemporaryDirectory
import unittest

import modsdk_core as core
import modsdk_preview as preview


CENTER = core.SDK_ROOT / "mods/solo_center"
HELLO = core.SDK_ROOT / "examples/hello"
SEASONS = core.SDK_ROOT / "examples/season_browser"


class OfflinePreview(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.target = self.root / "作者 预览" / "目录.html"
        self.parser = argparse.ArgumentParser()
        preview.add_parser(self.parser.add_subparsers())

    def export(self, *args, out=None):
        target = out or self.target
        command = self.parser.parse_args(["preview", *map(str, args), "--out", str(target)])
        with redirect_stdout(io.StringIO()):
            self.assertEqual(command.run(command), 0)
        return target.read_text(encoding="utf-8")

    def data(self, html):
        match = re.search(r'<script type="application/json" id="catalog-data">(.*?)</script>', html, re.S)
        self.assertIsNotNone(match)
        return json.loads(match[1])

    def author(self, body):
        mod = self.root / "custom"
        mod.mkdir()
        manifest = dict(id="author.custom", name="试验", api=1, version="1.0.0", entry="main.lua",
                        capabilities=["ui.menu", "ui.catalog"])
        (mod / "manifest.json").write_text(json.dumps(manifest), encoding="utf-8")
        script = """
            local SDK = ...
            local mod = SDK.Mod.register()
            mod:onReady(function()
                SDK.Log.info("private-debug-event")
                SDK.UI.addMenu({title="选择入口", onClick=function()
                    %s
                end})
            end)
        """ % body
        (mod / "main.lua").write_text(script, encoding="utf-8")
        return mod

    def test_gallery_is_a_direct_tab_and_movie_export_is_self_contained(self):
        gallery = core.SDK_ROOT / "mods/cg_gallery"
        groups = self.data(self.export(CENTER, SEASONS, gallery))["groups"]
        self.assertEqual((len(groups[1]["rows"]), groups[3]["label"]), (1, "CG 鉴赏"))
        self.assertIs(groups[3]["direct"], True)
        self.assertNotIn("direct", groups[4])
        movie = self.export(gallery, out=self.root / "片库.html")
        self.assertEqual(len(self.data(movie)["groups"]), 7)
        self.assertNotIn("history.back()", movie)
        self.assertNotIn("index.html?", movie)
        self.assertIn("function returnToSource(){location.reload()}", movie)

    def test_center_uses_real_snapshot_and_local_components(self):
        html = self.export(CENTER, SEASONS)
        data = self.data(html)
        self.assertEqual(data["title"], "单机中心")
        self.assertEqual([group["label"] for group in data["groups"]], ["历期 DLC", "历期招募", "其他玩法", "模组"])
        self.assertEqual(len(data["groups"][0]["rows"]), 4)
        self.assertTrue(data["groups"][0]["rows"][0]["current"])
        self.assertEqual(data["groups"][3]["rows"][0]["label"], "历期速览")
        self.assertEqual(data["groups"][3]["rows"][0]["status"], "已启用")
        self.assertEqual(data["groups"][3]["rows"][0]["action"], "停用模组")
        self.assertEqual(next(r["action"] for r in data["groups"][2]["rows"] if r["label"]=="历期速览"), "浏览期次")
        for name in ("tokens.css", "components.css", "preview.css", "components.js", "center.js"):
            self.assertIn((preview.UI / name).read_text(encoding="utf-8"), html)
        for text in ("离线预览", "操作仅模拟", "notice.showModal()", "原生窗口", "宽屏预览", "default-src 'none'"):
            self.assertIn(text, html)
        for marker in ("catalog_frame", "SnowSoloBack", "__SNOW_TOKEN__", "__SNOW_PAGE__", "location.hash",
                       "fetch(", "WebSocket", "http://", "https://", "file://", "雾中讯号", "mode=kit",
                       "SDK.Game.navigate", str(CENTER), str(self.root)):
            self.assertNotIn(marker, html)
        self.assertNotRegex(html, r'<(?:link|script\s+[^>]*src=)')
        self.assertNotIn("visible", data)
        self.assertNotIn("view", data)

    def test_menu_number_and_fixture(self):
        html = self.export(HELLO, CENTER, "--menu", 2, "--fixture", core.SDK_ROOT / "fixtures/edge.json")
        data = self.data(html)
        self.assertEqual(data["index"], 2)
        self.assertIn("🌌", data["groups"][0]["rows"][1]["detail"])
        self.assertIn("你好", data["groups"][3]["rows"][0]["label"])
        empty = self.export(CENTER, "--fixture", core.SDK_ROOT / "fixtures/empty.json",
                            out=self.root / "empty.HTML")
        self.assertEqual(self.data(empty)["groups"][0]["rows"], [])

    def test_private_data_and_markup_stay_out_of_executable_html(self):
        author = self.author(r"""
            SDK.UI.showCatalog("作者</title><script>", {
                {label="</script><x>", hidden="private-group", rows={
                    {label="</script><img src=x>", subtitle="A & B", detail="文字 🌌\n第二行",
                     action="模拟", keywords="<search>", key="private-route", extra={token="private-token"}}
                }}
            }, function() error("private-callback") end)
        """)
        html = self.export(author)
        group = self.data(html)["groups"][0]
        self.assertEqual(group["label"], "</script><x>")
        self.assertEqual(group["rows"][0]["label"], "</script><img src=x>")
        self.assertEqual(group["rows"][0]["detail"], "文字 🌌\n第二行")
        self.assertEqual(group["rows"][0]["subtitle"], "A & B")
        self.assertEqual(html.count("</script>"), 2)
        self.assertIn("作者&lt;/title&gt;&lt;script&gt;", html)
        self.assertIn("ui.escape(category().label)", html)
        for marker in ("<img src=x>", "<x>", "private-", "author.custom", "main.lua", str(author)):
            self.assertNotIn(marker, html)
        self.assertNotIn("key", group["rows"][0])
        self.assertNotIn("hidden", group)

    def test_json_handles_script_boundaries_and_unicode_line_separators(self):
        raw = "</ScRiPt> & <tag>\u2028\u2029"
        page = dict(kind="catalog", title=raw, groups=[], group=1, index=0, query="", secret="private")
        value = preview.catalog_json(page)
        self.assertEqual(json.loads(value)["title"], raw)
        self.assertFalse(any(c in value for c in "<>&\u2028\u2029"))
        self.assertNotIn("private", value)

    def test_invalid_selections_and_runtime_errors_create_no_file(self):
        bad = self.author('error("入口执行失败")')
        for args, reason in [((HELLO,), "showCatalog"), ((SEASONS,), "showCatalog"),
                             ((CENTER, "--menu", 0), "从 1 开始"), ((CENTER, "--menu", 2), "无效"),
                             ((CENTER, "--fixture", self.root / "missing.json"), "读取活动样本失败"),
                             ((bad,), "入口执行失败")]:
            with self.subTest(args=args), self.assertRaisesRegex(core.SDKError, reason):
                self.export(*args)
            self.assertFalse(self.target.exists())

    def test_existing_output_and_other_extensions_are_rejected(self):
        self.target.parent.mkdir()
        self.target.write_bytes(b"original")
        with self.assertRaisesRegex(core.SDKError, "已存在"):
            self.export(CENTER)
        self.assertEqual(self.target.read_bytes(), b"original")
        wrong = self.root / "catalog.lua"
        with self.assertRaisesRegex(core.SDKError, r"\.html"):
            self.export(CENTER, out=wrong)
        self.assertFalse(wrong.exists())
