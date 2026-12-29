"""Run the same contracts against separately loaded Lua and a standalone build."""
from pathlib import Path
import unittest

import modsdk_core as core


HOST = """
local h = {enabled = true, alerts = {}, logs = {}, past = {}, reads = 0, closed = 0}
h.data = {
  {id=36, name="样本名", hasMain=true, current=true, private="hidden"},
  {id=12, name="　 ", current=false}, {id=-1}, {id=0}, {id=7, name=string.rep("花", 513)},
}
function h.has(c) return c=="ui.menu" or (h.enabled and c=="game.activities") end
function h.log(level, id, message) table.insert(h.logs, {level=level, id=id, message=message}) end
function h.activities() h.reads = h.reads + 1 return h.data end
function h.notify(s) table.insert(h.alerts, s) end
function h.present(p, cb)
    if h.fail then return false end
    h.page, h.reply = p, cb
    table.insert(h.past, p)
end
function h.close() h.closed = h.closed + 1 end
return h
"""


def mod(script, ident="demo", activities=True):
    meta = dict(id=ident, name='引号 " 和反斜杠 \\', version="1.0.0", entry="main.lua", api=1,
                capabilities=["ui.menu", "game.activities"] if activities else ["ui.menu"])
    return core.Mod(Path(__file__).parent / ident, meta, "local SDK=...\n" + script)


def entry(body, ident="demo", activities=True):
    return mod('local m=SDK.Mod.register()\nm:onReady(function()\n'
               ' SDK.UI.addMenu{title=m.id, onClick=function()\n' + body + '\n end}\nend)', ident, activities)


class RuntimeTests(unittest.TestCase):
    def sessions(self, *mods):
        for kind in ("source", "bundle"):
            with self.subTest(kind=kind):
                lua = core.make_lua()
                host = lua.execute(HOST)
                if kind == "source":
                    instance = core.build_runtime(lua, mods, host)
                else:
                    instance = lua.execute(core.render_bundle(list(mods)))(host)
                yield host, instance

    def test_lifecycle_and_stale_callbacks(self):
        plugin = mod("""
local m=SDK.Mod.register({id="demo", name='引号 " 和反斜杠 \\\\', version="1.0.0"})
assert(SDK.version=='0.6.0' and SDK.apiVersion==1)
local counter=0
m:onReady(function()
    print('ready', m.id)
    SDK.UI.addMenu{title=m.name, onClick=function()
        counter=counter+1
        SDK.UI.showDetail('会话', tostring(counter))
    end}
end)
m:onUnload(function() SDK.Log.info('unloaded') end)
""")
        for h, r in self.sessions(plugin):
            self.assertTrue(r.available(r))
            self.assertEqual(len(h.logs), 0)
            self.assertTrue(r.open(r, h.close))
            self.assertEqual(len(h.logs), 1)
            self.assertEqual(h.logs[1].message, "ready\tdemo")
            old = h.reply
            self.assertTrue(old(1))
            self.assertEqual(h.page.text, "1")
            self.assertFalse(old(1))
            h.reply(None)
            h.reply(None)
            self.assertEqual(h.closed, 1)
            r.open(r, h.close)
            h.reply(1)
            self.assertEqual(h.page.text, "2")
            stale = h.reply
            r.reset(r)
            r.reset(r)
            self.assertFalse(stale(None))
            self.assertEqual(h.logs[2].message, "unloaded")
            self.assertEqual(len(h.logs), 2)
            r.open(r, h.close)
            h.reply(1)
            self.assertEqual(h.page.text, "1")
            self.assertFalse(stale(None))

    def test_snapshots_are_projection_copies_and_lazy(self):
        plugin = entry("""
local a = SDK.Game.getActivities()
assert(#a==3 and a[1].name=="样本名" and a[1].private==nil and a[1].current)
assert(a[2].name=="第 12 期" and a[3].name==string.rep("花",511).."…")
a[1].id=111
local b = SDK.Game.getActivities()
assert(b[1].id==36)
SDK.UI.showList("活动",{{label="第一项",short="详情",data=b[1]}},function(row,index)
    local fresh = SDK.Game.getActivities()
    assert(index==1 and row.data.name=="样本名")
    SDK.UI.showDetail(row.label,fresh[1].name)
end)
""")
        for h, r in self.sessions(plugin):
            r.open(r, h.close)
            self.assertEqual(h.reads, 0)
            h.reply(1)
            self.assertEqual(h.reads, 1)
            self.assertEqual(h.data[1].id, 36)
            self.assertIsNone(h.page.rows[1].data)
            h.data[1].name = "下次点击刷新"
            h.reply(1)
            self.assertEqual(h.page.text, "下次点击刷新")
            h.reply(None)
            self.assertEqual(h.reads, 2)
            self.assertEqual(h.page.rows[1].short, "详情")
            self.assertEqual(len(h.logs), 0)

    def test_scopes_are_separate_and_identical(self):
        a = entry("""
assert(Runtime==nil and instance==nil and host==nil and entries==nil and _G==nil)
assert(debug==nil and os==nil and io==nil and require==nil and load==nil and python==nil)
assert(string.dump==nil and math.randomseed==nil)
leaked=1
table.insert = nil
string.rep = nil
SDK.UI.showDetail("第一个", "独立")
""", "a")
        b = entry("""
assert(leaked==nil and table.insert and string.rep and m.id=="b")
SDK.UI.showDetail("第二个", "独立")
""", "b")
        for h, r in self.sessions(a, b):
            r.open(r, h.close)
            h.reply(1)
            self.assertEqual(h.page.title, "第一个")
            h.reply(None)
            h.reply(2)
            self.assertEqual(h.page.title, "第二个")
            self.assertEqual(len(h.logs), 0)

    def test_unavailable_capability_and_no_implicit_access(self):
        needs = entry("SDK.Game.getActivities()")
        missing = entry("SDK.Game.getActivities()", "public", activities=False)
        for h, r in self.sessions(needs, missing):
            h.enabled = False
            self.assertTrue(r.available(r))
            r.open(r, h.close)
            self.assertEqual(len(h.page.rows), 1)
            self.assertEqual(h.page.rows[1].label, "public")
            h.reply(1)
            self.assertIn("game.activities", h.logs[1].message)
            self.assertEqual(h.reads, 0)
            r.reset(r)
            h.enabled = True
            r.open(r, h.close)
            self.assertEqual(len(h.page.rows), 2)
        for h, r in self.sessions(needs):
            h.enabled = False
            self.assertFalse(r.available(r))
            self.assertFalse(r.open(r, h.close))
            self.assertEqual(h.closed, 1)

    def test_registration_faults_never_publish_a_partial_mod(self):
        scripts = [
            'SDK.Mod.register({})',
            'SDK.Mod.register(); SDK.Mod.register()',
            'local m=SDK.Mod.register()',
            'SDK.Mod.register():onReady(function() end)',
            'SDK.Mod.register():onReady(function() SDK.Game.getActivities() end)',
            'SDK.UI.addMenu({})',
            'SDK.Mod.register():onReady(function() SDK.UI.addMenu{title="部分",onClick=function() end}; error("X") end)',
            'SDK.Mod.register():onReady(function() for i=1,2 do SDK.UI.addMenu{title="重复",onClick=function() end} end end)',
        ]
        failures = [mod(s, "fault" + str(i)) for i, s in enumerate(scripts)]
        for h, r in self.sessions(*failures, entry('SDK.UI.notify("正常")', "normal")):
            r.open(r, h.close)
            self.assertEqual(len(h.logs), len(failures))
            self.assertEqual(len(h.page.rows), 1)
            self.assertEqual(h.page.rows[1].label, "normal")
            h.reply(1)
            self.assertEqual(h.alerts[1], "正常")
            self.assertEqual(h.page.title, "扩展功能")
            self.assertEqual(h.reads, 0)

    def test_menu_validation_error_recovery_and_back(self):
        mistakes = [
            'SDK.UI.showList("bad", { [2]={label="A"} })',
            'SDK.UI.showList("bad", {{label="A"}})',
            'SDK.UI.showList("bad", {{label="A",detail="B",short="超过七个汉字的名"}})',
            'SDK.UI.showDetail("bad",string.rep("x",2049))',
            'SDK.UI.showDetail("bad","ok"); SDK.UI.showDetail("bad2","no")',
            'SDK.UI.notify("bad\\n")',
            'SDK.UI.showDetail("bad",string.char(255))',
            'error({})',
        ]
        for h, r in self.sessions(*(entry(body, "case"+str(i)) for i, body in enumerate(mistakes)),
                                  entry('SDK.UI.showList("空", {})', "empty")):
            r.open(r, h.close)
            for i in range(1, len(mistakes) + 1):
                h.reply(i)
                self.assertEqual(h.page.title, "扩展功能")
                self.assertEqual(h.logs[i].level, "error")
                self.assertEqual(h.logs[i].id, "case" + str(i - 1))
            self.assertEqual(len(h.alerts), len(mistakes))
            h.reply(len(mistakes) + 1)
            self.assertEqual(h.page.text, "暂无可显示的项目。")
            h.reply(None)
            self.assertEqual(h.page.title, "扩展功能")
            h.fail = True
            self.assertFalse(r.open(r, h.close))
            self.assertEqual(h.closed, 1)
            self.assertFalse(h.reply(1))

    def test_two_menu_ids_and_repeated_navigation(self):
        plugin = mod("""
SDK.Mod.register():onReady(function()
    SDK.UI.addMenu{id="log.one",title="日志",onClick=function()
        SDK.Log.warn(string.rep('文',2100))
    end}
    SDK.UI.addMenu{id="list-2",title="清单",onClick=function()
        SDK.UI.showList("选项", {{label="说明",detail="第一行\\n第二行"}})
    end}
end)
""")
        for h, r in self.sessions(plugin):
            r.open(r, h.close)
            h.reply(1)
            self.assertEqual(len(h.logs[1].message), 2048)
            self.assertTrue(h.logs[1].message.endswith("…"))
            for _ in range(50):
                h.reply(2)
                h.reply(1)
                self.assertEqual(h.page.text, "第一行\n第二行")
                h.reply(None)
                h.reply(None)
            self.assertEqual(len(h.logs), 1)
            self.assertEqual(h.page.title, "扩展功能")
            self.assertEqual(h.reads, 0)
