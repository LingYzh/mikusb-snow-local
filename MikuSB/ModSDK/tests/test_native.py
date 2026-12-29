"""Replay the actual local menu and history fragments with no client or network."""
from __future__ import annotations

import argparse
from contextlib import redirect_stdout
from dataclasses import replace
import io
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import modsdk_core as core
import modsdk_native as native

EXAMPLES = core.SDK_ROOT / "examples"
PROJECTS = [EXAMPLES / "season_browser", EXAMPLES / "hello"]

# Keep the event queue, selection and close callbacks separate. In particular,
# closing the old dialog and displaying its parent must happen in different frames.
FIXTURE = r"""
local queue = {}
local function enqueue(f) queue[#queue + 1] = f end
function frame()
    local batch = queue
    queue = {}
    for _, f in ipairs(batch) do f() end
end
Event = {Kickout=1, ConnectBreaken=2, ReloginFail=3, LoginFail=4}
events = {}
EventSystem = {On = function(id, f) events[id] = f end}
s2c = {Register = function() end}
Login, FunctionShield = {}, {}
Questionnaire = {CurID = 1, tbConfig = {{}}}
Gacha = {OpenOfflinePools = function() end}
identity, map, selected, reads, writes, packets = 40, 2, 23, 0, 0, 0
me = {
    Id = function() return identity end,
    GetAttribute = function(_, gid, id)
        assert(gid == 15 and id == 1)
        reads = reads + 1
        return selected
    end,
    SetAttribute = function() writes = writes + 1 end,
    CallGS = function() packets = packets + 1 end,
}
Map = {GetCurrentID = function() return map end}
GuideLogic = {IsGuiding = function() return guiding end}
UE4 = {
    Timer = {NextFrame = enqueue},
    UGameLibrary = {SoftPathToString = function(path) return path end},
    UUMGLibrary = {IsFileExist = function() return true end},
}
tips, logs = {}, {}
print = function(line) logs[#logs + 1] = line end
UI = {
    IsTop = function(name) return name == "Main" and not covered end,
    IsOpen = function(name) return window and window.kind == name end,
    GetUI = function() end,
    ShowTip = function(text) tips[#tips + 1] = text end,
    GetConfig = function(name)
        if name == "Theme" or name == "Activity" then return {UIWidgetClass="/Game/Fixture.Mock"} end
    end,
}
function UI.Open(kind, ...)
    assert(not window)
    local w = {kind = kind}
    window = w
    if kind == "Screen" then
        local grid, selection, ok, back = ...
        w.title, w.rows, w.ok, w.back = grid.tbSort.sDesc, grid.tbSort.tbRule, ok, back
        w.list = {TxtLevelSelect = {SetText = function(_, text) w.full = text end}}
        grid.tbSort.UI = w.list
        function w:OnTabClick(_, _, data) selection.tbSort[1] = data.idx end
    else
        assert(kind == "MessageBox")
        local text, ok, back, _, _, close = ...
        w.text, w.ok, w.back, w.close = text, ok, back, close
    end
    return w
end
function focus(i)
    window.list.ParentUI:OnTabClick(0, 0, {idx = i})
    return window.full
end
function press(action, delay)
    if type(action) == "number" then focus(action) action = "ok" end
    local w = assert(window)
    window = nil
    w[action or "back"]()
    if not delay then frame() end
    return w
end
function login()
    local epoch = NativeSoloMenu.BeginLogin()
    NativeSoloMenu.Advertised({nLocalMenuLogin = epoch, sLocalMenu = string.rep("a", 32)})
    assert(NativeSoloMenu.Ready())
end
function openMods()
    NativeSoloMenu.Open()
    assert(window.rows[#window.rows][1] == "扩展功能")
    press(#window.rows)
    assert(window.title == "扩展功能")
end
GetTime = function() return 1800000000 end
IsInTime = function(a, b) return a <= GetTime() and GetTime() < b end
Condition = {Check = function(cond) return cond ~= false end}
Activity = {
    GetActivityConfig = function(id) return {nId=id, nHide=0, sClass="gacha_try", sTitleDes="trial"} end,
    IsOpen = function() return true end,
}
GachaTry = {GetConfig = function() return true end}
local names = {["ui.TxtDLC12.BtnStory"]="共用主题", ["fixture.title"]="本地译名"}
Text = function(key) return names[key] or key end
DLC_Logic = {nGID=15, ActId=1, tbActivityConf={
    [36]={sMainUI="Theme", sDes="fixture.title"},
    [23]={sMainUI="Theme"},
    [15]={sMainUI="Theme", tbCondition=false},
    [9]={sMainUI="Missing"},
    [4]={sMainUI="Missing", sOfflineMonth="2307", tbTryID={3}},
    [1]={tbTryID={5}},
}}
for _, row in pairs(DLC_Logic.tbActivityConf) do row.nEnterStartTime, row.nCloseEndTime = 5, 10 end
"""


class NativeBridge(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.mods = core.load_project(PROJECTS)
        cls.sources = native.render_adapters(cls.mods)

    def replay(self, actions, sources=None):
        lua = core.make_lua()
        lua.execute(FIXTURE, name="@mock-host")
        for name, source in (sources or self.sources).items():
            lua.execute(source, name="@" + name)
        lua.execute(actions, name="@test-" + self._testMethodName)
        lua.execute("assert(packets == 0 and writes == 0)", name="@read-only")

    def test_menu_and_season_round_trip(self):
        self.replay("""
            login()
            NativeSoloMenu.Open()
            local expected = {"体力补给", "基地总览", "历期 DLC", "历期招募", "通行证", "补签",
                "星愿", "棋盘任务", "世界首领", "暗区", "战绩里程", "本机问卷", "反馈记录", "原问卷", "扩展功能"}
            assert(#window.rows == #expected)
            for i, label in ipairs(expected) do assert(window.rows[i][1] == label) end
            press(#window.rows)
            assert(window.title == "扩展功能" and #window.rows == 2 and reads == 0)
            assert(focus(1) == "历期速览" and focus(2) == "你好，单机玩法")
            press(1)
            assert(window.title == "历期速览" and reads == 1)
            assert(focus(1) == "有主题首页（2 期）" and focus(2) == "无主题首页（2 期）")
            press(1)
            assert(window.rows[1][1] == "第36期" and window.rows[2][1] == "当前23期")
            assert(focus(1):find("本地译名") and focus(2):find("共用主题"))
            press(2)
            assert(window.text:find("当前选中：是"))
            local closed = press("close")
            closed.ok()
            frame()
            assert(window.title == "有主题首页（2 期）")
            press()
            press(2)
            assert(focus(1):find("2023.07", 1, true))
            press(2)
            assert(window.text:find("第 1 期") and window.text:find("主题首页：无"))
            press("ok")
            press()
            press()
            assert(window.title == "扩展功能" and selected == 23 and reads == 1)
            press(2)
            assert(window.text:find("这是我的第一个菜单扩展。"))
            press()
            press()
            assert(window.title:find("单机玩法"))
            selected = 36
            press(#window.rows)
            press(1)
            press(1)
            assert(reads == 2 and window.rows[1][1] == "当前36期")
        """)

    def test_native_gates_and_delayed_callbacks(self):
        self.replay("""
            NativeSoloMenu.Open()
            assert(not window)
            login()
            for _, change in ipairs({
                function(v) Login.bOffLine = v end, function(v) guiding = v end,
                function(v) FunctionShield.bEnable = v end, function(v) covered = v end,
                function(v) map = v and 76 or 2 end, function(v) identity = v and 41 or 40 end,
            }) do
                change(true)
                NativeSoloMenu.Open()
                assert(not window)
                change(false)
            end
            for _, ev in pairs(Event) do
                openMods()
                press(2)
                press("ok", true)
                events[ev]()
                assert(not NativeSoloMenu.Ready())
                login() -- Intentionally reuse the same mock identity and session string.
                frame()
                assert(not window and reads == 0)
            end
            NativeSoloMenu.Open()
            press(#window.rows, true)
            login()
            frame()
            assert(not window)
            openMods()
            press(1, true)
            guiding = true
            frame()
            assert(not window and reads == 0)
        """)

    def test_unavailable_capability_and_fresh_snapshot(self):
        self.replay("""
            local conf = DLC_Logic.tbActivityConf
            DLC_Logic.tbActivityConf = nil
            login()
            openMods()
            assert(#window.rows == 1 and focus(1) == "你好，单机玩法")
            press()
            press()
            DLC_Logic.tbActivityConf = {}
            login()
            openMods()
            press(1)
            assert(window.text:find("当前没有可浏览的期次"))
            DLC_Logic.tbActivityConf = conf
            local rows = DLC_Logic.GetOfflineModActivities()
            assert(#rows == 4 and rows[1].id == 36 and rows[4].id == 1)
            for _, row in ipairs(rows) do
                for key in pairs(row) do
                    assert(key == "id" or key == "name" or key == "hasMain" or key == "current")
                end
            end
            rows[1].name, rows[2].current = "changed", false
            local fresh = DLC_Logic.GetOfflineModActivities()
            assert(fresh[1].name == "本地译名" and fresh[2].current)
        """)

    def test_failed_dialog_and_failed_fallback_do_not_break_the_session(self):
        self.replay("""
            login()
            openMods()
            local original = UI.Open
            UI.Open = function(kind, ...)
                if kind == "Screen" then return original(kind, ...) end
            end
            local stale = press(2)
            assert(window.title:find("单机玩法") and logs[#logs]:find("宿主未能打开页面"))
            stale.ok()
            frame()
            assert(window.title:find("单机玩法"))
            UI.Open = function() error("mock widget failure") end
            press(#window.rows)
            assert(not window and tips[#tips]:find("单机玩法菜单暂时无法打开"))
            UI.Open = original
            openMods()
            press(2)
            assert(window.kind == "MessageBox")
        """)

    def test_double_submit_keeps_first_page_live(self):
        self.replay("""
            login()
            NativeSoloMenu.Open()
            local old = press(#window.rows, true)
            old.ok()
            frame()
            assert(window.title == "扩展功能")
            press(2)
            assert(window.kind == "MessageBox")
            press()
            assert(window.title == "扩展功能")
        """)

    def test_lazy_load_lexical_scope_and_session_reset(self):
        hello = replace(self.mods[1], source="""
            local SDK = ...
            assert(var == nil and menu == nil and login == nil and token == nil)
            assert(modHost == nil and makeModFactory == nil and me == nil and DLC_Logic == nil)
            local mod = SDK.Mod.register()
            mod:onReady(function()
                SDK.Log.info("ready")
                SDK.UI.addMenu({title = mod.name, onClick = function() end})
            end)
            mod:onUnload(function() SDK.Log.info("unload") end)
        """)
        menu = (native.CLIENT_PATCH / native.MENU).read_text(encoding="utf-8-sig")
        baseline = {native.ONLINE: ("menu", lambda text: text + menu), native.LOGIC: ("history", str)}
        transform = native.extend_transforms(baseline, [hello])[native.ONLINE][1]
        source = transform("local var = {private = true}\n")
        self.replay("""
            login()
            NativeSoloMenu.Open()
            assert(#logs == 0)
            press(#window.rows)
            assert(#logs == 1 and logs[1]:find("ready"))
            press()
            press(#window.rows)
            assert(#logs == 1)
            press()
            press()
            events[Event.Kickout]()
            login()
            assert(#logs == 2 and logs[2]:find("unload"))
            openMods()
            assert(#logs == 3 and logs[3]:find("ready"))
        """, {native.MENU: source})

    def test_no_entry_when_all_mods_are_unavailable(self):
        self.replay("""
            DLC_Logic.tbActivityConf = nil
            login()
            NativeSoloMenu.Open()
            assert(#window.rows == 14 and window.rows[14][1] == "原问卷")
        """, native.render_adapters(self.mods[:1]))

    def test_build_composition_and_no_mod_passthrough(self):
        def adapter(name):
            source = (native.CLIENT_PATCH / name).read_text(encoding="utf-8-sig")
            return lambda text: text + source

        baseline = {
            native.ONLINE: ("menu", adapter(native.MENU)),
            native.LOGIC: ("history", adapter(native.HISTORY)),
            "other.lua": ("other", str.upper),
        }
        self.assertEqual(native.extend_transforms(baseline, []), baseline)
        self.assertEqual(native.render_adapters([]), {})
        combined = native.extend_transforms(baseline, self.mods)
        self.assertIs(combined["other.lua"], baseline["other.lua"])
        self.assertEqual(baseline[native.ONLINE][0], "menu")
        self.assertEqual(combined[native.LOGIC][1](""), self.sources[native.HISTORY])
        self.assertEqual(combined[native.ONLINE][1](""), self.sources[native.MENU])
        duplicate = native.extend_transforms(combined, self.mods)
        for name in (native.ONLINE, native.LOGIC):
            with self.assertRaises(core.SDKError):
                duplicate[name][1]("")
        with self.assertRaises(core.SDKError):
            native.extend_transforms({}, self.mods)

    def test_preview_new_directory_only(self):
        parser = argparse.ArgumentParser()
        native.add_parser(parser.add_subparsers())
        with TemporaryDirectory() as tmp:
            out = Path(tmp) / "审阅目录"
            args = parser.parse_args(["native", *map(str, PROJECTS), "--out", str(out)])
            with redirect_stdout(io.StringIO()):
                self.assertEqual(args.run(args), 0)
            files = {p.relative_to(out).as_posix(): p.read_bytes() for p in out.rglob("*") if p.is_file()}
            self.assertEqual(files, {k: v.encode("utf-8") for k, v in self.sources.items()})
            with self.assertRaises(core.SDKError):
                args.run(args)
            args.out = native.CLIENT_PATCH
            with self.assertRaises(core.SDKError):
                args.run(args)


if __name__ == "__main__":
    unittest.main()
