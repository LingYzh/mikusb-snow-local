"""Exercise the native, read-only season description with no game or network."""
import json
import unittest

import modsdk_core as core
import modsdk_native as native
from test_native import FIXTURE


ROOT = core.SDK_ROOT.parents[1]
RESOURCES = ROOT / "Server/Resources"
PICTURE_INDEX = ROOT / "Tools/current-pak-ui-picture-index.txt"

HOST = r"""
FunctionType={DLC=1}
FunctionRouter={IsOpenById=function() return true end}
local original = Text
words={}
Text=function(key) return words[key] or original(key) end
UI.GetConfig=function(name)
    if name~="Missing" then return {UIWidgetClass="/Game/UI/Mock.Mock"} end
end
files, images, probes = {}, {}, {}
UE4.UUMGLibrary.IsFileExist=function(path)
    if path:find("^UI/Picture/") then
        probes[path]=(probes[path] or 0)+1
        return files[path] or false
    end
    return path~="Tasks/Absent.uasset"
end
Resource={Get=function(id) return images[id] end}
UE4.UGameAssetManager={GameLoadAsset=function() error("详情数据层不应加载资源") end}
UE4.UItem={FindTemplate=function(g,d,p,l)
    local key=cards[table.concat({g,d,p,l},"-")]
    if key then return {I18N=key} end
end}
cards, groups, girls, closed = {}, {}, {}, {}
GachaTry.GetConfig=function(id) return groups[id] end
GachaTry.GetTryGirlConf=function(id) return girls[id] end
Activity.IsOpen=function(id) return not closed[id] end
ShopLogic={tbShopTabConf={},HasOfflineDlcShop=function(conf)
    assert(conf.nId==selected, "不可切期探测商店")
    return true
end}
DLC_Logic.tbActivityConf={}
CHAPTER_LEVEL={EASY=1}
mainChapters={}
Chapter={GetChapterCfg=function(main,level,id)
    assert(main and level==1)
    return mainChapters[id]
end}
ChapterLevel={tbLevel={},Get=function() error("不能触发全局主线条件初始化") end}
DLCLevel={tbLevel={},Get=function(id) return DLCLevel.tbLevel[id] end}
DLC_Chapter={tbChapter={},IsPlot=function(id)
    local level=DLCLevel.Get(id)
    return level.nType==2 or level.nType==7
end}
function season(id,extra)
    local cfg=extra or {}
    cfg.nId,cfg.nEnterStartTime,cfg.nCloseEndTime=id,5,10
    cfg.sMainUI=cfg.sMainUI or "Theme"
    DLC_Logic.tbActivityConf[id]=cfg
    return cfg
end
"""


class SeasonDetails(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        mods = core.load_project([core.SDK_ROOT / "mods/solo_center", core.SDK_ROOT / "examples/season_browser"])
        cls.sources = native.render_adapters(mods)

    def setUp(self):
        self.lua = core.make_lua()
        self.lua.execute(FIXTURE + HOST, name="@details-fixture")
        for name, source in self.sources.items():
            self.lua.execute(source, name="@" + name)
        self.lua.execute("details=DLC_Logic.GetOfflineModDetails")

    def tearDown(self):
        self.lua.execute("assert(writes==0 and packets==0 and selected==23 and not window)")

    def test_revalidates_only_visible_integer_periods_and_returns_copies(self):
        self.lua.execute("""
            local cfg=season(10,{nIcon=2400010})
            local disabled=season(36,{sMainUI="Missing"})
            for _,invalid in ipairs({0,-1,1.5,math.huge,"10",{},36,999}) do assert(not details(invalid)) end
            assert(not details(nil))
            local d=details(10)
            assert(d.icon==2400010 and d.text:find("主题首页") and not d.picture)
            d.text="changed"
            assert(details(10).text~=d.text)
            cfg.tbCondition=false
            assert(not details(10))
            disabled.tbTryID={5}
            groups[5]={}
            assert(details(36).text:find("1 项"))
            closed[5]=true
            assert(not details(36))
        """)

    def test_missing_optional_tables_and_localization(self):
        self.lua.execute("""
            local cfg=season(10,{nUnlockChapter=17, nIcon=-1, tbTryID={5}, tbShopId={119,120}})
            groups[5]=true
            Chapter,ChapterLevel,DLC_Chapter,DLCLevel,ShopLogic,Resource,UE4.UItem=nil,nil,nil,nil,nil,nil,nil
            local d=details(10)
            assert(d.text:find("角色试用") and d.text:find("2 个分组") and not d.text:find("ui%."))
            assert(not d.picture and not d.icon)
            Activity,GachaTry=nil,nil
            cfg.nIcon="/Game/Unknown"
            assert(not details(10).icon)
            season(1,{sMainUI="Missing",tbTryID={5}})
            assert(not details(10))
            DLC_Logic.tbActivityConf=nil
            assert(not details(10))
        """)

    def test_visible_levels_existing_picture_and_shared_shape(self):
        self.lua.execute("""
            season(36,{nIcon=2400030,nUnlockChapter=29})
            mainChapters[29]={tbLevel={51,52,53,54}}
            ChapterLevel.tbLevel={
                [51]={sFlag="story.a",nPictureLevel=1}, [52]={sFlag="story.b",nPictureLevel=1},
                [53]={sFlag="story.c",nPictureLevel=2}, [54]={sFlag="story.d",nPictureLevel=3}}
            words={["story.a"]="桃溪处",["story.b"]="火种",["refresh.a"]="霜痕街区·简单",
                ["refresh.b"]="霜痕街区·深渊",["story.old"]="雾影迷踪"}
            DLC_Chapter.tbChapter={
                {nID=38,nDLCId=36,nType=2,tbLevel={101,102,103,104}},
                {nID=36,nDLCId=36,nType=1,tbLevel={100}}}
            DLCLevel.tbLevel={
                [100]={nID=100,nType=7,nDLCVersion=26,sFlag="story.old",nPictureLevel=3},
                [101]={nID=101,nType=0,nDLCVersion=36,sName="refresh.a",sTaskPath="/Game/Tasks/A.A",nPictureLevel=4},
                [102]={nID=102,nType=0,nDLCVersion=36,sName="bad",sTaskPath="/Game/Tasks/Absent.Absent"},
                [104]={nID=104,nType=0,nDLCVersion=36,sName="refresh.b",sTaskPath="/Game/Tasks/B.B"}}
            for i=1,4 do
                images[i]="/Game/UI/Picture/DLC36/Art"..i..".Art"..i
                if i>1 then files["UI/Picture/DLC36/Art"..i..".uasset"]=true end
            end
            local d=details(36)
            assert(d.text:find("独立主线") and d.text:find("桃溪处") and d.text:find("火种"))
            assert(d.text:find("雾影迷踪") < d.text:find("霜痕街区·简单"))
            assert(d.text:find("第 26 期复刻") and d.text:find("2 关") and d.text:find("深渊"))
            assert(d.picture==2 and d.icon==2400030 and probes["UI/Picture/DLC36/Art1.uasset"]==1)
            for k in pairs(d) do assert(k=="text" or k=="picture" or k=="icon" or k=="chapters") end
            assert(d.chapters:find("剧情") and not d.chapters:find("复刷") and not d.chapters:find("商店"))
            mainChapters[29]=nil
            assert(details(36).picture==4)
            images[4]="/Game/UI/Picture/../Other.X"
            assert(not details(36).picture)
            images[4]="/Game/Other/Art.X"
            assert(not details(36).picture)
        """)

    def test_localized_shells_direct_replacements_and_unavailable_textures(self):
        loader = (core.SDK_ROOT / "native/season_images.inc.lua").read_text(encoding="utf-8")
        self.lua.execute(loader + r"""
            local loaded = {}
            function GetTexture(widget,id)
                loaded[#loaded+1]=id
                assert(not images[id]:find("/Localization/"), "请求了缺少底图的包装资源")
                if not failTexture then return {id=id,Cast=function() return false end} end
            end
            local function draw(d)
                local widget={SetBrushFromTexture=function(self, texture) self.image=texture.id end}
                if loadSeasonImage(widget,d.picture) or loadSeasonImage(widget,d.icon) then return widget.image end
            end
            for period,cover in ipairs({1801013,1801015,3501048,1801016}) do
                local icon = 2400000+period
                season(period,{nIcon=icon})
                images[icon]="/Game/UI/Picture/Localization/Shell.Shell"
                files["UI/Picture/Localization/Shell.uasset"]=true
                images[cover]="/Game/UI/Picture/Art/Period"..period..".Period"..period
                files["UI/Picture/Art/Period"..period..".uasset"]=true
                local d=details(period)
                assert(d.picture==cover and not d.icon and #loaded==period-1)
                assert(draw(d)==cover and #loaded==period)
                assert(not probes["UI/Picture/Localization/Shell.uasset"])
            end
            images[2400004]="/Game/UI/Picture/DLC4/example.example"
            files["UI/Picture/DLC4/example.uasset"]=true
            assert(draw(details(4))==2400004 and #loaded==5)
            failTexture=true
            local d=details(1)
            assert(not draw(d) and #loaded==6 and d.text:find("主题首页"))
            files["UI/Picture/Art/Period1.uasset"]=nil
            d=details(1)
            assert(not d.picture and not d.icon and not draw(d) and #loaded==6)
            Resource.Get=function() error("resource service unavailable") end
            d=details(2)
            assert(d.text:find("主题首页") and not d.picture and not d.icon)
        """, name="@season-cover-bindings")

    def test_level_substitutions_are_labeled_local_and_preserve_full_text(self):
        reader = (core.SDK_ROOT / "native/reader.inc.lua").read_text(encoding="utf-8")
        self.lua.execute(reader + r"""
            local chapter={nDLCId=31,tbLevel={10,11,12,13,14,15}}
            DLC_Chapter.CheckChapterOpen=function() return true end
            DLC_Chapter.GetChapterCfg=function() return chapter end
            words["body"]=string.rep("原有关卡介绍",140).."完整结尾"
            local function add(n,version,picture)
                DLCLevel.tbLevel[n]={nID=n,nType=7,nDLCVersion=version,nPictureLevel=picture,sDes="body"}
            end
            add(10,3,1803037)
            add(11,3,nil)
            add(12,3,1803037)
            add(13,12,0)
            add(14,nil,nil)
            add(15,3,99)
            for _,id in ipairs({1803037,3501048,1803089,1803134,99}) do
                images[id]="/Game/UI/Picture/Scene/"..id.."."..id
                files["UI/Picture/Scene/"..id..".uasset"]=id~=1803037
            end
            local rows
            NativeSoloMenu.Choose=function(_,list) rows=list end
            DLC_Logic.OpenOfflineLevels(27)
            assert(#rows==6 and rows[1].levelPicture==3501048)
            for i,row in ipairs(rows) do
                assert(row.detail:sub(-#words.body)==words.body)
                local wrapped = wrapText(row.detail,true)
                assert(#wrapped>12 and table.concat(wrapped):sub(-#words.body)==words.body)
                assert(row.actionText=="查看剧情" and row.id==i+9)
                if i<=3 then assert(row.detail:find("示意图 · 第 3 期封面")) end
                if i==6 then assert(row.levelPicture==99 and not row.detail:find("示意图")) end
            end
            assert(rows[4].levelPicture==1803089 and rows[4].detail:find("第 23 期封面"))
            assert(rows[5].levelPicture==1803134 and rows[5].detail:find("第 31 期封面"))
            for _,count in pairs(probes) do assert(count==1) end
            assert(DLCLevel.Get(10).nPictureLevel==1803037 and not DLCLevel.Get(11).nPictureLevel)
            files["UI/Picture/Scene/1803037.uasset"]=true
            DLC_Logic.OpenOfflineLevels(27)
            assert(rows[1].levelPicture==1803037 and not rows[1].detail:find("示意图"))
            files={}
            DLC_Logic.OpenOfflineLevels(27)
            for _,row in ipairs(rows) do
                assert(not row.levelPicture and not row.detail:find("示意图"))
                assert(row.detail:sub(-#words.body)==words.body)
            end
        """)

    def test_history_without_the_center_keeps_level_rows_unchanged(self):
        lua = core.make_lua()
        lua.execute(FIXTURE + HOST)
        lua.execute((native.CLIENT_PATCH / native.HISTORY).read_text(encoding="utf-8-sig"))
        lua.execute(r"""
            Resource.Get = function() error("未启用图鉴时不应查询图片") end
            DLC_Chapter.CheckChapterOpen=function() return true end
            DLC_Chapter.GetChapterCfg=function() return {nDLCId=3,tbLevel={1,2}} end
            DLCLevel.tbLevel={[1]={nID=1,nType=7},[2]={nID=2,nType=7,nPictureLevel=1803037}}
            local rows
            NativeSoloMenu={Choose=function(_,list) rows=list end}
            DLC_Logic.OpenOfflineLevels(4)
            assert(#rows==2 and not rows[1].levelPicture and rows[2].levelPicture==1803037)
            assert(rows[1].detail=="剧情 · 打开剧情页" and rows[2].detail==rows[1].detail)
            assert(not next(probes) and writes==0 and packets==0 and not window)
        """)

    def test_trial_groups_deduplicate_characters_and_do_not_open_shops(self):
        self.lua.execute("""
            season(10,{tbTryID={155,159,160},tbShopId={119,120}})
            groups[155],groups[159],groups[160]={tbTryGirl={52,53}},{tbTryGirl={54}},{tbTryGirl={55}}
            girls[52],girls[53]={tbGDPL={1,18,1,1}},{tbGDPL={1,24,1,1}}
            girls[54],girls[55]=girls[52],{tbGDPL={1,14,2,1}}
            cards={["1-18-1-1"]="card.a",["1-24-1-1"]="card.b",["1-14-2-1"]="card.c"}
            words={["card.a"]="薇蒂雅",["card.a_title"]="龙舌兰",["card.b"]="胧嫣",
                ["card.c"]="辰星",["ui.TxtDLC10.BtnShop"]="特营集市",
                ["ui.tab1"]="限量供应",["ui.tab2"]="无限供应"}
            ShopLogic.tbShopTabConf[119]={bDLCShop=true,sGroupName="ui.tab1"}
            ShopLogic.tbShopTabConf[120]={bDLCShop=true,sGroupName="ui.tab2"}
            closed[160]=true
            local text=details(10).text
            local _,count=text:gsub("龙舌兰","")
            assert(count==1 and text:find("胧嫣") and not text:find("辰星"))
            assert(text:find("2 项") and text:find("特营集市") and text:find("限量供应、无限供应"))
            assert(not text:find("card%.") and not text:find("/Game/") and not next(probes))
        """)

    def test_corrects_only_center_titles_without_changing_history(self):
        self.lua.execute("""
            season(1,{sOfflineMonth="2308"})
            season(3,{sOfflineMonth="2311"})
            words={["ui.TxtDLC1Name"]="明灯新仪",["ui.Dlc3MainBtn4"]="翠星假日"}
            local old=DLC_Logic.GetOfflineModActivities()
            local rows=DLC_Logic.GetOfflineModCatalog()
            assert(old[1].name=="2023.11" and old[2].name=="2023.08")
            assert(rows[1].name=="翠星假日" and rows[2].name=="明灯新仪")
            assert(rows[1].summary=="有主题首页" and not old[1].summary and not next(probes))
        """)

    @unittest.skipUnless((RESOURCES / "dlc/dlc_activities.json").is_file() and PICTURE_INDEX.is_file(),
                         "需要开发工作区的本地配置和图片文件名清单")
    def test_local_24_period_config_and_picture_inventory(self):
        """Use only existing text metadata. Mock the native widget and task availability."""
        def read(rel):
            return json.loads((RESOURCES / (rel + ".json")).read_text(encoding="utf-8-sig"))

        env = self.lua.globals()
        def table(value):
            return self.lua.table_from(value, recursive=True)

        env.words = table({f"{lang}.{r['Key']}": r["zh_CN"] for lang in ("ui", "chapter", "card", "activity")
                           for r in read("language/" + lang) if r.get("zh_CN")})
        env.acts = table({r["Id"]: {"nId":r["Id"], "sClass":r["Class"], "nHide":0, "sTitleDes":r.get("TitleDes")}
                          for r in read("activity/activities") if r.get("Class")=="gacha_try"})
        self.lua.execute("Activity.GetActivityConfig=function(id) return acts[id] end")
        env.images = table({r["ID"]: "/Game/UI/" + r["path"] for r in read("resource/resource") if r.get("path")})
        prefix = "[File] Game/Content/"
        env.files = table({line[len(prefix):]: True for line in PICTURE_INDEX.read_text(encoding="utf-8-sig").splitlines()
                           if line.startswith(prefix + "UI/Picture/") and line.endswith((".uasset", ".uexp"))})
        env.cards = table({"-".join(str(r[k]) for k in ("Genre", "Detail", "Particular", "Level")): r["I18n"]
                           for r in read("item/templates/card") if r.get("I18n")})
        env.groups = table({r["ActId"]: {"tbTryGirl": r["TryGirl"]} for r in read("activity/gacha_try/gacha_try")})
        env.girls = table({r["ID"]: {"tbGDPL": r["Girl"]} for r in read("activity/gacha_try/try_girl")})
        env.ShopLogic.tbShopTabConf = table({r["ShopId"]: {"bDLCShop": True, "sGroupName": r["GroupName"],
                                                          "sJumpUI": r.get("JumpUI")}
                                             for r in read("dlc/dlc_shop")})
        env.mainChapters = table({r["ID"]: {"tbLevel": r["Level"]} for r in read("chapter/chapter_main")
                                  if r["Difficult"] == 1})
        env.ChapterLevel.tbLevel = table({r["ID"]: {"sFlag": f"chapter.level_name_{r['ID']}",
                                                    "nPictureLevel": r.get("PictureLevel")}
                                          for r in read("chapter/level")})
        env.DLC_Chapter.tbChapter = table([{"nID": r["ID"], "nDLCId": r["DLCID"], "nType": r["Type"],
                                           "tbLevel": r["Level"]} for r in read("dlc/dlc1/chapter/chapter")])
        for r in read("dlc/dlc1/chapter/level"):
            ident, version = r["ID"], r.get("DLCVersion") or 1
            base = f"chapter.Dlc{version}_"
            env.DLCLevel.tbLevel[ident] = table({
                "nID": ident, "nDLCVersion": r.get("DLCVersion") or None, "nType": r["Type"],
                "nPictureLevel": r.get("PictureLevel"), "sName": f"{base}levelname_{ident}",
                "sDes": f"{base}level_des_{ident}", "tbConsumeVigor": r.get("ConsumeVigor"),
                "sFlag": f"{base}levelflag_{ident}", "sTaskPath": "/Game/Tasks/" + r.get("TaskPath", "")})
        for cfg in read("dlc/dlc_activities"):
            env.season(cfg["ID"], table({"tbShopId": cfg.get("ShopID"), "nUnlockChapter": cfg.get("UnlockChapter"),
                                         "tbTryID": cfg["TryID"], "nIcon": cfg["Icon"]}))

        rows = env.DLC_Logic.GetOfflineModCatalog()
        self.assertEqual(len(rows), 24)
        self.assertFalse(list(env.probes))
        covers = {}
        for row in rows.values():
            with self.subTest(season=row.id):
                self.assertTrue(row.name)
                detail = env.details(row.id)
                self.assertIn("角色试用", detail.text)
                self.assertIn("活动商店", detail.text)
                self.assertIn("第 ", detail.text)
                self.assertNotRegex(detail.text, r"(ui\.|chapter\.|card\.|/Game/|nil)")
                lines = detail.text.splitlines()
                self.assertLessEqual(len(lines), 10)
                for line_number, line in enumerate(lines):
                    self.assertLessEqual(len(line), 26 if line_number < 4 else 42)
                if row.id <= 4:
                    self.assertIsNone(detail.icon)
                else:
                    self.assertIsInstance(detail.icon, int)
                    self.assertTrue(env.files[env.images[detail.icon][len("/Game/"):].split(".")[0]+".uasset"])
                self.assertIsInstance(detail.picture, int)
                path = env.images[detail.picture]
                self.assertTrue(path.startswith("/Game/UI/Picture/") and "/Localization/" not in path)
                for extension in (".uasset", ".uexp"):
                    self.assertTrue(env.files[path[len("/Game/"):].split(".")[0]+extension])
                covers[row.id] = detail.picture
        self.assertEqual(len(set(covers.values())), 24)
        self.assertIn("起于子半", env.details(1).text)
        self.assertNotIn("复刻", env.details(2).text)
        self.assertIn("涤荡雪尘", env.details(4).text)
        self.assertEqual(env.details(1).picture, 1801013)
        self.assertEqual(env.details(3).picture, 3501048)
        self.assertEqual(env.details(23).picture, 1803089)
        self.assertEqual(env.details(31).picture, 1803134)
        env.covers = table(covers)
        self.lua.execute("""
            local total, hits = 0, {}
            local plots, missing, original = 0, 0, 0
            local exists=UE4.UUMGLibrary.IsFileExist
            UE4.UUMGLibrary.IsFileExist=function(path)
                return not path:find("^Tasks/") and exists(path)
            end
            for period,cover in pairs(covers) do
                assert(details(period).picture==cover, "编队不可用时的封面 "..period)
            end
            UE4.UUMGLibrary.IsFileExist=exists
            DLC_Chapter.CheckChapterOpen=function() return true end
            DLC_Chapter.GetChapterCfg=function(index) return DLC_Chapter.tbChapter[index] end
            local parent
            NativeSoloMenu.Choose=function(title, list)
                for _, item in ipairs(list) do
                    total = total+1
                    hits[item.id]=item
                    assert(item.label and not item.label:find("chapter%."))
                    assert(not item.detail:find("chapter%.") and not item.detail:find("StoryInfo"))
                    assert(not item.detail:find("Formation") and not item.detail:find("/Game/"))
                    local level=DLCLevel.Get(item.id)
                    local path=assert(images[item.levelPicture])
                    local stem=assert(path:match("^/Game/(UI/Picture/[^%.]+)%."))
                    assert(files[stem..".uasset"] and files[stem..".uexp"] and not path:find("/Localization/"))
                    local source=level.nPictureLevel
                    local hint=item.detail:find("示意图")
                    if source==item.levelPicture then
                        assert(not hint)
                        original=original+1
                    else
                        local origin=level.nDLCVersion or parent
                        if origin==12 then origin=23 end
                        assert(hint and item.detail:find("第 "..origin.." 期封面") and item.levelPicture==covers[origin])
                        if type(source)=="number" and source>0 then
                            local old=assert(images[source]:match("^/Game/(UI/Picture/[^%.]+)%."))
                            assert(not files[old..".uasset"])
                            missing=missing+1
                        else
                            assert(DLC_Chapter.IsPlot(item.id))
                            plots=plots+1
                        end
                    end
                    local description=words[level.sDes]
                    if description and description~="" then assert(item.detail:sub(-#description)==description) end
                end
            end
            for i,chapter in ipairs(DLC_Chapter.tbChapter) do
                parent=chapter.nDLCId
                DLC_Logic.OpenOfflineLevels(i)
            end
            assert(total==370, "关卡总数 "..total)
            assert(original==206 and plots==116 and missing==48)
            assert(hits[8000].label=="光隙留影·简单" and hits[8000].detail:find("体力 14"))
            assert(hits[8000].detail:find("光芒跃动") and hits[8000].actionText=="进入编队")
            assert(hits[8510].label:find("雾影迷踪") and hits[8510].detail:find("长颈鹿"))
            assert(hits[8510].actionText=="查看剧情" and not hits[8510].detail:find("体力"))
            assert(hits[11780].label=="霜痕街区·简单" and hits[11780].detail:find("体力 14"))
            local trials={}
            NativeSoloMenu.Choose=function(title, list)
                for _, item in ipairs(list) do
                    trials[item.id]=item
                    assert(not item.label:find("activity%.") and not item.label:find("试用 %d"))
                end
            end
            for _, seasonId in ipairs({1,10,36}) do
                DLC_Logic.OpenOfflineTrials(DLC_Logic.tbActivityConf[seasonId])
            end
            assert(trials[18].label~=trials[25].label)
            assert(trials[155].label:find("薇蒂雅") and trials[159].label:find("翠翎倩姿"))
            assert(trials[605].label:find("瑞狐") and trials[608].label:find("珠光曳影"))
            assert(trials[608].detail:find("胧嫣") and trials[608].actionText=="查看试用")
        """)
        for period, picture, phrases in (
            (10, 1803082, ["第 17 章 · 18 项", "夜魇与她", "光隙留影·深渊", "薇蒂雅 · 龙舌兰", "特营集市"]),
            (36, 1803161, ["第 29 章 · 19 项", "桃溪处", "雾影迷踪", "危机洞察", "霜痕街区",
                            "胧嫣 · 瑞狐", "拂风驿站", "含第 35 期"]),
        ):
            detail = env.details(period)
            self.assertEqual(detail.picture, picture)
            for phrase in phrases:
                self.assertIn(phrase, detail.text)
