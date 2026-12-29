-- UI.Open, stack, reactivation, delegates, RikiMain, Screen and the movie
-- player are the client's actual scripts. Only blueprint controls are stand-ins.
return function(context,current,find,tap,text,field,closed,settings,music,events,checkMusic,newVisit)
    local key = "SnowSDK.Mod.snow.cg_gallery.enabled"
    local shape = "standard"
    local function geometry(w,x,y,width,height)
        w.GetCachedGeometry = function()
            return {X=x,Y=y,width=width,height=height}
        end
    end
    local slate, core = UE4.USlateBlueprintLibrary, UE4.UGameCoreLibrary
    UE4.USlateBlueprintLibrary = {
        GetLocalSize=function(g) return {X=g.width,Y=g.height} end,
        AbsoluteToLocal=function(a,b) return {X=b.X-a.X,Y=b.Y-a.Y} end,
    }
    UE4.UGameCoreLibrary = {GetAbsolutePosition=function(g) return g end}
    local original = LoadUI
    PreviewMain.HiddenCard, context.main.StopAnimation = nothing, nothing
    UI.tbConfig.rikimain = {Type=UE4.EUIType.Stack,Order=1,Priority=0,Music="album",UIWidgetClass="rikimain"}
    RikiLogic = {tbType={Role=1,Weapon=2,Support=3,Monster=4,Fashion=5,Plot=6,Explore=7,Gift=8}}
    local cards = {"Role","Weapon","Support","Enemy","Fashion","Plot","Explore","Gift"}
    function LoadUI(name)
        if name ~= "rikimain" then return original(name) end
        local w = fill(inst(RikiMain,ctrl()),"Num Num2")
        for f in ("PlayOpenAnimation PlayDefaultAnim InitAnimControl SetFocus PlayAnimation CancelStreamingScene CancelStreamingWidget RemoveFromParent UnbindAllAnimation StreamingScene StreamingWidgets"):gmatch("%S+") do
            w[f]=nothing
        end
        w.IsInViewport=yes
        for i, title in ipairs(cards) do
            local b = ctrl()
            b.Set = function(_,id) assert(i==id);return i,10 end
            geometry(b,20+(i-1)%4*390,i>4 and 465 or 120,380,325)
            w[title]=b
        end
        local root = canvasReplay.rootFor(w,true)
        geometry(root,0,0,1600,896)
        geometry(w.Num,shape=="avoid" and 710 or 216,22,110,66)
        if shape=="blocked" then geometry(w.Num,0,0,1600,86) end
        w.WidgetTree = {RootWidget=root}
        return w
    end
    local function button(panel)
        local root = panel.WidgetTree.RootWidget
        local hit, label
        for i,w in ipairs(root.children) do
            if i <= #root.stock then
                assert(w == root.stock[i] and w.parent==root and w.visible)
            elseif w.kind == "button" then
                assert(not hit and w.w==212 and w.h==60 and w.y==26 and w.enabled)
                hit=w
            elseif w.kind=="text" then
                assert(not label and w.value=="CG 鉴赏" and w.visible)
                label=w
            end
        end
        assert(panel.Num.value==36 and panel.Num2.value==80)
        if hit then
            assert(label and label.x>hit.x and label.x+label.w<=hit.x+hit.w)
        else
            assert(#root.children==#root.stock)
        end
        return hit
    end
    local function open(mode)
        shape=mode or "standard"
        local panel = assert(UI.Open("RikiMain"))
        frame()
        assert(UI.GetTop()==panel)
        return panel
    end
    local function leave(panel)
        context.closeToMain(panel)
        assert(not button(panel) and not UI.IsOpen("RikiMain"))
        closed()
    end
    settings[key]=false
    local panel=open()
    assert(not button(panel))
    leave(panel)
    settings[key]=true
    panel=open("blocked")
    frame();frame()
    assert(not button(panel))
    leave(panel)
    panel=open("avoid")
    assert(button(panel).x==926)
    local stale=button(panel)
    leave(panel)
    click(stale)
    frame()
    closed()
    panel=open()
    local entry=assert(button(panel))
    assert(entry.x==694)
    EventSystem.Trigger(Event.UIOpen,panel)
    frame()
    assert(button(panel)==entry)
    local box = UI.Open("MessageBox","临时确认",nothing,nothing,false,true,nothing)
    click(entry)
    assert(not UI.IsOpen("Screen"))
    UI.Close(box)
    frame()
    local function library()
        newVisit()
        click(entry)
        click(entry)
        frame()
        text("角色影片    35 部")
        text("返回图鉴")
        assert(current().pParentIndex==panel.pIndex and UI.GetTop()==panel)
    end
    local function left()
        assert(UI.GetTop()==panel and not UI.IsOpen("Screen") and button(panel)==entry)
        context.unchanged()
    end
    library()
    tap(36,790)
    left()
    local function scene(expected)
        library()
        tap(0,406)
        text("主线过场    18 部")
        tap(744,214)
        local n=#events
        tap(1284)
        assert(#events==n+1 and music.playing=="scene")
        checkMusic(true)
        local last=events[#events]
        context.back(true)
        assert(not last.player.playing and music.playing==expected,music.playing)
        checkMusic(false)
        text("主线过场")
        tap(1498,32)
        left()
    end
    scene("album")
    music.archive="my-album"
    scene("my-album")
    music.archive=nil
    UI.tbConfig.rikimain.Music=""
    scene("home")
    library()
    tap(1284)
    local interrupted, oldEntry = events[#events], entry
    local mask = assert(UI.OpenByType("MessageBox",UE4.EUIType.Stack,"临时覆盖",nothing,nothing,false,true,nothing))
    frame()
    assert(not interrupted.player.playing and not UI.IsOpen("Screen") and not button(panel))
    checkMusic(false)
    UI.Close(mask)
    frame()
    entry=assert(button(panel))
    assert(entry~=oldEntry)
    click(oldEntry)
    frame()
    left()
    library()
    field():SetText("卜卜灵鉴")
    tap(1284)
    checkMusic(true)
    local prev=events[#events]
    context.relogin()
    assert(not UI.IsOpen("Screen") and not button(panel))
    assert(not prev.player.playing and not prev.player.OnEndReached.fn)
    checkMusic(false)
    click(entry)
    frame()
    assert(not UI.IsOpen("Screen"))
    leave(panel)
    local orphan = UI.Open("RikiMain")
    context.closeToMain(orphan)
    assert(not button(orphan))
    closed()
    UI.tbConfig.rikimain.Type=UE4.EUIType.Child
    local child=assert(UI.Open("RikiMain"))
    frame()
    newVisit()
    click(assert(button(child)))
    frame()
    text("返回图鉴")
    tap(36,790)
    assert(button(child) and not UI.IsOpen("Screen"))
    UI.Close(child)
    frame()
    closed()
    LoadUI=original
    UE4.USlateBlueprintLibrary,UE4.UGameCoreLibrary=slate,core
end
