"""Host-only pool browser and exact navigation on the native canvas."""
import unittest

import modsdk_core as core
import modsdk_native as native
from test_canvas import MOCK, START
from test_season_gallery import DATA


POOLS = r"""
local requests, notices, access, cap, inside = {}, {}, true, true, false
modHost.has=function(key) assert(key=="game.navigation") return cap end
modHost.notify=function(text) notices[#notices+1]=text end
local cfgs = {}
local function register(id, p)
    cfgs[id]={nId=id,nType=p[2]<3 and 2 or 5,nProtectTag=p[2],
        tbPool={table.unpack(p,3)},sDes=tostring(p[1])}
    return cfgs[id]
end
local seq=101
for _, slot in ipairs(seasonOrder[36]) do
    local link=seasonOffers[slot]
    for j=2,#link do
        link[j].ids={seq}
        register(seq,link[j])
        seq=seq+1
    end
end
local first=seasonOffers[65][2]
first.ids={101,500,1,2,3,4,5,6,7,8}
register(500,first) -- Identical rerun with its own navigation target.
register(1,first).tbPickUp={101}
register(2,first).nUpSelectFlag=1
register(3,first).nType=6
register(4,first).nProtectTag=3
register(5,first).tbPool={first[4],first[3]}
register(6,first).tbPool={first[3]}
register(7,first).nId=101
register(8,first).sDes="not-numeric"
Gacha.tbGacha=cfgs
Gacha.GetCfg=function(id) return cfgs[id] end
Gacha.OpenOfflinePool=function(id)
    assert(not inside and cfgs[id] and type(id)=="number")
    requests[#requests+1]=id
    if flags.busy then return false,"稍后再试" end
    return true
end
local function start()
    assert(open(36))
    view.seasonAt=function(g,i,navigate)
        if g==1 and i==36 and (not navigate or access) then return 36 end
    end
    search("36")
    assert(contains("招募图鉴") and looks==0 and not next(queries))
    press(890,554)
    assert(contains("本期卡池") and contains("共 6 项") and #loads==6)
    assert(#requests==0 and not view.result)
end
"""


class SeasonNavigation(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.program = "\n".join([MOCK, *(native._fragment(k) for k in native.CANVAS_FRAGMENTS),
                                 START, DATA, POOLS])

    def replay(self, test):
        core.make_lua().execute(self.program + "\n" + test, name="@" + self._testMethodName)

    def test_exact_signatures_and_bonus_links(self):
        self.replay("""
            local s=seasonRewards(36)
            assert(s.pools==12 and #s.offers==13)
            assert(s.offers[1].id==101 and s.offers[2].id==500 and s.offers[3].id==102)
            local lead=s.role[1]
            assert(not lead.links and not s.offers[1].members)
            assert(#seasonItemOffers(s,lead)==3 and s.offers[2].lead==lead)
            for _,p in ipairs(s.offers) do
                assert(#seasonPoolMembers(s,p)==12 and p.members[1]==p.lead)
                local seen={}
                for _,item in ipairs(p.members) do
                    assert(not seen[item] and item.kind~="item")
                    seen[item]=true
                end
            end
            for _,extra in ipairs(s.item) do
                local seen={}
                for _,p in ipairs(seasonItemOffers(s,extra)) do
                    assert(not seen[p.id])
                    seen[p.id]=true
                    if extra.piece then assert(p.lead.kind=="role") end
                    if extra.bonus=="累计奖励" then assert(p.signature[2]==3) end
                end
                assert(#extra.links>0)
            end
            assert(#requests==0)
        """)

    def test_ignore_client_only_mirrors_but_keep_each_verified_rerun(self):
        self.replay("""
            for _,slot in ipairs(seasonOrder[36]) do
                local link=seasonOffers[slot]
                for j=2,#link do
                    local p=link[j]
                    register(1000+p.ids[1],p)
                end
            end
            local s=seasonRewards(36)
            assert(#s.offers==13 and s.offers[1].id==101 and s.offers[2].id==500)
            for _,p in ipairs(s.offers) do assert(p.id<1000) end
            cfgs[101]=nil
            s=seasonRewards(36)
            assert(#s.offers==12 and s.offers[1].id==500)
            assert(#requests==0)
        """)

    def test_search_matches_featured_names_and_not_every_ordinary_drop(self):
        self.replay("""
            assert(open(36))
            view.seasonAt=function(g,i) if g==1 and i==36 then return 36 end end
            search("第３６期")
            assert(contains("招募图鉴") and looks==0)
            for _,term in ipairs({"角色甲","角色甲 套装","角色甲 · 套装","特选65","武器 甲"}) do
                search(term)
                assert(contains("招募图鉴") and contains("1 项"),term)
            end
            search("样本1-8")
            assert(contains("没有匹配") and not contains("招募图鉴") and looks==6)
            search("角色甲")
            assert(looks==6 and #loads==0 and not next(queries))
            press(890,554)
            assert(contains("本期卡池") and #loads==6)
            press(642,32)
            assert(contains("本期试用") and #loads==7)
            esc()
            assert(inputValue()=="角色甲" and contains("招募图鉴"))
            press(0,234)
            assert(not contains("招募图鉴"))
        """)

    def test_rerun_members_source_popup_and_return_on_same_screen(self):
        self.replay("""
            start()
            local screen=view.screen
            press(758,145)
            assert(contains("共 13 个卡池") and contains("#101") and contains("#500"))
            press(364,324)
            press(1076,758)
            assert(contains("返回卡池") and contains("编号 #500") and contains("共 12 项"))
            assert(not contains("本期卡池") and not contains("个来源"))
            press(1284,145)
            assert(#requests==1 and requests[1]==500 and not view.result)
            press(1354,35)
            press(364,466)
            assert(contains("返回池内") and not contains("关联卡池") and contains("物品详情"))
            assert(not hit(738,40) and contains("编号 500"))
            local popup=false
            UI.IsOpen=function(k) return popup end
            UI.Open=function(k,g,d,p,l,n)
                assert(k=="ItemInfo" and g==1 and d==77 and n==1)
                popup=true
                return {}
            end
            press(922,32)
            assert(popup and contains("返回池内"))
            popup=false
            press(1106,154)
            assert(not contains("物品详情") and not contains("打开招募"))
            esc()
            esc()
            assert(contains("2 / 2") and contains("编号 #500"))
            esc()
            press(1284,758)
            assert(#requests==2 and requests[2]==500)
            press(1076,758)
            assert(contains("2 / 2") and contains("编号 #500"))
            esc()
            esc()
            assert(contains("本期卡池") and not contains("打开招募"))
            esc()
            assert(view.screen==screen and inputValue()=="36" and not view.result)
        """)

    def test_source_page_filter_and_picker_selection_restore_with_no_growth(self):
        self.replay("""
            start()
            press(1384,145)
            press(364,466)
            assert(contains("关联卡池") and contains("返回招募"))
            press(1354,35)
            assert(contains("2 / "))
            press(732,32)
            assert(contains("返回来源") and contains("关联卡池"))
            press(1354,35)
            press(364,244)
            press(1284,758)
            local id=requests[1]
            press(1100,35)
            press(1354,35)
            press(1076,758)
            assert(contains("编号 #"..id))
            local fixed=count()
            for i=1,8 do
                press(364,466)
                assert(contains("返回池内") and not contains("关联卡池"))
                esc()
                esc()
                assert(contains("返回来源") and contains("2 / "))
                press(1076,758)
                assert(count()==fixed and contains("编号 #"..id))
            end
            esc()
            esc()
            assert(contains("返回招募") and contains("2 / ") and contains("关联卡池"))
            esc()
            assert(contains("共 3 项") and contains("附加奖励") and #requests==1)
            esc()
            assert(inputValue()=="36")
        """)

    def test_stale_missing_or_denied_pool_stays_on_page(self):
        self.replay("""
            start()
            press(758,145)
            UI.bOpenConnection=true
            press(1284,758)
            assert(#requests==0 and #notices==0)
            UI.bOpenConnection=false
            access=false
            press(1284,758)
            access,cap=true,false
            press(1284,758)
            cap=true
            cfgs[101].tbPool[2]="changed"
            press(1284,758)
            cfgs[101]=nil
            press(1284,758)
            assert(#requests==0 and #notices==4 and contains("查看池内"))
            register(101,first)
            flags.busy=true
            press(1284,758)
            assert(notices[5]=="稍后再试" and requests[1]==101)
            Gacha.OpenOfflinePool=nil
            press(1284,758)
            assert(#requests==1 and #notices==6 and not view.result)
            esc()
            esc()
            assert(inputValue()=="36")
        """)

    def test_current_title_survives_the_gallery_and_manual_switches(self):
        program=self.program.replace('current=i==31,','current=i==36,').replace(
            'label="样本 "..i,','label="第 "..i.." 期 · 寒夜与风中的漫长假日",')
        core.make_lua().execute(program + """
            start()
            assert(contains("（当前期）　共 6 项") and not contains("（当…"))
            press(766,32)
            press(890,32)
            assert(contains("（当前期）　共 6 项"))
        """, name="@" + self._testMethodName)

    def test_unavailable_index_keeps_template_and_source_navigation(self):
        self.replay("""
            Gacha.tbGacha=nil
            assert(open(36))
            assert(not contains("招募图鉴"))
            view.seasonAt=function(g,i) if i==36 then return 36 end end
            search("36")
            press(890,554)
            assert(not contains("本期卡池") and contains("共 6 项"))
            press(364,466)
            assert(not hit(740,40) and contains("返回招募"))
            press(922,32)
            assert(#notices==1 and contains("简介"))
            esc()
            esc()
            assert(not view.result and #requests==0)
        """)
