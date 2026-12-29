"""Replay the official center against the offline host and real Lua runtime."""
from contextlib import redirect_stdout
import io
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import modsdk
import modsdk_core as core


CENTER = core.SDK_ROOT / "mods" / "solo_center"
HELLO = core.SDK_ROOT / "examples" / "hello"
FIXTURES = core.SDK_ROOT / "fixtures"


def pages(events):
    return [e for e in events if e.get("kind") == "catalog"]


def navigation(events):
    return [e for e in events if e["event"] == "navigate"]


class CatalogDebugTests(unittest.TestCase):
    def replay(self, steps, *extra, ok=True):
        out = io.StringIO()
        with redirect_stdout(out):
            code = modsdk.main(["debug", str(CENTER), *map(str, extra), "--steps", steps, "--json"])
        self.assertEqual(code, 0 if ok else 1, out.getvalue())
        report = json.loads(out.getvalue())
        self.assertIs(report["ok"], ok)
        return report["events"]

    def fixture(self, rows):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        path = Path(folder.name) / "目录.json"
        path.write_text(json.dumps({"activities": rows}), encoding="utf-8")
        return path

    def test_direct_gallery_returns_to_filtered_center(self):
        events = self.replay("1,query 36,group 4,1,enter,back,back,quit", core.SDK_ROOT / "mods/cg_gallery")
        states = pages(events)
        self.assertEqual([e["title"] for e in states], ["单机中心"]*2 + ["CG 鉴赏"]*3 + ["单机中心"])
        self.assertEqual((states[-1]["group"], states[-1]["query"]), (1, "36"))
        self.assertEqual(len([e for e in events if e.get("kind") == "movie"]), 1)
        self.assertFalse(navigation(events))

    def test_filter_and_back_do_not_request_or_navigate(self):
        events = self.replay("1,query 第 ７ 期,1,show,back,back,back,back")
        states = pages(events)
        self.assertEqual([g["label"] for g in states[0]["groups"]],
                         ["历期 DLC", "历期招募", "其他玩法", "模组"])
        self.assertEqual([p["view"] for p in states], ["list", "list", "detail", "detail", "list", "list"])
        self.assertEqual(states[1]["visible"], [3])
        self.assertEqual(states[2]["index"], 3)
        self.assertEqual(states[-2]["query"], "第 ７ 期")
        self.assertEqual(states[-1]["query"], "")
        self.assertEqual(states[-1]["visible"], [1, 2, 3, 4])
        self.assertTrue(states[-1]["groups"][0]["rows"][0]["current"])
        self.assertEqual(sum(e["event"] == "catalog" for e in events), 1)
        self.assertEqual(sum(e["event"] == "destinations" for e in events), 1)
        self.assertEqual(events[-1]["event"], "leave")
        self.assertFalse(navigation(events))

    def test_custom_tab_and_manager_without_movie_capabilities(self):
        events = self.replay("1,group 5,1,enter,1,enter,group 4,2,enter,back,back,back",
                             core.SDK_ROOT / "examples/custom_tab")
        states = pages(events)
        self.assertEqual([g["label"] for g in states[0]["groups"]],
                         ["历期 DLC", "历期招募", "其他玩法", "活动工具", "模组"])
        off, on = [e for e in events if e["event"] == "preference"]
        self.assertEqual([(e["mod"], e["enabled"]) for e in (off, on)],
                         [("example.custom_tab", False), ("example.custom_tab", True)])
        self.assertEqual(states[3]["groups"][-1]["rows"][0]["status"], "已停用")
        self.assertEqual((states[3]["group"], states[5]["group"]), (4, 5))
        self.assertEqual(sum(e["event"] == "activities" for e in events), 1)
        self.assertTrue(any(e.get("kind") == "detail" and "活动统计" in e["title"] for e in events))
        self.assertFalse(navigation(events))

    def test_period_search_returns_original_index_and_simulates_only(self):
        rows = [{"id": i, "current": i == 10, "hasMain": i != 1} for i in (11, 10, 1)]
        path = self.fixture(rows)
        before = path.read_bytes()
        events = self.replay("1,query 1,query 第０１期,1,enter,open,1", "--fixture", path)
        states = pages(events)
        self.assertEqual([p["visible"] for p in states[1:3]], [[3], [3]])
        self.assertEqual(states[3]["index"], 3)
        self.assertEqual(states[-1]["index"], 2)

        route, = navigation(events)
        self.assertEqual((route["key"], route["id"], route["simulated"]), ("season", 1, True))
        self.assertIn("模拟进入", route["text"])
        self.assertEqual(events[events.index(route) + 1]["event"], "leave")
        self.assertEqual(path.read_bytes(), before)

    def test_clear_and_group_restore_the_current_period(self):
        path = self.fixture([{"id": i, "current": i == 10, "hasMain": True} for i in (11, 10, 1)])
        events = self.replay("1,query 1,query,group 2,group 1", "--fixture", path)
        self.assertEqual([p["index"] for p in pages(events)], [2, 3, 2, 1, 2])
        self.assertFalse(navigation(events))

    def test_destinations_and_built_in_routes(self):
        for group, keyword, key in [(2, "卡池", "gacha"), (3, "体力", "meal"), (3, "基地", "house"),
                                    (3, "恢复默认期", "default"), (3, "经典菜单", "legacy")]:
            with self.subTest(key=key):
                events = self.replay(f"1,group {group},query {keyword},1,enter")
                route, = navigation(events)
                self.assertEqual(route["key"], key)
                self.assertIsNone(route["id"])
                self.assertEqual(events[-1]["event"], "leave")

    def test_open_another_mod_and_restore_snapshot(self):
        events = self.replay("1,group 3,query ExAmPlE.HELLO,1,enter,back,back,back", HELLO)
        self.assertTrue(any(e.get("kind") == "detail" and "你好" in e["title"] for e in events))
        restored = pages(events)[-2]
        self.assertEqual((restored["group"], restored["query"]), (3, "ExAmPlE.HELLO"))
        self.assertEqual(restored["groups"][2]["rows"][restored["index"]-1]["label"], "你好，单机玩法")
        self.assertEqual(sum(e["event"] == "catalog" for e in events), 1)
        self.assertFalse(navigation(events))

    def test_sample_fields_long_names_empty_search_and_reset(self):
        query = "🌌" * 70
        events = self.replay(f"1,query {query},query,1,back,reset,1,reload,1", "--fixture", FIXTURES / "edge.json")
        states = pages(events)
        self.assertEqual(states[0]["index"], 2)
        self.assertIn("未命名", states[0]["groups"][0]["rows"][0]["label"])
        self.assertIn("🌌", states[0]["groups"][0]["rows"][1]["detail"])
        self.assertEqual((states[1]["visible"], states[1]["query"]), ([], query[:64]))
        self.assertEqual(sum(e["event"] == "catalog" for e in events), 3)
        self.assertFalse(navigation(events))
        empty = self.replay("1,show,group 2,back", "--fixture", FIXTURES / "empty.json")
        self.assertEqual(pages(empty)[0]["visible"], [])
        self.assertEqual(pages(empty)[-1]["visible"], [1])

    def test_custom_description_and_validation(self):
        entry = {"id": 2, "hasMain": False, "current": False, "name": "南岸",
                 "summary": "两项试用", "condition": "需通关序章"}
        path = self.fixture([entry])
        row = pages(self.replay("1", "--fixture", path))[0]["groups"][0]["rows"][0]
        self.assertEqual((row["subtitle"], row["detail"]), ("两项试用", "需通关序章"))
        for field, bad in (("summary", []), ("condition", "\ud800")):
            path = self.fixture([{**entry, field: bad}])
            error = self.replay("1", "--fixture", path, ok=False)[-1]
            self.assertIn(field, error["text"])

    def test_invalid_input_never_triggers_navigation(self):
        for steps in ("1,enter", "1,group 0", "1,group 5", "1,query 不匹配,1",
                      "1,query 不匹配,enter", "1,1,back,enter", "1,group 倒数"):
            with self.subTest(steps=steps):
                events = self.replay(steps, ok=False)
                self.assertFalse(navigation(events))
                self.assertIn(f"第 {len(steps.split(','))} 步", events[-1]["text"])

    def test_interactive_text_shows_action_and_recovers(self):
        commands = ["1", "enter", "query 无匹配", "query", "3", "enter", "quit"]
        out = io.StringIO()
        with redirect_stdout(out), patch("builtins.input", side_effect=commands):
            code = modsdk.main(["debug", str(CENTER)])
        self.assertEqual(code, 0)
        for text in ("先输入行号", "没有匹配", "无主题首页", "enter 切换并进入", "模拟进入「第 7 期 DLC」"):
            self.assertIn(text, out.getvalue())


if __name__ == "__main__":
    unittest.main()
