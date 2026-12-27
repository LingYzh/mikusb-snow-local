"""Offline contracts for the native search editor and its focus frame."""
import unittest

import modsdk_core as core
import modsdk_native as native


FIXTURE = r"""
local function delegate()
    return {
        Add=function(self,owner,fn)
            self.owner,self.fn=owner,fn
            self.fire=function(...) fn(owner,...) end
        end,
        Remove=function(self,owner,fn)
            assert(self.owner==owner and self.fn==fn)
            self.fire=nil
        end,
    }
end
local pending, serial = {}, 0
UE4={Timer={
    Add=function(delay,fn)
        assert(delay>=.08 and delay<=.2 and not next(pending))
        serial=serial+1
        pending[serial]=fn
        return serial
    end,
    Cancel=function(id) pending[id]=nil end,
}}
local function tick()
    local id,fn=next(pending)
    assert(fn)
    pending[id]=nil
    fn()
end
local screen={open=true,focusCount=0}
function screen:IsOpen() return self.open end
function screen:SetFocus() self.focusCount=self.focusCount+1 end
function IsValid(w) return w and not w.dead end
local box={OnTextChanged=delegate(),OnTextCommitted=delegate(),writes=0,hints=0}
function box:RemoveFromParent() self.detached=true end
function box:SetRenderOpacity(value) assert(value==1) self.opacity=value end
function box:SetHintText(t) self.hint=t self.hints=self.hints+1 end
function box:SetMaxInputNum(n) self.limit=n end
function box:SetText(t)
    self.writes=self.writes+1
    self.text,self.selection=t,nil
    if self.OnTextChanged.fire then self.OnTextChanged.fire(t) end
end
UI={GetConfig=function(name) assert(name=="Edit") return {UIWidgetClass="edit"} end}
function LoadUI(path) assert(path=="edit") return {EditNameTxt=box} end
WidgetUtils={Visible=function(w) w.visible=true end}

local kit,blocks,editor={},{}
local moves=0
function kit.color(hex)
    local function channel(i) return tonumber(hex:sub(i,i+1),16)/255 end
    return {SpecifiedColor={R=channel(1),G=channel(3),B=channel(5),A=1,hex=hex}}
end
function kit.move(node,x,y,w,h)
    moves=moves+1
    node.x,node.y,node.w,node.h=x,y,w,h
end
function kit.block(x,y,w,h,hex,z)
    local node={hex=hex,z=z}
    kit.move(node,x,y,w,h)
    node.tint=function(fill) node.hex=fill end
    blocks[#blocks+1]=node
    return node
end
function kit.add(widget,x,y,w,h,z,interactive)
    assert(not editor and widget==box and widget.detached and interactive and z==6)
    editor={}
    kit.move(editor,x,y,w,h)
    return editor
end
function kit.label() error("编辑内容和插入位置应由原生输入框绘制") end
local changes,submits={},{}
local field,render
local function start(text)
    field=assert(mountSearch(screen,text or "",function(t)
        changes[#changes+1]=t
        render(826,t,"搜索期号或名称")
    end,function(t) submits[#submits+1]=t end))
    render=drawSearch(kit,field)
    render(826,text or "","搜索期号或名称")
    assert(field.widget==box and box.visible and box.opacity==1 and box.limit==64)
    assert(box.hint=="搜索期号或名称" and box.bCanInputSpace and screen.focusCount==0)
    assert(box.writes==1 and #changes==0 and #submits==0)
end
local function border(width,color,t)
    assert(editor.x==332 and editor.y==122 and editor.w==width and editor.h==60)
    assert(#blocks==5 and blocks[1].z==2 and blocks[1].w==width-2)
    local expected={{332,122,width,t},{332,182-t,width,t},
        {332,122+t,t,60-2*t},{332+width-t,122+t,t,60-2*t}}
    for i,rect in ipairs(expected) do
        local node=blocks[i+1]
        assert(node.z==7 and node.hex==color)
        assert(node.x==rect[1] and node.y==rect[2] and node.w==rect[3] and node.h==rect[4])
    end
end
"""


class SearchFocus(unittest.TestCase):
    def replay(self, case):
        program = "\n".join([native._fragment("search_field"), FIXTURE, case])
        core.make_lua().execute(program, name="@" + self._testMethodName)

    def test_keyboard_or_inner_focus_without_editing(self):
        self.replay("""
            function box:SetForegroundColor(c) self.ink=c end
            function box:GetForegroundColor() return self.ink end
            function box:SetBackgroundColor(c) self.paper=c end
            function box:HasKeyboardFocus() return self.keyboard==true end
            function box:HasFocusedDescendants() return self.child==true end
            start()
            assert(field.mode=="native" and box.ink.hex=="20314A" and box.paper.hex=="FFFFFF")
            border(826,"74869C",1)
            box.child=true
            tick()
            assert(field.observedFocus and not field.edited and not field.committed)
            border(826,"3F58D8",3)
            local before=moves
            box.child,box.keyboard=false,true
            tick()
            assert(moves==before)
            render(1048,"","搜索名称或关键词")
            assert(box.hint=="搜索名称或关键词")
            border(1048,"3F58D8",3)
            box.keyboard=false
            tick()
            border(1048,"74869C",1)
            assert(box.writes==1 and #changes==0 and #submits==0)
        """)

    def test_style_without_setter_preserves_native_selection_and_composition(self):
        self.replay("""
            local style={ForegroundColor=kit.color("FFFFFF"),FocusedForegroundColor=kit.color("FFFFFF"),
                BackgroundColor=kit.color("000000")}
            box.WidgetStyle=style
            start("10")
            assert(field.mode=="native" and style.ForegroundColor.SpecifiedColor.hex=="20314A")
            assert(style.FocusedForegroundColor.SpecifiedColor.hex=="20314A")
            assert(style.BackgroundColor.SpecifiedColor.hex=="FFFFFF")
            assert(not next(pending))
            box.selection={1,1}
            box.text="130"
            box.OnTextChanged.fire(box.text)
            local before,hints=moves,box.hints
            for _,value in ipairs({"暖风","暖雪风",string.rep("雪",64)}) do
                box.text=value
                box.OnTextChanged.fire(value)
                box.OnTextChanged.fire(value)
            end
            assert(#changes==4 and changes[1]=="130" and changes[3]=="暖雪风")
            assert(field.edited and not field.observedFocus and not field.committed)
            assert(box.writes==1 and box.selection and box.hints==hints and moves==before)
            assert(screen.focusCount==0 and #submits==0)
            border(826,"3F58D8",3)
            box.text="暖风"
            box.OnTextCommitted.fire(box.text,1)
            border(826,"74869C",1)
            assert(#submits==1 and submits[1]=="暖风" and screen.focusCount==1)
            assert(field.committed and not field.observedFocus)
            assert(field.set("") and box.text=="" and #changes==4 and box.writes==2)
        """)

    def test_dark_native_editor_for_unsupported_or_ignored_styles(self):
        for bridge in ("absent", "ignored", "write_only", "copy", "throws"):
            with self.subTest(bridge=bridge):
                self.replay(f'local bridge="{bridge}"\n' + """
                    if bridge=="ignored" then
                        function box:SetForegroundColor(c) end
                        function box:GetForegroundColor() return kit.color("FFFFFF") end
                    elseif bridge=="write_only" then
                        function box:SetForegroundColor(c) self.ink=c end
                    elseif bridge=="copy" then
                        setmetatable(box,{__index=function(_,name)
                            if name=="WidgetStyle" then return {ForegroundColor=kit.color("FFFFFF")} end
                        end})
                    elseif bridge=="throws" then
                        function box:SetForegroundColor() error("unsupported") end
                        function box:HasKeyboardFocus() error("unsupported") end
                    end
                    start()
                    assert(field.mode=="native-dark" and blocks[1].hex=="243A55")
                    if bridge=="write_only" then assert(box.ink.hex=="FFFFFF") end
                    assert(not next(pending))
                    border(826,"243A55",1)
                    box.text="36"
                    box.OnTextChanged.fire("36")
                    border(826,"42DBFC",3)
                    for _,method in ipairs({0,2,3}) do box.OnTextCommitted.fire("36",method) end
                    border(826,"243A55",1)
                    assert(box.text=="36" and box.writes==1 and #changes==1)
                    assert(#submits==0 and screen.focusCount==0)
                """)

    def test_partial_bridge_keeps_working_style_and_focus_probe(self):
        self.replay("""
            function box:SetForegroundColor() error("unsupported") end
            function box:GetForegroundColor() error("unsupported") end
            box.WidgetStyle={ForegroundColor=kit.color("FFFFFF")}
            function box:HasKeyboardFocus() return self.keyboard end
            function box:HasAnyUserFocus() error("unsupported") end
            box.keyboard=false
            start()
            assert(field.mode=="native")
            box.keyboard=true
            tick()
            border(826,"3F58D8",3)
            box.dead=true
            tick()
            assert(field.disposed and not next(pending))
        """)

    def test_dispose_cancels_sampling_and_ignores_queued_callbacks(self):
        self.replay("""
            function box:HasAnyUserFocus() return true end
            start()
            border(826,"42DBFC",3)
            local lateChange,lateCommit=box.OnTextChanged.fire,box.OnTextCommitted.fire
            local delayed=pending[field.timer]
            field.dispose()
            field.dispose()
            assert(not next(pending) and not box.OnTextChanged.fire and not box.OnTextCommitted.fire)
            delayed()
            lateChange("过期")
            lateCommit("过期",1)
            render(1048,"过期","不应覆盖")
            assert(not field.set("过期") and not next(pending))
            assert(#changes==0 and #submits==0 and box.text=="" and screen.focusCount==0)
            assert(box.hint=="搜索期号或名称" and editor.w==826)
        """)

    def test_closed_screen_stops_timer_even_without_explicit_dispose(self):
        self.replay("""
            function box:HasKeyboardFocus() return false end
            start()
            screen.open=false
            tick()
            assert(field.disposed and not next(pending))
        """)

    def test_covered_screen_resumes_one_sampler_without_rebinding(self):
        self.replay("""
            screen.pIndex = 13
            UI.tbWidget = {[13]=screen}
            function box:HasKeyboardFocus() return true end
            start()
            border(826,"42DBFC",3)
            screen.open=false
            tick()
            assert(not field.disposed and not next(pending))
            border(826,"243A55",1)
            screen.open=true
            field.resume()
            field.resume()
            assert(next(pending) and not next(pending,next(pending)))
            box.OnTextChanged.fire("10")
            assert(changes[1]=="10")
            border(826,"42DBFC",3)
            field.dispose()
            assert(not next(pending))
        """)
