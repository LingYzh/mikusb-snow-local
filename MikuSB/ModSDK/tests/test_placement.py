"""Menu placement and host-controlled management in source and bundled Lua."""
from dataclasses import replace
import unittest

import modsdk_core as core
from test_catalog import CENTER, DATA, HELLO, extension
from test_runtime import HOST, mod

CUSTOM, = core.load_project([core.SDK_ROOT / "examples/custom_tab"])
FLAGS = """
local h = ...
h.flags, h.writes = {}, {}
function h.canManage() return not h.readonly end
function h.isModEnabled(id) return h.flags[id] ~= false end
function h.setEnabled(id, active)
    assert(id ~= "snow.center")
    if h.reject then return false end
    table.insert(h.writes, id)
    h.flags[id] = active
    return true
end
"""


def plugin(ident, code):
    result = mod("""
local self = SDK.Mod.register()
local function click() SDK.UI.showDetail(self.id, "执行功能") end
self:onReady(function()
%s
end)
self:onUnload(function() SDK.Log.info("unload") end)
""" % code, ident, False)
    return replace(result, manifest={**result.manifest, "name": ident})


def labels(rows):
    return [rows[i].label for i in range(1, len(rows) + 1)]


class Placement(unittest.TestCase):
    def sessions(self, *plugins, center=CENTER):
        for mode in ("source", "bundle"):
            with self.subTest(mode=mode):
                lua = core.make_lua()
                host = lua.execute(HOST)
                lua.execute(DATA, host)
                lua.execute(FLAGS, host)
                mods = [center, *plugins]
                runtime = (core.build_runtime(lua, mods, host) if mode == "source"
                           else lua.execute(core.render_bundle(mods))(host))
                yield host, runtime, lambda g, i, q="": lua.table(group=g, index=i, query=q)

    def test_custom_tab_multiple_entries_one_switch_and_no_stale_callback(self):
        for h, r, pick in self.sessions(CUSTOM, HELLO):
            self.assertTrue(r.open(r, h.close, "snow.center"))
            self.assertEqual(labels(h.page.groups), ["历期 DLC", "历期招募", "其他玩法", "活动工具", "模组"])
            entries = h.page.groups[4].rows
            self.assertEqual(labels(entries), ["活动手册", "活动统计"])
            self.assertEqual(entries[2].action, "查看统计")
            self.assertIn("总数", entries[2].keywords)
            self.assertEqual(len(h.page.groups[5].rows), 2)
            row = h.page.groups[5].rows[1]
            self.assertIn("活动工具 › 活动手册\n活动工具 › 活动统计", row.detail)
            self.assertEqual(row.action, "停用模组")
            self.assertEqual(h.reads, 1)
            old = h.reply
            old(pick(4, 2, "总数"))
            self.assertIn("可见期次", h.page.text)
            h.reply(None)
            self.assertEqual((h.page.group, h.page.index, h.page.query), (4, 2, "总数"))
            self.assertEqual(h.reads, 2)
            h.reply(pick(5, 1, "活动"))
            self.assertFalse(old(pick(4, 2)))
            self.assertEqual((len(h.page.groups), h.page.group, h.page.index, h.page.query), (4, 4, 1, "活动"))
            self.assertEqual(h.page.groups[4].rows[1].status, "已停用")
            self.assertEqual((len(h.writes), h.writes[1]), (1, "example.custom_tab"))
            self.assertEqual(len(h.routes), 0)
            self.assertFalse(r.open(r, h.close, "example.custom_tab", "count"))
            r.reset(r)
            r.open(r, h.close, "snow.center")
            self.assertEqual(len(h.page.groups), 4)
            h.reply(pick(4, 1, "活动"))
            self.assertEqual((len(h.page.groups), h.page.group, h.page.index, h.page.query), (5, 5, 1, "活动"))
            self.assertEqual(h.page.groups[5].rows[1].status, "已启用")
            self.assertEqual(len(h.writes), 2)
            h.reply(pick(4, 1))
            self.assertEqual(h.page.text, "第 36 期 · 样本名")

    def test_group_destinations_tie_order_legacy_and_unmount(self):
        multi = plugin("multi", """
SDK.UI.addMenu{title="招募插件", placement="recruit", onClick=click}
SDK.UI.addMenu{id="late", title="乙", tab="观测", order=7, onClick=click}
SDK.UI.addMenu{id="early", title="甲", tab="观测", order=-9, onClick=click}
SDK.UI.addMenu{id="seasons", title="日历", placement="dlc", onClick=click}
SDK.UI.addMenu{id="old", title="默认", onClick=click}
""")
        second = plugin("second", 'SDK.UI.addMenu{title="丙", placement="tab", tab="观测", order=7, onClick=click}')
        for h, r, pick in self.sessions(multi, second):
            r.open(r, h.close, "snow.center")
            groups = h.page.groups
            self.assertEqual(labels(groups[4].rows), ["甲", "乙", "丙"])
            self.assertEqual(labels(groups[5].rows), ["multi", "second"])
            self.assertEqual(labels(groups[2].rows), ["当期、常驻与往期卡池", "招募插件"])
            self.assertEqual(labels(groups[3].rows), ["恢复默认期", "默认", "经典菜单", "关于单机中心"])
            self.assertEqual(labels(groups[1].rows)[-1], "日历")
            self.assertEqual(h.page.index, 2)
            h.reply(pick(1, 3))
            self.assertEqual((h.page.title, len(h.routes)), ("multi", 0))
            h.reply(None)
            h.reply(pick(5, 1))
            self.assertEqual(labels(h.page.groups[4].rows), ["丙"])
            self.assertEqual(len(h.page.groups[1].rows), 2)
            self.assertEqual(len(h.page.groups[2].rows), 1)
            self.assertNotIn("默认", labels(h.page.groups[3].rows))
            self.assertEqual((h.logs[1].message, h.logs[2].message), ("unload", "disabled"))
            h.reply(pick(4, 1))
            self.assertEqual(h.page.title, "second")

    def test_direct_tab_is_opt_in_for_a_single_active_entry(self):
        first = plugin("first", 'SDK.UI.addMenu{title="甲", tab="观测",direct=true,onClick=click}')
        second = plugin("second", 'SDK.UI.addMenu{title="乙",tab="观测",onClick=click}')
        for h, r, pick in self.sessions(first, second):
            self.assertTrue(r.open(r, h.close, "snow.center"))
            self.assertFalse(h.page.groups[4].direct)
            bad = pick(1, 1)
            bad.direct = 4
            h.reply(bad)
            self.assertEqual(len(h.alerts), 1)
            h.reply(pick(5, 2))
            self.assertTrue(h.page.groups[4].direct)
            self.assertEqual(labels(h.page.groups[4].rows), ["甲"])
            jump = pick(1, 0, "无匹配")
            jump.direct = 4
            h.reply(jump)
            self.assertEqual(h.page.title, "first")
            h.reply(None)
            self.assertEqual((h.page.group, h.page.index, h.page.query), (1, 1, "无匹配"))
            bad.direct = 5
            h.reply(bad)
            self.assertEqual((len(h.alerts), len(h.writes)), (2, 1))
            h.reply(pick(5, 2))
            self.assertFalse(h.page.groups[4].direct)
            self.assertEqual(labels(h.page.groups[4].rows), ["甲", "乙"])

    def test_readonly_or_missing_settings_does_not_run_the_mod(self):
        for h, r, pick in self.sessions(CUSTOM):
            h.readonly = True
            r.open(r, h.close, "snow.center")
            self.assertEqual(h.page.groups[5].rows[1].action, "查看信息")
            h.readonly = False  # A view-only reply must stay view-only.
            h.reply(pick(5, 1))
            self.assertIn("当前环境只支持查看模组信息", h.page.text)
            self.assertEqual((h.reads, len(h.writes)), (1, 0))
            h.reply(None)
            r.open(r, h.close, "snow.center")
            h.reject = True
            h.reply(pick(5, 1))
            self.assertIn("保存失败", h.alerts[1])
            self.assertEqual(h.page.groups[5].rows[1].status, "已启用")
            self.assertEqual(len(h.writes), 0)

    def test_actions_follow_visible_state_and_require_both_settings_methods(self):
        for h, r, pick in self.sessions(CUSTOM):
            r.open(r, h.close, "snow.center")
            self.assertEqual(h.page.groups[5].rows[1].action, "停用模组")
            h.flags["example.custom_tab"] = False
            h.reply(pick(5, 1))
            self.assertFalse(h.flags["example.custom_tab"])
            self.assertEqual(h.page.groups[4].rows[1].status, "已停用")
            h.readonly = True
            h.reply(pick(4, 1))
            self.assertEqual(len(h.writes), 1)
        for method in ("isModEnabled", "setEnabled"):
            for h, r, pick in self.sessions(CUSTOM):
                h[method] = None
                r.open(r, h.close, "snow.center")
                self.assertEqual(h.page.groups[5].rows[1].action, "查看信息")
                h.reply(pick(5, 1))
                self.assertEqual(len(h.writes), 0)

    def test_disabled_unavailable_broken_and_empty_states(self):
        broken = plugin("broken", 'SDK.UI.addMenu{title="不应发布",onClick=click}\nerror("load failed")')
        unavailable = extension("missing", "error('unreachable')", "game.movies")
        for h, r, pick in self.sessions(broken, unavailable, HELLO):
            h.block["game.movies"] = True
            h.flags["example.hello"] = False
            self.assertTrue(r.open(r, h.close, "snow.center"))
            self.assertEqual([h.page.groups[4].rows[i].status for i in (1, 2, 3)],
                             ["加载失败", "暂不可用", "已停用"])
            self.assertEqual(labels(h.page.groups[3].rows), ["恢复默认期", "经典菜单", "关于单机中心"])
            h.reply(pick(4, 3))
            self.assertEqual(h.page.groups[4].rows[3].status, "已启用")
            self.assertIn("你好，单机玩法", labels(h.page.groups[3].rows))
        for h, r, pick in self.sessions():
            r.open(r, h.close, "snow.center")
            self.assertEqual(len(h.page.groups[4].rows), 0)
            self.assertIn("没有可管理", h.page.groups[4].empty)
            h.reply(pick(4, 1))
            self.assertEqual(len(h.writes), 0)

    def test_invalid_declarations_cannot_claim_a_management_tab(self):
        bad = ['placement="mods"', 'placement="tab"', 'tab="模组"', 'tab="模　组"', 'tab="历期 DLC"',
               'tab="模\u00a0组"', 'tab="模\u200b组"', 'tab="\u200b"',
               'tab="其他玩法"', 'tab="模组管理"', 'tab="八个字以上的名称"', 'tab=""', 'tab="a",placement="tools"',
               'direct=true', 'direct=1,tab="测试"', 'shortcut="riki"', 'shortcut="other"',
               'order=false', 'order=3.5', 'order=1000', 'order=math.mininteger', 'order="1"',
               'subtitle="a\\nb"', 'detail={}', 'action=""', 'keywords=string.rep("字",897)']
        plugins = [plugin("bad" + str(i), 'SDK.UI.addMenu{title="bad",onClick=click,' + x + '}')
                   for i, x in enumerate(bad)]
        for h, r, _ in self.sessions(*plugins, HELLO):
            self.assertTrue(r.open(r, h.close, "snow.center"))
            self.assertEqual(len(h.page.groups), 4)
            self.assertEqual(len(h.page.groups[4].rows), len(bad)+1)
            for i in range(1, len(bad)+1):
                self.assertEqual(h.page.groups[4].rows[i].status, "加载失败")
            self.assertEqual(h.page.groups[4].rows[len(bad)+1].status, "已启用")
            self.assertEqual(len(h.writes), 0)

    def test_user_scripts_see_copies_and_cannot_forge_management(self):
        forged = extension("probe", """
local menus=SDK.Mod.getMenus()
for _,entry in ipairs(menus) do
    assert(not entry.click and not entry.onClick and not entry.owner)
    if entry.id=="count" then entry.tab="模组"; entry.title="修改后的标题" end
end
assert(not SDK.Mod.canManage())
SDK.UI.showCatalog("普通目录", {{label="模组",manageMods=true,rows={
    {label="普通功能",status="已启用",detail="演示",action="测试"}
}}},function() SDK.UI.showDetail("普通页面", "完成") end)
""", "ui.catalog")
        for h, r, pick in self.sessions(CUSTOM, forged):
            r.open(r, h.close, "probe")
            self.assertIsNone(h.page.groups[1].rows[1].status)
            h.reply(pick(1, 1))
            self.assertEqual(h.page.title, "普通页面")
            self.assertEqual(len(h.writes), 0)
            r.open(r, h.close, "snow.center")
            self.assertEqual(labels(h.page.groups[4].rows), ["活动手册", "活动统计"])
            self.assertEqual(len(h.page.groups[5].rows), 2)

    def test_api1_separate_manager_still_supported(self):
        older = extension("snow.center", """
SDK.UI.showCatalog("旧版中心", {{label="其他",rows={
    {key="manager",label="模组管理",detail="本机",action="管理模组"}
}}}, function() SDK.Mod.openManager() end)
""", "ui.catalog")
        for h, r, pick in self.sessions(HELLO, center=older):
            r.open(r, h.close, "snow.center")
            h.reply(pick(1, 1))
            self.assertEqual(h.page.groups[1].rows[1].action, "停用模组")
            h.reply(pick(1, 1))
            self.assertEqual(h.page.groups[1].rows[1].action, "启用模组")
            h.reply(None)
            self.assertEqual(h.page.title, "旧版中心")
