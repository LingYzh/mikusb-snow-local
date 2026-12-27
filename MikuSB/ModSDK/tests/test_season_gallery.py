"""Exercise the integrated native reader. No game data or installed art required."""
import importlib.util
import unittest

import modsdk_core as core
import modsdk_native as native
from test_canvas import MOCK, START

DATA = r"""
local pool, template, strings, paintings = {}, {}, {}, {}
local queries, loads, looks = {}, {}, 0
local index = 0
local flags = {deny=false}
local function mock(g, label)
    local key = seasonKey(g)
    if template[key] then return template[key] end
    index = index + 1
    local name = "entry."..index
    local t = {Icon=index, Color=5, I18N=name}
    template[key] = t
    strings[name] = label or "对象"..index
    strings[name.."_title"] = "套装"
    strings[name.."_des"] = "<b>简介</>\\n"..string.rep("雪",g[1]==5 and 746 or 12).."末句"
    local group = g[1]==1 and "GirlIcon" or g[1]==2 and "Arms" or "Props"
    paintings[index] = "/Game/UI/Icon/"..group.."/a.a"
    if g[1]==1 then paintings[1000+index] = "/Game/UI/Pose/Girl/b.b" end
    return t
end
local function drop(g, up, weight)
    return {nUpTag=up, nWeight=weight or 100,tbGDPL=g}
end
for _,slot in ipairs(seasonOrder[36]) do
    local link=seasonOffers[slot]
    local g={}
    for v in link[1]:gmatch("%d+") do g[#g+1]=tonumber(v) end
    local t = mock(g,slot==65 and "角色甲" or slot==66 and "武器甲" or nil)
    for i=2,#link do
        local p=link[i]
        strings["gacha."..p[1].."_name"]=(i==2 and "标准" or "特选")..slot
        pool[p[4]]={drop(g,1)}
        if not pool[p[3]] then
            local extra = {}
            for j=1,11 do
                local base={p[2]%2==1 and 1 or 2,77,j,1}
                mock(base,"样本"..base[1].."-"..j).Color=4
                extra[j]=drop(base)
            end
            extra[#extra+1]=extra[1]
            extra[#extra+1]=drop({1,78,1,1},1,0)
            pool[p[3]]=extra
        end
    end
end
mock({5,4,1,1},"提取物").EXIcon=810
paintings[810]="/Game/UI/Icon/GirlIcon/portrait.portrait"
mock({5,2,1,1},"识别码")
mock({5,3,1,1},"随机箱")
function Text(key) return strings[key] or key end
UE4.UItem={FindTemplate=function(...)
    looks=looks+1
    return template[seasonKey({...})]
end}
Item={Character2Piece=function(...) return {{5,4,1,1,60},{5,2,1,1,25}} end}
Gacha={
    GetPoolCfg=function(name)
        if flags.fail then error("table is unavailable") end
        queries[name]=(queries[name] or 0)+1
        return pool[name]
    end,
    tbWeaponExtra={[5]={{5,2,1,1,25}},[4]={{5,2,1,1,5}}},
    tbGachaAccumulateBox={[3]={nAccumulate=165,tbExtraBox={5,3,1,1,1},tbExtraTokens={{5,2,1,1,25}}}},
}
Resource={
    Get=function(i)
        if i==9999 then return "/Game/UI/Picture/DLC36/main.main" end
        if not flags.deny then return paintings[i] end
    end,
    GetPaintingID=function(i,k)
        if k=="p4" then return i+1000 end
        if k=="p2" then return i end
    end,
}
UE4.UUMGLibrary.IsFileExist=function() return true end
function GetTexture(w,i)
    loads[#loads+1]=i
    function w:SetBrushFromTexture(t,match)
        self.bound=t.id
        self.Brush={ImageSize={X=i>1000 and 400 or 200,Y=i>1000 and 800 or 200}}
    end
    return {id=i,Cast=function() return false end}
end
DLC_Logic={GetOfflineModDetails=function(i)
    assert(i==36)
    return {text="本期试用",picture=9999,chapters="主线与复刻"}
end}
local function press(x,y)
    assert(hit(x+6,y+6),x..","..y.." is not visible")
    geometry()
end
local function esc()
    local f=state().screen.CanEsc()
    assert(type(f)=="function")
    f()
    geometry()
end
local function launch()
    assert(open(36))
    view.seasonAt=function(g,i) if g==1 then return 36 end end
    search("36")
    assert(inputValue()=="36" and not next(queries))
    press(1102,580)
    assert(contains("剧情") and contains("概览") and contains("当期招募"))
    assert(not next(queries) and #loads==1)
end
local function visibleArt()
    local ids={}
    for _,child in ipairs(children) do
        if child.bound and child.visibility==2 then ids[#ids+1]=child.bound end
    end
    return ids
end
"""


class SeasonGallery(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.program = "\n".join([MOCK, *(native._fragment(k) for k in native.CANVAS_FRAGMENTS), START, DATA])

    def replay(self, test):
        lua = core.make_lua()
        lua.execute(self.program + "\n" + test, name="@" + self._testMethodName)

    def test_role_weapon_bonus_and_conditional_amounts(self):
        self.replay("""
            local s=seasonRewards(36)
            assert(s.skipped==0 and s.pools==12)
            assert(#s.role==14 and #s.weapon==14 and #s.item==3 and #s.featured==6)
            assert(s.featured[1]==s.role[1] and s.featured[2]==s.weapon[1])
            assert(s.role[1].label=="角色甲 · 套装" and s.weapon[1].label=="武器甲")
            assert(#s.role[1].sources==2 and #s.role[4].sources==6)
            assert(seasonItemText(s.role[1]):find("提取物 × 60"))
            assert(seasonItemText(s.weapon[1]):find("附赠"))
            local seen={}
            for _,reward in ipairs(s.item) do
                local description=seasonItemText(reward)
                assert(not description:find("<b>") and not description:find("entry%."))
                seen[reward.label]=description
            end
            assert(seen["随机箱"]:find("165 次　× 1"))
            assert(seen["识别码"]:find("重复获得 角色甲 · 套装　× 25"))
            assert(seen["识别码"]:find("紫色武器时附赠　× 5"))
            for _,n in pairs(queries) do assert(n==1) end
            assert(#loads==0 and #seasonRewards(29).featured==0)
        """)

    def test_story_photo_tabs_filters_and_back_preserve_selection(self):
        self.replay("""
            launch()
            local original = view.screen
            press(766,32)
            assert(contains("罗森兰") and contains("主线与复刻") and not next(queries))
            press(1106,154)
            assert(contains("返回详情") and not contains("当期招募") and #loads==1)
            esc()
            assert(contains("罗森兰"))
            press(890,32)
            assert(contains("角色甲 · 套装") and contains("武器甲") and contains("共 6 项"))
            assert(#visibleArt()==6 and #loads==7)
            local resolved=looks
            press(364,466)
            assert(contains("返回招募") and contains("简介") and contains("标准65") and contains("特选65"))
            assert(#visibleArt()==1 and visibleArt()[1]>1000 and #loads==8)
            press(1106,154)
            assert(contains("图片预览") and #loads==8)
            press(332,32)
            press(332,32)
            assert(#visibleArt()==6 and #loads==8)
            press(1088,145)
            press(1354,35)
            press(1354,35)
            assert(contains("3 / 3") and #visibleArt()==2)
            press(1236,145)
            press(1354,35)
            assert(contains("2 / 3") and #visibleArt()==6)
            press(1088,145)
            assert(contains("3 / 3") and not hit(1180,570))
            press(364,466)
            esc()
            assert(contains("3 / 3"))
            press(1236,145)
            assert(contains("2 / 3"))
            press(766,32)
            assert(visibleArt()[1]==9999 and #visibleArt()==1)
            press(890,32)
            assert(contains("2 / 3") and looks==resolved)
            press(1384,145)
            assert(#visibleArt()==3 and contains("附加奖励"))
            assert(contains(" × 60") and contains(" × 25") and contains("165 次 × 1"))
            press(364,466)
            assert(contains("返回招募"))
            for i=1,15 do
                if not hit(1370,55) then break end
                geometry()
            end
            assert(contains("末句") or contains("获得方式") or contains("　× "))
            esc()
            assert(contains("共 3 项"))
            esc()
            assert(inputValue()=="36" and not view.result)
            assert(#visibleArt()==0 and view.screen==original and not contains("当期招募"))
            for _,n in pairs(queries) do assert(n==1) end
        """)

    def test_original_popup_and_sources_are_distinct_for_every_slot(self):
        self.replay("""
            local overlay, opens = nil, 0
            UI.IsOpen=function(name) assert(name=="ItemInfo") return overlay~=nil end
            UI.Open=function(name,g,d,p,l,n,...)
                assert(name=="ItemInfo" and not overlay and n==1 and select("#",...)==0)
                assert(template[seasonKey({g,d,p,l})])
                opens=opens+1
                overlay={g,d,p,l}
                return overlay
            end
            launch()
            local screen = view.screen
            press(890,32)
            assert(contains("来源 ›"))
            local before=#loads
            for i=1,6 do
                local x,y=364+(i-1)%3*392,250+(i-1)//3*280
                local art=visibleArt()[i]
                assert(hit(x+177,y+215))
                assert(overlay and contains("共 6 项") and not contains("返回招募"))
                assert(opens==i and view.screen==screen and #loads==before)
                assert(hit(x+120,y+81) and opens==i)
                overlay=nil
                assert(hit(x+177,y+216) and contains("返回招募") and not overlay)
                assert(#visibleArt()==1)
                esc()
                assert(visibleArt()[i]==art and opens==i)
                before=#loads
            end
            press(1236,145)
            press(1354,35)
            press(756,530)
            assert(overlay[1]==2 and contains("2 / 3") and #visibleArt()==6)
            overlay=nil
            press(1384,145)
            press(364,250)
            assert(overlay[1]==5 and overlay[2]==4 and #visibleArt()==3 and opens==8)
            overlay=nil
            assert(not hit(364,530) and not hit(365,747))
            assert(not view.result and not view.exitAll and view.screen==screen)
        """)

    def test_top_popup_gets_esc_without_changing_other_windows(self):
        self.replay("""
            UE4.EUIType={Top=8,Child=9}
            local stock=function() return false end
            local panel,mode
            UI.IsOpen=function() return panel~=nil end
            UI.Open=function()
                panel={nRuntimeOpenType=mode, CanEsc=stock}
                return panel
            end
            launch()
            press(890,32)
            UI.tbLoadingQueue={iteminfo=true}
            press(364,250)
            assert(not panel and not contains("返回招募"))
            UI.tbLoadingQueue={}
            mode=UE4.EUIType.Top
            press(364,250)
            assert(panel:CanEsc() and not stock())
            panel,mode=nil,UE4.EUIType.Child
            press(364,250)
            assert(panel.CanEsc==stock and not contains("返回招募"))
        """)

    def test_full_width_weapon_and_portrait_are_centered_at_multiple_scales(self):
        self.replay("""
            local paint,texture=Resource.GetPaintingID,GetTexture
            Resource.GetPaintingID=function(i,key)
                local path=paintings[i]
                if key=="p5" and path:find("/GirlIcon/") then return 1000+i end
                if key=="p7" and path:find("/Arms/") then
                    paintings[2000+i]="/Game/UI/Icon/Arms/Wp10Icon148/Frames/w.w"
                    return 2000+i
                end
                return paint(i,key)
            end
            function GetTexture(w,i)
                local data=texture(w,i)
                local apply=w.SetBrushFromTexture
                function w:SetBrushFromTexture(t,match)
                    apply(self,t,match)
                    if i>2000 and i~=9999 then self.Brush.ImageSize={X=600,Y=120}
                    elseif i>1000 and i~=9999 then self.Brush.ImageSize={X=400,Y=500} end
                end
                return data
            end
            for _,dpi in ipairs({1,1.5,2}) do
                configure(1920,1080,dpi)
                loads,queries={},{}
                launch()
                press(890,32)
                local scale=view.canvas.scale
                local n=0
                for _,w in ipairs(children) do
                    if w.bound and w.visibility==2 then
                        n=n+1
                        local weapon=w.bound>2000
                        assert(weapon==(n%2==0))
                        assert(math.abs(w.s.X/scale-(weapon and 350 or 96))<.001)
                        assert(math.abs(w.s.Y/scale-(weapon and 70 or 120))<.001)
                        assert(math.abs((w.p.X+w.s.X/2)/scale+800-(551+(n-1)%3*392))<.001)
                    end
                end
                assert(n==6)
            end
        """)

    def test_unavailable_popup_keeps_the_correct_article_and_page(self):
        self.replay("""
            launch()
            press(890,32)
            press(1236,145)
            press(1354,35)
            UI.IsOpen=function() return false end
            for _,problem in ipairs({"no widget","throw","missing template"}) do
                local saved=UE4.UItem.FindTemplate
                local calls=0
                UI.Open=function()
                    calls=calls+1
                    if problem=="throw" then error("offline") end
                end
                if problem=="missing template" then UE4.UItem.FindTemplate=function() end end
                press(364,250)
                assert(calls==(problem=="missing template" and 0 or 1))
                assert(contains("返回招募") and contains("简介") and contains("武器详情"))
                UE4.UItem.FindTemplate=saved
                esc()
                assert(contains("2 / 3") and #visibleArt()==6)
            end
            local live=false
            UI.IsOpen=function() return live end
            UI.Open=function() live=true error("already created") end
            press(364,250)
            assert(live and contains("2 / 3") and not contains("返回招募"))
        """)

    def test_shard_native_mask_is_reused_and_hidden_after_paging(self):
        self.replay("""
            local stock, masks=LoadWidget,{}
            Color={tbShadowHex={[5]={R=.1,G=.2,B=.3,A=1}}}
            function LoadWidget(path)
                if not path:find("uw_widgets_item_list",1,true) then return stock(path) end
                local panel=node("piece")
                local face, tint=node("character"),node("color")
                function face:GetParent() return panel end
                local donor={PanelPiece=panel,ImgPiece=face,ImgPieceQuality=tint}
                masks[#masks+1]=donor
                return donor
            end
            local function check(i,side)
                local layer=masks[i]
                assert(layer.PanelPiece.visibility==2 and layer.ImgPiece.bound==810)
                assert(layer.ImgPieceQuality.ink.G==.2)
                assert(math.abs(layer.PanelPiece.s.X-side)<.01 and math.abs(layer.PanelPiece.s.Y-side)<.01)
                assert(layer.PanelPiece.z<8006)
            end
            launch()
            press(890,32)
            assert(#masks==0)
            press(1384,145)
            check(1,116)
            assert(#masks==1)
            press(364,466)
            assert(masks[1].PanelPiece.visibility==3 and #masks==2)
            check(2,234)
            press(1106,154)
            check(2,666)
            esc()
            esc()
            check(1,116)
            assert(masks[2].PanelPiece.visibility==3)
            local fixed=count()
            for _=1,8 do
                press(1236,145)
                assert(masks[1].PanelPiece.visibility==3)
                press(1384,145)
                check(1,116)
                assert(count()==fixed and #masks==2)
            end
            esc()
            assert(masks[1].PanelPiece.visibility==3 and #visibleArt()==0)
        """)

    def test_shard_never_displays_the_empty_frame_alone(self):
        self.replay("""
            launch()
            press(890,32)
            press(1384,145)
            -- LoadWidget has no native mask in this fixture.
            assert(visibleArt()[1]==810)
            press(364,466)
            assert(visibleArt()[1]==810)
            esc()
            press(1236,145)
            paintings[810]=nil
            press(1384,145)
            assert(paintings[visibleArt()[1]]:find("/Pose/",1,true))
            press(1236,145)
            for i,path in pairs(paintings) do
                if path:find("/Pose/") or path:find("/GirlIcon/") then paintings[i]=nil end
            end
            press(1384,145)
            assert(contains("暂无图片") and #visibleArt()==2)
            press(364,466)
            assert(contains("简介") and #visibleArt()==0)
        """)

    def test_disappearing_assets_stale_clicks_and_bounded_widget_count(self):
        self.replay("""
            configure(1366,768,1.5)
            launch()
            press(890,32)
            press(364,466)
            esc()
            local fixed = count()
            flags.deny=true
            press(1236,145)
            press(1354,35)
            assert(#visibleArt()==0 and contains("暂无图片"))
            press(364,466)
            assert(#visibleArt()==0 and not hit(1110,157) and contains("简介"))
            esc()
            for i=1,30 do
                press(364,466)
                esc()
                press(642,32)
                press(890,32)
                assert(count()==fixed and #visibleArt()==0)
            end
            press(364,466)
            press(0,234)
            assert(contains("空目录") and not contains("返回招募") and not contains("剧情"))
            assert(count()==fixed and #visibleArt()==0 and not view.result)
        """)

    def test_featured_source_precedes_unrelated_normal_drop(self):
        self.replay("""
            local other=seasonOffers[seasonOrder[36][3]]
            local up=pool[other[2][4]][1]
            table.insert(pool.pool01,drop(up.tbGDPL))
            local item=seasonRewards(36).featured[3]
            assert(item.sources[1]=="标准"..seasonOrder[36][3])
            local body=seasonItemText(item)
            assert(body:find("推荐　标准") < body:find("普通　标准65"))
        """)

    def test_bad_links_and_unavailable_data_keep_story_usable(self):
        self.replay("""
            pool.pool69={drop({1,2,3,4},1)}
            pool.pool069=nil
            local shelf=seasonRewards(36)
            assert(shelf.skipped==2 and #shelf.featured==5)
            assert(shelf.featured[1].label=="武器甲")
            queries={}
            flags.fail=true
            launch()
            press(890,32)
            assert(contains("暂无可用") and not hit(944,148) and #visibleArt()==0)
            press(766,32)
            assert(contains("罗森兰"))
            esc()
            assert(inputValue()=="36" and not view.result)
        """)

    def test_direct_menu_close_from_zoom_and_no_bonus_filter(self):
        self.replay("""
            Item=nil
            Gacha.tbWeaponExtra=nil
            Gacha.tbGachaAccumulateBox=nil
            launch()
            press(890,32)
            assert(not hit(1389,149))
            press(364,466)
            press(1106,154)
            assert(hit(1502,43) and view.exitAll and not view.result and view.field.disposed)
        """)

    def test_bundled_index_reproducible_with_local_resources(self):
        resources = core.SDK_ROOT.parents[1] / "Server/Resources"
        if not (resources / "gacha/gacha.json").is_file():
            self.skipTest("source tables not installed with portable SDK")
        script = core.SDK_ROOT / "tools/season_links.py"
        spec = importlib.util.spec_from_file_location("season_links", script)
        generator = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(generator)
        self.assertEqual(generator.generate(resources).strip(), native._fragment("season_links").strip())
