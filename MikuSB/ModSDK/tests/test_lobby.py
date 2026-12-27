"""Replay the advertised lobby button against a synthetic UMG hierarchy."""
import unittest

import modsdk_core as core
import modsdk_native as native
from test_native import FIXTURE


LOBBY = r"""
local function vec(x,y) return {X=x or 0, Y=y or 0} end
local function color(r,g,b,a) return {R=r,G=g,B=b,A=a} end
UE4.FVector2D, UE4.FLinearColor = vec, color
UE4.UImage, UE4.UTextBlock, UE4.ETextJustify = "Image", "TextBlock", {Left="left"}
UE4.UUMGLibrary.GetSlateColorFromHex = function(hex) return {hex=hex} end
measurements = 0
UE4.USlateBlueprintLibrary = {
    GetLocalSize = function(w)
        measurements = measurements + 1
        return noGeometry and vec() or w.size
    end,
    AbsoluteToLocal = function(w,p) return vec((p.X-w.pos.X)/w.dpi, (p.Y-w.pos.Y)/w.dpi) end,
}
UE4.UGameCoreLibrary = {GetAbsolutePosition = function(w) return w.pos end}
WidgetUtils = {
    SelfHitTestInvisible = function(w) w.vis="children" end,
    HitTestInvisible = function(w) w.vis="pass" end,
    Collapsed = function(w) w.vis="collapsed" end,
}
function IsValid(w) return w and not w.invalid end

local dictionary = {["ui.TxtSurvey"]="问卷调查"}
Localization = {tbData=dictionary}
local original = Text
Text = function(key) return dictionary[key] or original(key) end
local translate = Text
local function widget(name, x, y, width, height)
    local w = {name=name,pos=vec(x,y),size=vec(width,height),opacity=1,vis="visible"}
    function w:GetCachedGeometry() return self end
    function w:GetRenderOpacity() return self.opacity end
    function w:SetRenderOpacity(value) self.opacity=value end
    function w:SetColorAndOpacity(value)
        self.color=value
        self.paints=(self.paints or 0)+1
    end
    function w:RemoveFromParent()
        if not self.parent then return end
        for i, child in ipairs(self.parent.children) do
            if child == self then table.remove(self.parent.children, i) break end
        end
        self.parent=nil
    end
    return w
end
local function label(name, ...)
    local w = widget(name, ...)
    w.text, w.Font = "", {Size=20, TypefaceFontName="default"}
    function w:GetText() return self.text end
    function w:SetText(value) self.text=value end
    function w:SetFont(f) self.Font={Size=f.Size, TypefaceFontName=f.TypefaceFontName} end
    function w:SetJustification(value) self.justify=value end
    return w
end
function panel(name, ...)
    local p = widget(name,...)
    p.children = {}
    function p:GetChildrenCount() return #self.children end
    function p:GetChildAt(i) return self.children[i+1] end
    function p:AddChildToCanvas(w)
        w:RemoveFromParent()
        w.parent = self
        self.children[#self.children+1] = w
        w.Slot = {
            SetSize=function(_,v) w.size = v end,
            SetPosition=function(_,v) w.offset = v end,
            SetZOrder=function(_,v) w.z = v end,
        }
        return w.Slot
    end
    return p
end

-- Each delegate starts with a game-owned listener. Clearing or replacing the
-- event, leaking a second listener or removing the wrong callback is observable.
local function event(name)
    local original = function() end
    local e = {listeners={original}}
    function e:Add(owner,fn)
        assert(owner == main)
        if name == failBinding then error("模拟事件注册失败") end
        self.listeners[#self.listeners+1] = fn
    end
    function e:Remove(owner,fn)
        assert(owner == main and fn ~= original)
        for i,f in ipairs(self.listeners) do
            if f == fn then table.remove(self.listeners,i) return end
        end
        error("移除了未绑定的事件")
    end
    function e:fire() for _,fn in ipairs(self.listeners) do fn() end end
    function e:check(count) assert(self.listeners[1]==original and #self.listeners==count) end
    return e
end
canvas = panel("CanvasPanel_416", 15, 19, 250, 70)
canvas.dpi = 0.8
button = panel("BtnSurvey", 15, 19, 250, 70)
button.tooltip = "原问卷提示"
function button:GetToolTipText() return self.tooltip end
function button:SetToolTipText(text) tooltipWritten=true self.tooltip=text end
local click = function() return "survey-click" end
button.OnClicked = click
local states={"OnHovered","OnUnhovered","OnPressed","OnReleased"}
for _,name in ipairs(states) do button[name]=event(name) end
function listenerCount(count)
    for _,name in ipairs(states) do button[name]:check(count) end
end
background = widget("Orange",15,19,250,70)
caption = label("TxtSurvey",98,30,112,42)
caption.text, caption.Font.TypefaceFontName = "问卷调查", "OriginalCJK"
red = widget("Red",199,20,12,12)
for _,w in ipairs({background,button,caption,red}) do canvas:AddChildToCanvas(w) end
other = widget("BtnSetting",15,90,250,70)
main = {CanvasPanel_416=canvas,BtnSurvey=button,Red=red,TxtSurvey=caption,BtnSetting=other}
UI.GetUI = function(name) if name == "Main" then return main end end
function compact()
    canvas.dpi, canvas.pos, canvas.size = 1, vec(818,256), vec(192,34)
    button.pos, button.size = canvas.pos, canvas.size
    icon = widget("Icon",828,256,34,34)
    canvas:AddChildToCanvas(icon)
end

created = 0
function NewObject(kind,parent)
    assert(parent == main and (kind == UE4.UImage or kind == UE4.UTextBlock))
    created = created + 1
    if created == failAt then error("模拟控件创建失败") end
    local w = kind == UE4.UImage and widget(kind) or label(kind)
    w.added=true
    return w
end
function LoadWidget(path)
    assert(path:find("uw_fight_npc_title_item",1,true))
    local holder = panel("Template")
    holder.Name = label("Name")
    holder.Name.added=true
    holder:AddChildToCanvas(holder.Name)
    return holder
end
function settle(n) for _=1,n or 4 do frame() end end
function unchanged()
    assert(Text==translate and Localization.tbData==dictionary)
    assert(button.OnClicked==click and button.OnClicked()=="survey-click" and button.vis=="visible")
    assert(red.opacity==1 and red.vis=="visible" and other.opacity==1)
    assert(caption.Font.Size==20 and caption.text==Text("ui.TxtSurvey"))
    assert(packets==0 and writes==0)
end
function restored(count)
    assert(button.opacity==1 and background.opacity==1 and caption.opacity==1)
    assert(button.tooltip=="原问卷提示")
    assert(#canvas.children==(count or 4) and not main.soloArt)
    listenerCount(1)
    unchanged()
end

-- Independently calculated sRGB -> linear channels for the approved palette.
normal  = {0.030713444, 0.149959790, 0.623960392}
hover   = {0.038204372, 0.205078736, 0.775822218}
pressed = {0.019382361, 0.076185381, 0.412542613}
glint   = {0.215860500, 0.806952258, 1}
steps = 28
widgets = 1+steps+1+6+1  -- solid, fade, highlight, white marks, label
local function near(a,b) return math.abs(a-b)<0.00001 end
function checkTone(w,rgb,alpha)
    local c=w.color
    assert(near(c.R,rgb[1]) and near(c.G,rgb[2]) and near(c.B,rgb[3]) and near(c.A,alpha or 1))
end
function strip(x,y,width,unit,tone)
    x,y,width,unit=x or 28.75,y or 13.75,width or 221.25,unit or 1.25
    local shine, text, bands, tiles = nil,nil,{},{}
    for _, w in ipairs(canvas.children) do
        if w.added then
            assert(w.vis=="pass" and w.opacity==1, "整条装饰都要透传点击")
            if w.text then
                assert(not text)
                text=w
            elseif w.z==4 then
                bands[#bands+1]=w
            elseif w.color.R==1 then
                tiles[#tiles+1]=w
            else
                assert(not shine)
                shine=w
            end
        end
    end
    assert(#bands==1+steps and text and shine and #tiles==6)
    local base, right = bands[1], x
    assert(near(base.size.X,64*unit))
    assert(x>=0 and y>=0 and x+width<=canvas.size.X and y+34*unit<=canvas.size.Y)
    for i, band in ipairs(bands) do
        assert(near(band.offset.X,right) and near(band.offset.Y,y), "渐隐条不应重叠或留缝")
        assert(near(band.size.Y,34*unit) and band.size.X>0)
        if i==1 then checkTone(band,tone or normal)
        else
            assert(band.size.X<=5*unit and band.color.A<bands[i-1].color.A)
            checkTone(band,tone or normal,(steps-i+1.5)/steps)
        end
        right=band.offset.X+band.size.X
        if unit==1.25 and width==221.25 then
            assert(near(right*.8,math.floor(right*.8+.5)), "0.8 DPI 的色带边界必须落在整像素")
        end
    end
    assert(near(right,x+width))
    checkTone(shine,glint)
    assert(shine.z>base.z and shine.paints==1 and near(shine.offset.X,x) and near(shine.offset.Y,y))
    assert(near(shine.size.X,3*unit) and near(shine.size.Y,34*unit))
    table.sort(tiles,function(a,b)
        return a.offset.X<b.offset.X or (a.offset.X==b.offset.X and a.offset.Y<b.offset.Y)
    end)
    for i,p in ipairs({{13,3},{13,19},{29,2},{29,19},{44,6,10,2},{44,11,6,2}}) do
        local w=tiles[i]
        checkTone(w,{1,1,1})
        assert(w.z>base.z and w.paints==1)
        assert(near(w.size.X,(p[3] or 12)*unit) and near(w.size.Y,(p[4] or 12)*unit))
        assert(near(w.offset.X,x+p[1]*unit) and near(w.offset.Y,y+p[2]*unit))
    end
    assert(text.text=="单机中心" and text.justify=="left" and text.color.hex=="FFFFFFFF")
    assert(text.z>base.z and near(text.offset.X,x+60*unit) and text.offset.X+text.size.X<=x+width)
    assert(button.opacity==0 and background.opacity==0)
    if caption.parent then
        assert(caption.opacity==0 and text.Font.TypefaceFontName=="OriginalCJK")
    end
    if icon then assert(icon.opacity==0) end
    unchanged()
    return base,text,bands
end
"""


class LobbyShortcut(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        mods = core.load_project([core.SDK_ROOT / "mods/solo_center", core.SDK_ROOT / "examples/season_browser"])
        cls.sources = native.render_adapters(mods)

    def replay(self, actions):
        lua = core.make_lua()
        lua.execute(FIXTURE + LOBBY, name="@lobby-fixture")
        for name, source in self.sources.items():
            lua.execute(source, name="@" + name)
        lua.execute(actions, name="@" + self._testMethodName)
        lua.execute("assert(packets==0 and writes==0 and not tooltipWritten)", name="@lobby-side-effects")

    def test_full_strip_replaces_every_old_layer_without_changing_hit_area(self):
        self.replay("""
            NativeSoloMenu.ShowButton(main)
            settle()
            restored()
            login()
            settle()
            local base,text,bands=strip()
            assert(button.tooltip=="原问卷提示" and text.Font.Size==22)
            assert(button.size.X==250 and button.size.Y==70 and button.pos.X==15 and button.pos.Y==19)
            assert(canvas.pos.X + base.offset.X * canvas.dpi==38)
            assert(canvas.pos.Y + base.offset.Y * canvas.dpi==30)
            assert(canvas.pos.X + text.offset.X * canvas.dpi==98)
            local tail=bands[#bands]
            assert(canvas.pos.X + (tail.offset.X+tail.size.X)*canvas.dpi==215)
            assert(table.concat(logs):find("fade=28"))
            assert(table.concat(logs):find("grid=full") and table.concat(logs):find("panel=250x70"))
            NativeSoloMenu.Invalidate()
            restored()
        """)

    def test_press_hover_release_and_drag_out_change_only_the_background(self):
        self.replay("""
            button.tooltip=""
            login()
            settle()
            local base=strip()
            local count=created
            for _,step in ipairs({
                {"OnHovered",hover}, {"OnPressed",pressed}, {"OnReleased",hover},
                {"OnPressed",pressed}, {"OnUnhovered",normal}, {"OnReleased",normal},
                {"OnPressed",pressed}, {"OnReleased",normal}
            }) do
                button[step[1]]:fire()
                assert(strip(nil,nil,nil,nil,step[2])==base)
                assert(created==count and button.tooltip=="")
            end
            NativeSoloMenu.Invalidate()
            assert(button.tooltip=="")
            listenerCount(1)
        """)

    def test_repeated_refresh_disconnect_and_stale_callback(self):
        self.replay("""
            login()
            for i=1,3 do NativeSoloMenu.ShowButton(main) end
            settle()
            local base=strip()
            local stale = button.OnPressed.listeners[2]
            listenerCount(2)
            NativeSoloMenu.ShowButton(main)
            settle()
            assert(strip()==base and created==widgets)
            listenerCount(2)
            events[Event.ConnectBreaken]()
            restored()
            login()
            settle()
            listenerCount(2)
            stale()
            assert(strip()~=base and not base.parent)
            checkTone(base,normal)
            NativeSoloMenu.Invalidate()
            restored()
        """)

    def test_duplicate_events_reuse_colors_and_every_original_slot(self):
        self.replay("""
            login()
            settle()
            local _,_,bands=strip()
            local before={}
            for i,w in ipairs(bands) do
                before[i]={w.color,w.Slot,w.offset,w.size}
            end
            for n=1,4 do button.OnHovered:fire() end
            for n=1,4 do button.OnPressed:fire() end
            button.OnUnhovered:fire()
            button.OnReleased:fire()
            local _,_,after=strip()
            assert(created==widgets)
            for i,w in ipairs(after) do
                local old=before[i]
                assert(w==bands[i] and w.paints==4 and w.color==old[1])
                assert(w.Slot==old[2] and w.offset==old[3] and w.size==old[4])
            end
            NativeSoloMenu.Invalidate()
            restored()
        """)

    def test_failure_near_the_end_of_the_fade_leaves_no_residual_bands(self):
        self.replay("""
            failAt=steps
            login()
            settle()
            assert(created==steps)
            restored()
            failAt=nil
            NativeSoloMenu.ShowButton(main)
            settle()
            strip()
            NativeSoloMenu.Invalidate()
            restored()
        """)

    def test_late_geometry_and_reconnect_before_paint(self):
        self.replay("""
            noGeometry=true
            login()
            frame()
            assert(created==0 and button.opacity==1)
            noGeometry=false
            canvas.size=UE4.FVector2D(28,7)
            frame()
            assert(created==0 and button.opacity==1)
            canvas.size=UE4.FVector2D(250,70)
            settle()
            strip()
            NativeSoloMenu.Invalidate()
            restored()
            local before=created
            login()
            login()
            settle()
            assert(created==before+widgets)
            strip()
            listenerCount(2)
        """)

    def test_no_geometry_stops_after_three_frames_and_can_retry(self):
        self.replay("""
            noGeometry=true
            login()
            settle(8)
            assert(measurements==3 and created==0)
            restored()
            noGeometry=false
            NativeSoloMenu.ShowButton(main)
            settle()
            strip()
        """)

    def test_unstable_button_size_cannot_shrink_the_strip(self):
        self.replay("""
            for _,width in ipairs({0,28}) do
                button.size=UE4.FVector2D(width,12)
                login()
                settle()
                strip()
                NativeSoloMenu.Invalidate()
                restored()
            end
            button.size=UE4.FVector2D(205,54)
            button.pos=UE4.FVector2D(15+32*0.8,19+8*0.8)
            login()
            settle()
            strip(32,13.75,205,1.25)
        """)

    def test_compact_layout_nested_art_and_nondefault_opacity(self):
        self.replay("""
            compact()
            Localization.tbData["ui.TxtSurvey"]="Survey"
            caption.text="Survey"
            button:AddChildToCanvas(caption)
            button:AddChildToCanvas(icon)
            button.opacity, background.opacity, icon.opacity, caption.opacity=.85,.55,.65,.75
            login()
            settle()
            local _, text=strip(0,0,177,1)
            assert(text.Font.Size==17)
            button.OnPressed:fire()
            strip(0,0,177,1,pressed)
            NativeSoloMenu.Invalidate()
            assert(button.opacity==.85 and background.opacity==.55 and icon.opacity==.65 and caption.opacity==.75)
            assert(#button.children==2 and #canvas.children==3 and caption.text=="Survey")
            listenerCount(1)
            unchanged()
        """)

    def test_missing_caption_uses_native_template_and_preserves_red_parent(self):
        self.replay("""
            UE4.UTextBlock=nil
            caption:RemoveFromParent()
            main.TxtSurvey=nil
            local holder=panel("RedContainer")
            holder:AddChildToCanvas(red)
            canvas:AddChildToCanvas(holder)
            login()
            settle()
            local _,text=strip()
            assert(text.name=="Name" and holder.opacity==1 and red.parent==holder)
            NativeSoloMenu.Invalidate()
            assert(not text.parent and holder.opacity==1)
            restored(3)
        """)

    def test_text_constructor_unavailable_keeps_original_typeface(self):
        self.replay("""
            failAt=widgets
            login()
            settle()
            local _,text=strip()
            assert(text.name=="Name" and text.Font.TypefaceFontName=="OriginalCJK")
            NativeSoloMenu.Invalidate()
            restored()
        """)

    def test_feature_shield_and_absent_survey(self):
        self.replay("""
            FunctionShield.bEnable=true
            login()
            settle()
            restored()
            FunctionShield.bEnable=false
            Questionnaire.CurID=0
            NativeSoloMenu.ShowButton(main)
            settle()
            assert(canvas.vis=="children" and red.vis=="collapsed" and button.opacity==0)
            NativeSoloMenu.Invalidate()
            assert(canvas.vis=="collapsed" and button.opacity==1 and #canvas.children==4)
            listenerCount(1)
        """)

    def test_failed_construction_or_binding_rolls_back_without_losing_click(self):
        self.replay("""
            failAt=3
            login()
            settle()
            assert(created==3 and NativeSoloMenu.Ready())
            restored()
            failBinding="OnPressed"
            NativeSoloMenu.ShowButton(main)
            settle()
            assert(created==3+widgets)
            restored()
            failBinding=nil
            NativeSoloMenu.ShowButton(main)
            settle()
            strip()
            listenerCount(2)
            NativeSoloMenu.Invalidate()
            restored()
        """)
