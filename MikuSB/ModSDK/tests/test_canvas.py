"""Native canvas tests without the client. The detailed UMG replay is optional."""
import unittest

import modsdk_core as core
import modsdk_native as native

MOCK = r"""
local function setLiteral(w,t) w:SetText(t) end
local function event()
    local e = {}
    function e:Add(owner, fn) self.fire = function(...) fn(owner, ...) end end
    return e
end
local function v(x,y) return {X=x,Y=y} end
local function node(kind)
    local w = {kind=kind,Font={Size=17},OnClicked=event(),OnHovered=event(),OnUnhovered=event()}
    function w:SetText(t) assert(utf8.len(t)) self.text=t end
    function w:GetText() return self.text end
    function w:SetFont(f) self.Font={Size=f.Size} end
    function w:SetVisibility(flag) self.visibility = flag end
    function w:SetRenderOpacity(a) self.opacity = a end
    function w:SetIsEnabled(b) self.enabled=b end
    function w:SetColorAndOpacity(c) self.ink=c end
    function w:SetBackgroundColor(c) self.bg=c end
    function w:SetJustification(j) self.align=j end
    function w:RemoveFromParent() self.removed=true end
    return w
end
local function ignore() end
local modHost = {log=ignore}
local box
local dpi, width, height = 1, 1920, 1080
local view
local top
function configure(x,y,k) width,height,dpi=x,y,k end
UE4={
    FVector2D=v, FAnchors=function() return {} end, FLinearColor=function(r,g,b,a) return {R=r,G=g,B=b,A=a} end,
    ESlateVisibility={Visible=1,HitTestInvisible=2,Collapsed=3},
    UImage="fill",UButton="button",UTextBlock="label",ETextJustify={Center=1},
    UWidgetLayoutLibrary={
        GetViewportSize=function() return v(width,height) end,
        GetViewportScale=function() return dpi end,
    },
    UUMGLibrary={GetSlateColorFromHex=function(s) return {SpecifiedColor=s} end},
}
WidgetUtils={Visible=ignore, Collapsed=function(w) w:SetVisibility(3) end}
IsValid=function(w) return w~=nil end
local children
local function add(_, w)
    w.removed = false
    children[#children+1] = w
    return {
        SetPosition=function(_,p) w.p=p moves=moves+1 end,SetSize=function(_,s) w.s=s end,
        SetZOrder=function(_,z) w.z=z end,
        SetAnchors=function(_,a) assert(a.Minimum.X==.5 and a.Maximum.Y==.5) end,
    }
end
function NewObject(kind,screen)
    assert(screen == top)
    if deny and kind~="fill" then error("no constructor") end
    return node(kind)
end
function LoadWidget(path)
    if path:find("uw_screen_item",1,true) then return {checked1=node("button"), untext=node("label")} end
    assert(path:find("umg_edit",1,true))
    if noField then return end
    box=node("input")
    box.OnTextChanged,box.OnTextCommitted=event(),event()
    if editable then
        function box:SetForegroundColor(c) if editable=="works" then self.fg=c end end
        function box:GetForegroundColor() return self.fg or {R=1,G=1,B=1,A=1} end
    end
    function box:SetText(value)
        self.text=value
        if self.OnTextChanged.fire then self.OnTextChanged.fire(value) end
    end
    box.SetMaxInputNum=ignore
    function box:SetHintText(hint) self.hint=hint end
    return {EditNameTxt=box}
end
UI={Close=function(w) assert(top == w) top=nil end, Open=function(kind,text)
    assert(kind=="MessageBox") detailText=text
end}
function state() return view end
function search(text) box:SetText(text) end
function enter() box.OnTextCommitted.fire(box.text,1) end
function count() return #children end
function contains(s)
    for _,w in ipairs(children) do
        if w.visibility~=3 and w.kind=="label" and w.text and w.text:find(s,1,true) then return true end
    end
end
function hit(x,y)
    local scale = view.canvas.scale
    x,y=(x-800)*scale,(y-448)*scale
    for _,w in ipairs(children) do
        if w.kind=="button" and w.visibility==1 and w.enabled~=false and x>=w.p.X and x<w.p.X+w.s.X
            and y>=w.p.Y and y<w.p.Y+w.s.Y then
            w.OnHovered.fire()
            w.OnUnhovered.fire()
            w.OnClicked.fire()
            return true
        end
    end
    return false
end
function geometry()
    local live,mask={},nil
    for _,w in ipairs(children) do
        if w.visibility~=3 then
            assert(not w.removed and w.s.X>0 and w.s.Y>0)
            assert(w.p.X>=-width/(2*dpi)-.01 and w.p.X+w.s.X<=width/(2*dpi)+.01)
            assert(w.p.Y>=-height/(2*dpi)-.01 and w.p.Y+w.s.Y<=height/(2*dpi)+.01)
            if w.visibility==1 and w.kind=="fill" then
                assert(not mask and w.z==7999 and w.ink.A>0 and w.ink.A<1)
                assert(math.abs(w.s.X-width/dpi)<.01 and math.abs(w.s.Y-height/dpi)<.01)
                mask = w
            elseif w.visibility==1 then
                for _,old in ipairs(live) do
                    assert(w.p.X+w.s.X<=old.p.X+.01 or old.p.X+old.s.X<=w.p.X+.01 or
                        w.p.Y+w.s.Y<=old.p.Y+.01 or old.p.Y+old.s.Y<=w.p.Y+.01, "hit areas overlap")
                end
                live[#live+1]=w
            else
                assert(w.visibility==2)
            end
        end
    end
    assert(mask)
end
"""

START = r"""
function inputValue() return box:GetText() end
function paragraphs(t) return wrapText(t) end
function open(n, initial, sections, long)
    children,moves={},0
    local rows={}
    for i=1,n do
        rows[i]={label="样本 "..i,short="第"..i.."期",current=i==31,
            subtitle="有主题首页 · 3 个章节 · 2 项角色试用 · 活动商店",
            keywords="入口",detail="确认后会切换并保存选期。",action="打开"}
    end
    local page={group=1,index=initial or 1,query="",title="单机中心",
        groups={{label="历期 DLC",rows=rows},{label="空目录",empty="暂无测试数据",rows={}}}}
    for i=3,sections or 2 do page.groups[i]={label="目录 "..i,rows=rows} end
    if long then rows[1].detail = long end
    local root={AddChildToCanvas=add}
    local source=node("label")
    local screen={WidgetTree={RootWidget=root},ScrollContent=node("list"),BtnOk=node("ok"),BtnSubmit=node("back"),
        tbList={{UI={tbList={{untext=source}}}}},tbOld={},SetFocus=ignore,IsOpen=function() return top~=nil end}
    if parentOnly then
        screen.WidgetTree=nil
        screen.ScrollContent.GetParent=function() return root end
    end
    if nested then
        local outer, pane, card, blur = node("overlay"),node("box"),node("card"),node("blur")
        local function attach(parent, list)
            function parent:GetChildrenCount() return #list end
            function parent:GetChildAt(i) return list[i+1] end
            for _,child in ipairs(list) do child.GetParent=function() return parent end end
        end
        attach(outer,{blur,pane})
        attach(pane,{root})
        attach(root,{card,screen.ScrollContent})
        graphics = {card=card,blur=blur,root=root,pane=pane,outer=outer}
        screen.WidgetTree.RootWidget=outer
    end
    top=screen
    view={screen=screen,active=function() return screen==top end}
    view.dispatch=function(result, exitAll, jump)
        if not view.active() then return end
        view.result,view.exitAll,view.jump=result,exitAll,jump
        view.field.dispose()
        UI.Close(screen)
    end
    local result=mountCustomCatalog(view,page)
    assert(source.Font.Size==17)
    return result
end
"""


class Canvas(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.program = "\n".join([MOCK, *[native._fragment(name) for name in native.CANVAS_FRAGMENTS], START])

    def replay(self, case):
        lua = core.make_lua()
        lua.execute(self.program, name="@canvas.lua")
        lua.execute(case, name="@" + self._testMethodName)

    def test_more_than_one_page_and_exact_short_period(self):
        self.replay("""
            assert(open(39))
            geometry()
            assert(contains("1 / 2") and hit(1370,44))
            geometry()
            assert(contains("2 / 2") and contains("第25期"))
            assert(hit(1112,56) and contains("第1期"))
            search("第 ０１ 期")
            assert(contains("第1期") and not contains("第10期"))
            geometry()
            enter()
            assert(not state().result)
            assert(hit(1300,580))
            assert(state().result.index==1 and state().result.query=="第 ０１ 期")
        """)

    def test_layout_for_dense_sparse_and_empty_data(self):
        self.replay("""
            for _,s in ipairs({{1920,1080,1},{1280,720,1},{1600,1200,1.25},{3440,1440,1.5}}) do
                configure(s[1],s[2],s[3])
                for _,n in ipairs({0,1,2,3,5,6,7,12,18,23,24,25,39}) do
                    assert(open(n))
                    geometry()
                    assert(hit(100,252))
                    geometry()
                    assert(contains("暂无测试数据"))
                    assert(not state().result)
                    assert(hit(100,184))
                    geometry()
                end
            end
        """)

    def test_refiltering_does_not_allocate_or_submit(self):
        self.replay("""
            assert(open(39,31))
            assert(contains("第31期 · 当前"))
            assert(hit(1110,44))
            local initial=count()
            for i=1,70 do
                search("不存在%(")
                enter()
                assert(contains("没有匹配的结果") and not state().result)
                local reset=state().screen:CanEsc()
                reset()
                assert(contains("第31期 · 当前") and not state().result)
                assert(count()==initial)
            end
            search("36")
            assert(hit(1120,585) and contains("角色试用") and not detailText)
            geometry()
            assert(not hit(1310,585))
            assert(hit(350,50) and inputValue()=="36" and contains("36"))
            assert(hit(1310,585) and state().result.index==36)
            search("7")
            assert(state().result.index==36)
        """)

    def test_native_children_when_class_constructors_are_missing(self):
        self.replay("""
            deny,parentOnly=true,true
            assert(open(24))
            geometry()
            assert(hit(356,230) and hit(1310,778))
            assert(state().result and state().result.index==1)
            noField=true
            local ok = pcall(open,24)
            assert(not ok and count()==0)
        """)

    def test_cursor_and_paging_across_many_categories(self):
        self.replay("""
            assert(open(12,1,15))
            geometry()
            assert(hit(200,700) and contains("目录 7"))
            assert(hit(90,165))
            geometry()
            assert(hit(200,700) and contains("目录 13"))
            assert(hit(90,340))
            assert(hit(1300,606) and state().result.group==15)
        """)

    def test_management_badges_reuse_slots_without_bleeding_into_feature_pages(self):
        self.replay("""
            assert(open(24))
            local rows = {}
            for i=1,13 do
                rows[i]={label="我的模组 "..i, status=i%2==0 and "已停用" or "已启用",
                    subtitle="本机安装", keywords="sample."..i, detail="活动工具 › 总览", action="管理"}
            end
            local menu = {title="单机中心", group=2, index=1, query="", groups={
                {label="活动工具",rows={{label="总览",detail="原始数据",action="查看"}}},
                {label="模组",rows=rows}
            }}
            state().show(menu)
            assert(contains("1 / 3") and contains("已启用") and contains("已停用"))
            geometry()
            local size=count()
            for i=1,40 do
                assert(hit(1380,60) and contains("2 / 3"))
                assert(hit(1380,60) and contains("3 / 3") and not contains("已停用"))
                geometry()
                assert(hit(100,160) and not contains("已启用") and not contains("已停用"))
                assert(contains("原始数据") and not contains("3 / 3"))
                assert(hit(100,250) and contains("1 / 3"))
                search("sample.13")
                assert(contains("我的模组 13") and not contains("已停用"))
                search("")
                assert(count()==size and not state().result)
            end
            menu.group,menu.index,menu.query=2,12,"sample.1"
            state().show(menu)
            assert(inputValue()=="sample.1" and hit(1310,780))
            assert(state().result.index==12 and state().result.group==2)
        """)

    def test_reader_pages_preserve_unicode_and_original_query(self):
        self.replay("""
            local long = string.rep("测试内容🚀甲乙丙丁",190) .. "终点"
            local lines = paragraphs(long)
            assert(table.concat(lines)==long)
            assert(open(1,1,2,long))
            search("1")
            assert(contains("第1期") and hit(1115,590))
            local n = count()
            while hit(1370,44) do geometry() end
            assert(contains("终点") and not detailText and hit(1120,44))
            state().screen:CanEsc()()
            assert(inputValue()=="1" and contains("第1期"))
            assert(hit(1115,590) and count()==n and hit(1510,51))
            assert(state().exitAll and not state().result)
        """)

    def test_page_switch_reuses_editor_mask_tabs_and_reader(self):
        self.replay("""
            assert(open(24))
            local view = state()
            local sheet,editor = view.screen,view.field.widget
            local list = {group=1, index=1, query="节", title="单机中心", list=true,
                groups={{label="章节", rows={{label="章节一",detail="说明",action="进入"}}}}}
            for i=2,9 do list.groups[i]={label="分组"..i,rows={}} end
            local page = {group=1,query="",title="进度",article=string.rep("行\\n",11),
                groups={{label="进度",rows={}}},report="刷新状态",backLabel="返回菜单"}
            local n
            for i=1,100 do
                view.show(list)
                assert(inputValue()=="节" and contains("章节一") and not contains("刷新状态"))
                geometry()
                view.show(page)
                assert(contains("刷新状态") and contains("‹ 返回菜单") and not contains("分组2"))
                geometry()
                assert(editor==view.field.widget and sheet==view.screen and editor.visibility==3)
                if not n then n=count() end
                assert(count()==n and not view.result)
            end
            view.show(list)
            assert(hit(1115,590) and contains("‹ 返回列表") and not contains("刷新状态"))
            assert(hit(350,54) and inputValue()=="节" and count()==n)
        """)

    def test_local_picture_fallback_aspect_paging_and_stale_image(self):
        self.replay("""
            assert(open(1,1,2))
            local view, calls, probes = state(), {}, {}
            local id, stage = 10, 1
            view.seasonAt=function(g,i) assert(g==1 and i==1) return id end
            DLC_Logic={GetOfflineModDetails=function(k)
                assert(k==10)
                return {text=string.rep("本期内容",175).."末尾",picture=1,icon=2}
            end}
            Resource={Get=function(i)
                if stage==4 then return "https://invalid.example/image" end
                return "/Game/UI/Picture/DLC10/test"..i..".test"..i
            end}
            UE4.UUMGLibrary.IsFileExist=function(name)
                probes[#probes+1]=name
                return stage~=3
            end
            local image
            UE4.UMaterialInterface="material"
            function GetTexture(w,i)
                calls[#calls+1]=i
                if stage==2 and i==1 then error("missing level image") end
                function w:SetBrushFromTexture(t,fit)
                    assert(fit and i==t.id)
                    self.Brush={ImageSize={X=300,Y=600}}
                    self.id=t.id
                end
                image=w
                return {id=i,Cast=function() return false end}
            end
            search("1")
            assert(#probes==0 and #calls==0)
            assert(hit(1115,590) and #calls==1 and calls[1]==1)
            assert(image.id==1 and image.visibility==2 and image.s.X==117 and image.s.Y==234)
            geometry()
            assert(hit(1360,40) and image.visibility==3)
            assert(hit(1110,40) and image.visibility==2 and #calls==1)
            local original,n=image,count()
            assert(hit(350,54) and image.visibility==3)
            stage=2
            assert(hit(1115,590) and #calls==3 and calls[2]==1 and calls[3]==2)
            assert(image==original and image.id==2 and image.visibility==2)
            assert(hit(350,54))
            for i=3,4 do
                stage=i
                assert(hit(1115,590) and image.visibility==3 and contains("本期内容"))
                assert(hit(350,54) and #calls==3 and count()==n)
            end
            assert(#probes==5 and not view.result)
        """)

    def test_native_input_and_linear_srgb(self):
        self.replay("""
            assert(open(4))
            local c=state().canvas.color("1D2C41").SpecifiedColor
            assert(math.abs(c.R-.012286)<.00001 and math.abs(c.B-.05286)<.00001 and c.A==1)
            assert(state().field.widget.hint:find("搜索"))
            search("第 ３ 期")
            assert(not contains("第 ３ 期") and contains("第3期"))
            search("第 ３ 期\\n")
            assert(not contains("第 ３ 期") and inputValue()=="第 ３ 期")
            search(string.rep("夏",62).."归来")
            assert(not contains("…夏夏") and inputValue()==string.rep("夏",62).."归来" and utf8.len(inputValue())==64)
            assert(hit(1420,150) and state().field.widget.hint:find("搜索") and inputValue()=="")
        """)

    def test_wrapped_canvas_drops_both_frame_and_sibling_blur(self):
        self.replay("""
            nested=true
            assert(open(24))
            assert(graphics.blur.removed and graphics.card.removed)
            assert(not graphics.root.removed and not graphics.pane.removed and not graphics.outer.removed)
            search("样")
            local before=moves
            search("样本")
            assert(moves==before)
            geometry()
            search("23")
            assert(contains("第23期"))
        """)

    def test_visible_native_editor_with_and_without_ink_setter(self):
        self.replay("""
            editable="ignored"
            assert(open(24))
            search("共用 36")
            assert(state().field.mode=="native-dark" and not contains("共用 36") and inputValue()=="共用 36" and state().field.widget.opacity==1)
            editable="works"
            assert(open(24))
            assert(state().field.widget.hint:find("搜索") and state().field.mode=="native")
            search("共用 36")
            assert(not contains("共用 36") and inputValue()=="共用 36")
            assert(state().field.widget.fg.R<.1 and state().field.widget.opacity==1)
            assert(hit(1420,150) and state().field.widget.hint:find("搜索"))
        """)
