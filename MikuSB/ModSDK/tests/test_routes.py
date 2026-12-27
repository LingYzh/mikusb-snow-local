"""Replay the center against the real local menu and history adapters."""
import unittest

import modsdk_core as core
import modsdk_native as native
import modsdk_routes as routes
from test_native import FIXTURE


MOCKS = r"""
FunctionType = {DLC=1, Welfare=2, DreamCard=3, Rogue3d=4}
locked = {}
FunctionRouter = {
    IsOpenById = function(id) return id and not locked[id] end,
    GoTo = function(id) routed = id end,
}
Gacha.OpenOfflinePools = function() recruited = true end
DreamCard = {OpenOfflinePeriods = function() picked = "dream" end}
Rogue3DLogic = {OpenOfflinePeriods = function() picked = "rogue" end}
Questionnaire.OpenQuestionnaire = function() openedSurvey = true end
Questionnaire.Clicking = function() clickedSurvey = true end
UI.Call2 = function() end
UI.ShowConnection = function() end
UE4.Timer.Add = function() end
json = {encode = function(t) return t end}
function me:CallGS(key, args)
    packets = packets + 1
    request, params = key, args
end
local original = UI.GetConfig
UI.GetConfig = function(name) return original(name == "StoryInfo" and "Theme" or name) end
DLC_Chapter = {tbChapter = {
    {nDLCId=23, nID=1, nType=1, tbLevel={7,8}},
    {nDLCId=23, nID=2, nType=1, tbLevel={9}},
}, IsPlot = function(id) return id < 9 end}
DLCLevel = {Get = function(id) return {nID=id} end}
for id, conf in pairs(DLC_Logic.tbActivityConf) do conf.nId = id end
DLC_Logic.tbActivityConf[23].tbOfflineGroups = {}
DLC_Logic.tbActivityConf[36].tbShopId = {147,148,145,146}
DLC_Logic.GetCurConf = function() return DLC_Logic.tbActivityConf[selected] end
DLC_Logic.CheckShowPreview = function() return false end
ShopLogic = {
    HasOfflineDlcShop = function(conf) assert(conf.nId == selected) return true end,
    OpenOfflineDlcShop = function(conf) shop = conf.nId end,
}
"""


class CenterRoutes(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.original = (native.CLIENT_PATCH / native.MENU).read_text(encoding="utf-8-sig")
        menu = routes.adapt_menu(cls.original)
        bridge = (native.NATIVE / "routes.inc.lua").read_text(encoding="utf-8")
        anchor = "function menu.Open()\n"
        cls.menu = native._once(menu, anchor, """
            local modHost = {has = function() return atHome() and not pending end}
        """ + bridge + "\nrouteTest = modHost\n" + anchor)
        history = (native.CLIENT_PATCH / native.HISTORY).read_text(encoding="utf-8-sig")
        activities = (native.NATIVE / "activities.inc.lua").read_text(encoding="utf-8")
        anchor = "function DLC_Logic.OpenOfflineHistory()\n"
        cls.history = routes.adapt_history(native._once(history, anchor, activities + "\n" + anchor))

    def replay(self, actions):
        lua = core.make_lua()
        for name, source in (("fixture", FIXTURE + MOCKS), ("menu", self.menu), ("history", self.history),
                             (self._testMethodName, actions)):
            lua.execute(source, name="@" + name)
        lua.execute("assert(writes == 0)")

    def test_read_only_catalog_and_destinations(self):
        self.replay("""
            assert(#routeTest.catalog() == 0 and #routeTest.destinations() == 0)
            login()
            local catalog = routeTest.catalog()
            assert(#catalog == 4 and catalog[1].id == 36 and catalog[2].id == 23)
            assert(catalog[1].summary:find("已配置活动商店") and catalog[1].condition:find("保存"))
            assert(catalog[2].name == "共用主题" and catalog[2].current)
            assert(catalog[2].summary:find("1 个章节") and catalog[2].summary:find("活动商店"))
            assert(catalog[3].name == "2023.07" and catalog[3].summary:find("1 项角色试用"))
            assert(catalog[4].summary:find("无主题首页") and not catalog[4].hasMain)
            catalog[1].name = "changed"
            locked[FunctionType.DLC] = true
            assert(routeTest.catalog()[1].condition:find("解锁"))
            local old = DLC_Logic.GetOfflineModActivities()
            assert(old[1].name == "本地译名" and not old[1].summary and not old[1].condition)
            local rows = routeTest.destinations()
            local expected = {"meal","house","gacha","pass","resign","wish","board","boss","dark",
                              "records","survey","inbox","survey-original","dream","rogue"}
            assert(#rows == #expected)
            for i, row in ipairs(rows) do
                assert(row.id == expected[i] and #row.label > 0)
                for k in pairs(row) do assert(k == "id" or k == "label") end
            end
            rows[1].id = "other"
            assert(routeTest.destinations()[1].id == "meal")
            assert(selected == 23 and packets == 0 and not window)
        """)

    def test_current_period_uses_native_content_and_shop_without_selecting(self):
        self.replay("""
            login()
            assert(routeTest.navigate("season", 23))
            assert(window.title == "第 23 期 DLC" and focus(2) == "活动商店")
            press(2)
            assert(shop == 23 and selected == 23 and packets == 0 and not window)
        """)

    def test_confirm_cancel_calendar_and_stale_choice(self):
        self.replay("""
            login()
            assert(routeTest.navigate("season", 36))
            assert(window.text:find("36") and window.text:find("保存") and packets == 0)
            assert(not routeTest.navigate("default"))
            press("back")
            assert(window.title:find("单机玩法") and packets == 0)
            press()
            assert(routeTest.navigate("season", 36))
            DLC_Logic.tbActivityConf[36].tbCondition = false
            press("ok")
            assert(window.title:find("单机玩法") and packets == 0)
            press()
            DLC_Logic.tbActivityConf[36].tbCondition = true
            assert(routeTest.navigate("season", 36))
            local box = press("ok")
            box.ok()
            frame()
            assert(request == "DLCLogic_CheckOpenAct" and params.nDlcId == 36 and packets == 1)
            assert(routeTest.navigate("default") and window.text:find("恢复默认"))
            assert(packets == 1)
            press("ok")
            assert(request == "DLCLogic_CheckOpenAct" and params.nDlcId == 0 and packets == 2)
        """)

    def test_invalid_routes_reconnect_and_feature_gates(self):
        self.replay("""
            assert(not routeTest.navigate("meal"))
            login()
            for _, id in ipairs({0,-1,1.5,"23",{},15,9,29}) do assert(not routeTest.navigate("season", id)) end
            for _, key in ipairs({"confirm", "select", "CallGS", "legacy", "mods", "dlc"}) do
                assert(not routeTest.navigate(key))
            end
            assert(not routeTest.navigate("meal", 1) and not routeTest.navigate("default", 0))
            locked[FunctionType.DLC] = true
            assert(not routeTest.navigate("season", 23) and not routeTest.navigate("default"))
            locked = {}
            assert(routeTest.navigate("season", 36))
            press("ok", true)
            events[Event.ConnectBreaken]()
            login()
            frame()
            assert(not window and packets == 0)
            locked[FunctionType.DreamCard] = true
            Rogue3DLogic, Gacha, Questionnaire.CurID = nil, nil, 0
            assert(#routeTest.destinations() == 11)
            for _, key in ipairs({"dream","rogue","gacha","survey-original"}) do
                assert(not routeTest.navigate(key))
            end
            assert(not openedSurvey and not picked and not recruited and packets == 0)
        """)

    def test_existing_entry_points_and_list_only_dispatch(self):
        self.replay("""
            login()
            NativeSoloMenu.Open()
            assert(focus(3) == "历期 DLC" and focus(4) == "历期招募")
            press(4)
            assert(recruited and not window)
            recruited, locked[FunctionType.Welfare] = false, true
            assert(routeTest.navigate("gacha") and routed == FunctionType.Welfare and not recruited)
            assert(routeTest.navigate("survey-original") and openedSurvey and clickedSurvey)
            assert(routeTest.navigate("dream") and picked == "dream")
            assert(routeTest.navigate("rogue") and picked == "rogue")
            assert(packets == 0)
            assert(routeTest.navigate("meal"))
            assert(request == "LocalSolo_Menu" and params.sAction == "list" and params.sTopic == "meal")
            assert(not params.nChoice and not params.sOffer and not routeTest.navigate("house"))
            assert(packets == 1)
        """)

    def test_anchors_fail_closed(self):
        with self.assertRaises(core.SDKError):
            routes.adapt_menu(self.menu)
        with self.assertRaises(core.SDKError):
            routes.adapt_menu(self.original.replace("历期招募", "changed"))
        with self.assertRaises(core.SDKError):
            routes.adapt_history(self.history)
