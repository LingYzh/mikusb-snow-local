"""The same catalog contract must hold for a source runtime and a bundled Mod."""
from dataclasses import replace
import unittest

import modsdk_core as core
import modsdk_native as native
from test_runtime import HOST, entry

CENTER, HELLO = core.load_project([core.SDK_ROOT / "mods/solo_center", core.SDK_ROOT / "examples/hello"])
DATA = """
local h = ...
h.block, h.routes = {}, {}
function h.has(cap) return not h.block[cap] end
function h.catalog()
    h.reads = h.reads + 1
    return {{id=7,name="第一项",hasMain=false}, {id=36, name="按原行号", current=true, hasMain=true}}
end
function h.destinations() return {{id="gacha",label="历期招募"}} end
function h.navigate(key,id)
    if h.crash then error("route exception") end
    if h.rejected then return false, "请稍后再试" end
    h.routes[#h.routes+1] = {key=key,id=id}
    return true
end
"""


def extension(name, body, *caps):
    mod = entry(body, name, False)
    return replace(mod, manifest={**mod.manifest, "capabilities": ["ui.menu", *caps]})


class CatalogContracts(unittest.TestCase):
    def sessions(self, *mods):
        for kind in ("source", "bundle"):
            with self.subTest(kind=kind):
                lua = core.make_lua()
                host = lua.execute(HOST)
                lua.execute(DATA, host)
                if kind == "source":
                    runtime = core.build_runtime(lua, mods, host)
                else:
                    runtime = lua.execute(core.render_bundle(list(mods)))(host)
                yield host, runtime, lambda g, i, q="": lua.table(group=g, index=i, query=q)

    def test_direct_menu_is_opt_in_and_presentation_contains_no_handlers(self):
        for h, r, select in self.sessions(CENTER, HELLO):
            self.assertFalse(r.open(r, h.close, "snow.center", "bad"))
            self.assertTrue(r.open(r, h.close, "snow.center"))
            self.assertEqual((h.page.kind, h.page.index, len(h.page.groups)), ("catalog", 2, 4))
            first = h.page.groups[1].rows[1]
            self.assertNotIn("season", first)
            self.assertNotIn("key", first)
            self.assertNotIn("menu", h.page.groups[4].rows[1])
            self.assertNotIn("entry", h.page.groups[4].rows[1])
            self.assertEqual(h.page.groups[4].rows[1].action, "查看信息")
            self.assertEqual(h.page.groups[3].rows[2].label, "你好，单机玩法")
            reply = h.reply
            self.assertTrue(reply(select(1, 1, "7")))
            self.assertFalse(reply(select(1, 2)))
            self.assertEqual((len(h.routes), h.routes[1].id), (1, 7))
            self.assertEqual(h.reads, 1)
            h.block["game.navigation"] = True
            self.assertFalse(r.open(r, h.close, "snow.center"))
            self.assertTrue(r.open(r, h.close))
            self.assertEqual(len(h.page.rows), 1)

    def test_invalid_and_stale_replies_cannot_route(self):
        for h, r, select in self.sessions(CENTER):
            r.open(r, h.close, "snow.center")
            for result in (1, select(0, 1), select(3, 200), select(1, 1, "\n"), select(1, 1, "字"*65)):
                self.assertTrue(h.reply(result))
                self.assertEqual(h.page.kind, "catalog")
            old = h.reply
            r.reset(r)
            r.open(r, h.close, "snow.center")
            self.assertFalse(old(select(1, 1)))
            self.assertEqual(len(h.routes), 0)
            h.reply(None)
            self.assertEqual(h.closed, 1)

    def test_child_and_failed_route_restore_filter_without_rereading(self):
        for h, r, select in self.sessions(CENTER, HELLO):
            self.assertTrue(r.open(r, h.close, "snow.center"))
            parent = h.page
            h.reply(select(3, 2, "你好"))
            self.assertEqual(h.page.kind, "detail")
            h.reply(None)
            self.assertEqual((h.page.title, h.page.group, h.page.index, h.page.query), (parent.title, 3, 2, "你好"))
            h.rejected = True
            h.reply(select(1, 2, "36"))
            self.assertIn("请稍后", h.alerts[1])
            self.assertEqual((h.page.group, h.page.index, h.page.query), (1, 2, "36"))
            h.crash = True
            h.reply(select(1, 1))
            self.assertIn("route exception", h.logs[1].message)
            self.assertEqual((h.reads, len(h.routes)), (1, 0))

    def test_native_resume_is_single_use_and_never_replays_a_choice(self):
        for h, r, select in self.sessions(CENTER, HELLO):
            h.keepOrigin = True
            self.assertTrue(r.open(r, h.close, "snow.center"))
            stale = h.reply
            self.assertTrue(stale(select(1, 2, "第 ３６ 期")))
            self.assertTrue(r.resume(r))
            self.assertFalse(r.resume(r))
            self.assertFalse(stale(select(1, 1, "7")))
            self.assertEqual((h.page.group, h.page.index, h.page.query), (1, 2, "第 ３６ 期"))
            self.assertEqual((h.reads, len(h.routes)), (1, 1))
            self.assertTrue(h.reply(select(1, 2, "36")))
            self.assertTrue(r.resume(r, 2))
            self.assertEqual((h.page.group, h.page.query), (2, ""))
            self.assertTrue(h.reply(select(2, 1)))
            r.reset(r)
            self.assertFalse(r.resume(r))
            self.assertTrue(r.open(r, h.close, "snow.center"))
            self.assertEqual((h.page.group, h.page.query), (1, ""))
            self.assertEqual(len(h.routes), 3)

    def test_close_inside_extension_exits_whole_stack(self):
        for h, r, select in self.sessions(CENTER, HELLO):
            h.keepOrigin = True
            self.assertTrue(r.open(r, h.close, "snow.center"))
            self.assertTrue(h.reply(select(3, 2)))
            self.assertEqual(h.page.kind, "detail")
            closed = h.reply
            self.assertTrue(closed(None, True))
            self.assertFalse(closed(None))
            self.assertFalse(r.resume(r))
            self.assertEqual(h.page.kind, "detail")
            self.assertEqual(len(h.routes), 0)

    def test_capabilities_user_choice_and_single_transition(self):
        for body, caps, message in (
            ("SDK.UI.showCatalog('标题',{},function() end)", [], "ui.catalog"),
            ("SDK.Game.getCatalog()", [], "game.catalog"),
            ("SDK.Game.navigate('season', 36)", ["game.navigation"], "用户确认"),
            ("SDK.UI.showCatalog('空',{},function() end)", ["ui.catalog"], "一个分类"),
        ):
            for h, r, _ in self.sessions(extension("probe", body, *caps)):
                self.assertFalse(r.open(r, h.close, "probe"))
                self.assertIn(message, h.logs[1].message)
                self.assertEqual(len(h.routes), 0)
        for h, r, _ in self.sessions(extension("two", """
            SDK.UI.showList("选择", {{label="选项"}}, function()
                SDK.Game.navigate("season", 7)
                SDK.Game.navigate("season", 36)
            end)
        """, "game.navigation")):
            r.open(r, h.close, "two")
            h.reply(1)
            self.assertEqual(len(h.routes), 0)
            self.assertIn("一次回调", h.logs[1].message)

    def test_cycle_between_extensions_stops_at_child(self):
        def jump(name, target):
            return extension(name, """
                SDK.UI.showList("%s", {{label="进入"}}, function()
                    SDK.UI.openMenu("%s", "main")
                end)
            """ % (name, target), "ui.catalog")
        for h, r, _ in self.sessions(jump("first", "second"), jump("second", "first")):
            r.open(r, h.close, "first")
            h.reply(1)
            self.assertEqual(h.page.title, "second")
            h.reply(1)
            self.assertIn("已打开", h.alerts[1])
            self.assertEqual(h.page.title, "second")
            h.reply(None)
            self.assertEqual(h.page.title, "first")

    def test_native_output_has_no_browser_or_survey_widget_script(self):
        built = native.render_adapters([CENTER, HELLO])
        self.assertEqual(set(built), {native.MENU, native.HISTORY})
        self.assertIn("ManualSetText", built[native.MENU])
        self.assertIn("AddTab", built[native.MENU])
        for marker in ("showWebCatalog", "SnowSoloCenter", "LoadURL", "ExecuteJavascript",
                       "catalog_frame", "OnUrlChanged", "<script", "center.web"):
            self.assertNotIn(marker, built[native.MENU])

    def test_published_catalog_example_in_both_loaders(self):
        doc = (core.SDK_ROOT / "docs/API.md").read_text(encoding="utf-8")
        sample = doc.split("## 可搜索的分类目录", 1)[1].split("```lua\n", 1)[1].split("\n```", 1)[0]
        example = extension("docs", sample, "ui.catalog", "game.catalog", "game.navigation")
        for h, r, select in self.sessions(example):
            self.assertTrue(r.open(r, h.close, "docs"))
            self.assertEqual(h.page.groups[1].rows[2].label, "第 36 期")
            self.assertEqual(len(h.routes), 0)
            self.assertTrue(h.reply(select(1, 2, "36")))
            self.assertEqual((h.routes[1].key, h.routes[1].id), ("season", 36))
