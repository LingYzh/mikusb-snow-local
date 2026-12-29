-- Test the actual center/SDK/UMG layers. Only the codec and preference store are simulated.
local replay = {}
local voices, cueCount = {}, 0
local music = {paused=0, resumed=0, selected=0, playing="home"}
local function checkMusic(active, previous)
    assert(not music.invalid, music.invalid)
    assert(music.paused==music.resumed+(active and 1 or 0),"unpaired music pause")
    if previous then assert(music.selected==previous,"unexpected lobby music change") end
end
local settings, events, writes, loaded = {}, {}, {}, {}
local function surface(kind)
    local player, media = {OnEndReached={}}, ctrl()
    media.kind = "video"
    function media:RemoveFromParent() self.parent=nil end
    function media:GetMediaPlayer() return player end
    function player.OnEndReached:Clear() self.fn=nil end
    function player.OnEndReached:Add(owner,fn)
        assert(owner == UI.GetUI("Screen") and not self.fn)
        self.fn = fn
    end
    function player:IsPreparing() return false end
    function player:IsReady() return self.playing and not replay.defer end
    function player:Close() self.playing=false end
    local function start(path, mute, loop)
        assert(not loop and not mute and not player.playing)
        events[#events+1] = {path=path, player=player, widget=media}
        player.playing = true
    end
    if kind == "weaponup" then
        function media:Close()
            replay.weaponClosed = (replay.weaponClosed or 0) + 1
            player:Close()
        end
        function media:OpenPlay(path,mute,loop,callback)
            start(path,mute,loop)
            callback[2]()
        end
    else
        function media:Play(path,mute,loop)
            start(path,mute,loop)
            return true
        end
    end
    return media
end

function replay.prepare()
    local loadWidget = LoadWidget
    function LoadWidget(path)
        local kind = path:match("^/Game/UI/UMG/Gacha/Widgets/uw_gacha_(%w+)%.")
        if not kind then return loadWidget(path) end
        assert(not loaded[kind])
        loaded[kind] = true
        return {MediaWidget=surface(kind)}
    end
    local pref = UE4.UUserSetting
    pref.GetBool = function(key,default)
        if settings[key] == nil then return default end
        return settings[key]
    end
    pref.SetBool = function(key,value)
        assert(key == "SnowSDK.Mod.snow.cg_gallery.enabled")
        settings[key] = value
        writes[#writes+1] = value
    end
    ResourceAmend = {IsFix=function() return false end, AmendMoviePath=function(path) return path end}
    UE4.UGameplayStatics.GetPlatformName = function() return "Windows" end
    local kind, seen = {}, {}
    replay.seen = seen
    UE4.UItem = {FindTemplate=function(g,d,p,l)
        local id = g*1000000+d*10000+p*10+l
        kind[id]=g==1 and "GirlIcon" or "Arms"
        return {Icon=id}
    end}
    Resource = {
        GetPaintingID=function(id,k) assert(k=="p2"); return id end,
        Get=function(id) return "/Game/UI/Icon/" .. kind[id] .. "/p" .. id .. ".p" .. id end,
    }
    UE4.UPaperSprite = "Sprite"
    GetTexture=function(widget,id)
        seen[id]=true
        local function sprite() return true end
        return {id=id, Cast=sprite}
    end
    UE4.UMapManager = UE4.UMapManager or {}
    UE4.UMapManager.PauseMusic = function()
        if music.paused~=music.resumed then music.invalid="double pause" end
        music.paused=music.paused+1
    end
    UE4.UMapManager.RestoreMusic = function()
        if next(voices) or music.paused~=music.resumed then music.invalid="early map restore" end
        music.playing="map"
        music.restored=(music.restored or 0)+1
    end
    UE4.UMapManager.ResumeMusic = function()
        if music.paused~=music.resumed+1 then music.invalid="double resume" end
        if next(voices) then music.invalid="resumed before stopping the movie" end
        music.resumed=music.resumed+1
    end
    -- Run the client's real PlayMusicByName, GetWidgetMusic, SetMainMusic and IsSkinMain.
    local get=UI.GetConfig
    function UI.GetConfig(name)
        if name=="main" and music.default then return {Music="BGM|UI|Main"} end
        return get(name)
    end
    music.scene={nManifestation=0,wwise="home"}
    local appearance={sMapMuisc="skin",nMapAudio=154}
    RandomShowGirl=RandomShowGirl or {}
    RandomShowGirl.GetMainBgMode=function() return music.random and 1 or 0 end
    PreviewMain.GetCurrentSceneCfg=function() return music.scene end
    PreviewSkin=PreviewSkin or {}
    PreviewSkin.GetCurrentCfg=function() if music.skin then return appearance end end
    PreviewSkin.GetSupportManifestationCfg=function(id) if id==12 then return appearance end end
    local read=pref.GetString
    pref.GetString=function(k,default)
        if k:match("_WidgetMusic_main$") then return music.choice or "" end
        if k:match("_WidgetMusic_rikimain$") then return music.archive or "" end
        if read then return read(k,default) end
        return default
    end
    UE4.UWwiseLibrary=UE4.UWwiseLibrary or {}
    UE4.UWwiseLibrary.SetStateGroup=function(name)
        if UI.bDisabledSwitchBGM or music.paused~=music.resumed then
            music.invalid="restored the wrong screen"
        end
        music.playing=name
        music.selected=music.selected+1
    end
    UI.SetWidgetMusic=function() music.invalid="wrote a preference" end
    Audio = {PlaySounds=function(id) assert(type(id)=="number"); replay.sound=id end}
    function Audio.PlaySoundsEvent(event)
        assert(event:match("^Play_[%w_]+$"))
        local voice = {event=event}
        if event:find("BGM",1,true) then music.playing="scene" end
        cueCount=cueCount+1
        voices[voice] = true
        function voice:Stop(fade)
            assert(not fade and voices[self])
            voices[self] = nil
        end
        return voice
    end
end

function replay.run(context,current,find,tap,text,field,search,closed)
    local screen = current()
    local function hit(x,y)
        local b = assert(find("button",x,y), "missing movie control " .. x)
        assert(b.z==8026 and b.enabled)
        click(b)
        frame()
        assert(current()==screen)
    end
    local function playing(key)
        text("正在播放")
        local item = assert(events[#events])
        assert(item.path == "./Movies/_mp4/Windows/gacha/" .. key .. ".mp4",item.path)
        assert(item.player.playing and item.player.OnEndReached.fn)
        assert(item.widget == find("video",160,80) and item.widget.w==1280 and item.widget.h==720)
        assert(not find("edit",332,122) and not UI.IsOpen("Gacha"))
        return item
    end
    local function zoom(item, touch, w, h)
        local count = #events
        local viewport = UE4.UWidgetLayoutLibrary.GetViewportSize
        UE4.UWidgetLayoutLibrary.GetViewportSize = function() return UE4.FVector2D(w,h) end
        local add, cancel, resize, guide = UE4.Timer.Add, UE4.Timer.Cancel
        UE4.Timer.Add = function(delay,fn,...)
            if delay==.3 then resize={fn=fn};return resize end
            if delay==2.4 then guide={fn=fn};return guide end
            return add(delay,fn,...)
        end
        UE4.Timer.Cancel = function(t)
            if t==resize or t==guide then t.cancelled=true;return end
            return cancel(t)
        end
        hit(1348,12)
        local v = item.widget
        assert(v.visible and v.z==8028 and math.abs(v.w/v.h-16/9)<.001)
        assert(math.abs(v.w-math.min(w,h*16/9))<.001 and math.abs(v.x+v.w/2-800)<.001)
        assert(resize and guide)
        w,h=h,w
        resize.fn()
        assert(v.z==8028 and math.abs(v.w-math.min(w,h*16/9))<.001)
        assert(math.abs(v.h-v.w*9/16)<.001 and math.abs(v.x+v.w/2-800)<.001)
        if touch then
            local exit = assert(find("button",800-w/2,448-h/2))
            assert(exit.z==8032 and exit.w==w and exit.h==h)
            click(exit)
            frame()
        else
            context.back(true)
        end
        assert(resize.cancelled and guide.cancelled)
        resize.fn()
        guide.fn()
        UE4.Timer.Add,UE4.Timer.Cancel=add,cancel
        assert(item.widget==find("video",160,80) and v.z==8021 and v.w==1280 and v.h==720)
        assert(item.player.playing and #events==count)
        UE4.UWidgetLayoutLibrary.GetViewportSize=viewport
    end
    local function library()
        tap(0,406)
        text("角色影片    35 部")
        assert(current()==screen and find("button",332,214,398))
    end
    tap(0,234)
    text("打开卡池目录")
    assert(not find("button",950,214))
    field():SetText("常驻")
    library()
    local function pictures(inset)
        local total=0
        for _, w in ipairs(current().WidgetTree.RootWidget.children) do
            if w.visible and w.texture then
                assert(w.kind=="image" and w.w==56-inset*2)
                assert(math.abs(w.h-w.w/3)<.01 and w.z==8005)
                total=total+1
            end
        end
        assert(total>0 and total<=12,"missing movie art")
    end
    pictures(0)
    tap(1354,35)
    text("2 / 3")
    tap(1354,35)
    pictures(0)
    field():SetText("卜卜灵鉴")
    text("角色影片    1 部")
    tap(1284)
    local main = playing("role_girl020a")
    checkMusic(true,0)
    assert(not find("button",32,820))
    zoom(main,true,2560,1080)
    zoom(main,false,1920,1200)
    text("切换至和谐版")
    local old = main.player.OnEndReached.fn
    hit(1144,820)
    old()
    local alternate = playing("role_girl020a_a")
    checkMusic(true,0)
    alternate.player.OnEndReached.fn()
    checkMusic(false,1)
    assert(replay.sound==3040)
    text("播放完毕")
    hit(1368,820)
    playing("role_girl020a_a")
    context.back(true)
    checkMusic(false,2)
    search("卜卜灵鉴")
    assert(not main.player.playing and not main.player.OnEndReached.fn and replay.sound==3040)
    tap(1396,122)
    tap(0,234)
    text("武器影片    33 部")
    pictures(2)
    tap(1354,35)
    tap(1354,35)
    pictures(2)
    tap(1100,35)
    tap(1100,35)
    local icons=0
    for _ in pairs(replay.seen) do icons=icons+1 end
    assert(icons==68,"missing thumbnail bindings "..icons)
    tap(1284)
    local keys={}
    for _, row in ipairs(Gacha.LocalMovies.catalog()) do
        if row.kind=="weapon" then keys[#keys+1] = row.id end
    end
    for i=1,#keys do
        if i>1 then hit(222,820) end
        local first=playing(keys[i])
        zoom(first,i%2==0,1920,1080)
        hit(1368,820)
        local again=playing(keys[i])
        assert(first~=again and first.widget==again.widget)
        assert(not find("button",1144,820))
    end
    hit(222,820)
    playing(keys[1])
    hit(32,820)
    playing(keys[#keys])
    hit(32,12)
    text("武器影片    33 部")
    tap(0,320)
    text("版本对照    19 部")
    tap(1284)
    for i=1,19 do
        if i>1 then hit(222,820) end
        text("切换至主版")
        assert(events[#events].path:find("_a.mp4",1,true))
        hit(1144,820)
        text(i<=17 and "切换至和谐版" or "切换至另版")
        assert(not events[#events].path:find("_a.mp4",1,true))
    end
    hit(32,12)
    local api = Gacha.LocalMovies
    local clips = api.catalog(true)
    assert(#clips==184 and #api.catalog()==87 and not api.resolve("scene_../anything"))
    local byGroup={story={},event={},boss={},alternates={}}
    for _,row in ipairs(clips) do
        if row.kind=="scene" then
            assert(not row.clip and not row.folder and not row.cues)
            local g = row.version=="alternate" and byGroup.alternates or byGroup[row.collection]
            g[#g+1]=row
        end
    end
    -- Interrupt a sequence with queued sound. No late cue may play into another clip.
    tap(0,406)
    text("主线过场    18 部")
    local delayed, add, cancel={},UE4.Timer.Add,UE4.Timer.Cancel
    UE4.Timer.Add=function(seconds,fn,...)
        if seconds==.5 or seconds==4 or seconds==6 then
            local timer={fn=fn}; delayed[#delayed+1]=timer;return timer
        end
        return add(seconds,fn,...)
    end
    UE4.Timer.Cancel=function(timer)
        if type(timer)=="table" and timer.fn then timer.cancelled=true;return end
        return cancel(timer)
    end
    tap(744,214)
    tap(1284)
    local beforeScene=music.selected
    assert(#delayed==3 and next(voices) and music.playing=="scene")
    checkMusic(true)
    hit(222,820)
    local currentCount=cueCount
    for i=1,3 do assert(delayed[i].cancelled); delayed[i].fn() end
    assert(cueCount==currentCount)
    checkMusic(true,beforeScene)
    hit(32,12)
    checkMusic(false,beforeScene+1)
    assert(music.playing=="home")
    -- Reproduce leaving the prologue directly, then deliver the stale end event.
    tap(744,214)
    tap(1284)
    local lateEnd=events[#events].player.OnEndReached.fn
    assert(music.playing=="scene")
    context.back(true)
    lateEnd()
    checkMusic(false,beforeScene+2)
    assert(music.playing=="home" and not next(voices) and music.restored==2)
    -- Do not replace the song owned by a different screen, or override a disabled switch.
    tap(1284)
    local top=UI.GetTop
    UI.GetTop=function() return {sName="different"} end
    events[#events].player.OnEndReached.fn()
    UI.GetTop=top
    hit(32,12)
    checkMusic(false,beforeScene+2)
    music.playing="other"
    UI.bDisabledSwitchBGM=true
    local pauseCount=music.paused
    tap(1284)
    hit(32,12)
    UI.bDisabledSwitchBGM=false
    assert(pauseCount==music.paused and music.playing=="other")
    checkMusic(false,beforeScene+2)
    UE4.Timer.Add,UE4.Timer.Cancel=add,cancel
    assert(not next(voices))
    -- Delayed open, cancellation, timeout and retry must not start sound early
    -- or let an abandoned timer affect a newly opened scene.
    local waiting
    UE4.Timer.Add=function(delay,fn,...)
        if delay==.05 then waiting={fn=fn};return waiting end
        return add(delay,fn,...)
    end
    UE4.Timer.Cancel=function(t)
        if t==waiting then t.cancelled=true;return end
        return cancel(t)
    end
    replay.defer=true
    tap(744,214)
    tap(1284)
    text("正在载入…")
    assert(waiting and not next(voices) and not find("button",1348,12).enabled)
    local abandoned=waiting
    hit(222,820)
    assert(abandoned.cancelled and waiting~=abandoned)
    abandoned.fn()
    assert(not next(voices))
    for _=1,160 do waiting.fn() end
    text("播放失败")
    checkMusic(false,beforeScene+3)
    assert(not events[#events].player.playing and not next(voices))
    hit(222,820)
    text("正在载入…")
    assert(not next(voices))
    replay.defer=false
    waiting.fn()
    text("正在播放")
    hit(32,12)
    assert(not next(voices))
    UE4.Timer.Add,UE4.Timer.Cancel=add,cancel
    -- The visible interaction skin owns the uncustomized lobby track. A stale
    -- preview on a random background must not replace the normal scene.
    local function trySong(expected)
        local before=music.selected
        tap(744,214)
        tap(1284)
        assert(music.playing=="scene")
        hit(32,12)
        checkMusic(false,before+1)
        assert(music.playing==expected,"expected "..expected.." got "..tostring(music.playing))
    end
    music.skin=true
    music.scene.nManifestation=12
    trySong("skin")
    music.choice="chosen"
    trySong("chosen")
    music.choice=nil
    music.random=true
    trySong("home")
    music.random,music.skin=false,false
    music.scene={nManifestation=0}
    music.default=true
    trySong("BGM|UI|Main")
    music.default=false
    music.scene.wwise="home"
    -- Stage stamps in sparse, reused cells must not leak into filters or item grids.
    tap(0,492)
    field():SetText("暖风拂境")
    text("活动过场    2 部")
    assert(not find("text",1166,232))
    tap(1284)
    text("正在播放")
    zoom(events[#events],true,2560,1440)
    context.back(true)
    search("暖风拂境")
    tap(1396,122)
    local n=0
    for ix,group in ipairs({"story","event","boss","alternates"}) do
        local list=byGroup[group]
        assert(#list==({18,36,19,24})[ix])
        tap(0,406+(ix-1)*86)
        text(api.duration(api.scene(list[1].id)))
        tap(1284)
        for j,m in ipairs(list) do
            if j>1 then hit(222,820) end
            local item = events[#events]
            local row,path=api.resolve(m.id)
            assert(path==item.path and row.seconds>0 and row.clip and item.player.playing)
            assert(not UI.IsOpen("Gacha"))
            n=n+1
            if row.pair then
                hit(1144,820)
                assert(events[#events].path==select(2,api.resolve(row.pair)))
                hit(1144,820)
                assert(events[#events].path==path)
            end
            if j==1 then
                hit(1368,820)
                assert(events[#events].path==path)
                zoom(events[#events],ix%2==0,1920,1080)
            end
        end
        local last=events[#events]
        hit(1348,12)
        last.player.OnEndReached.fn()
        text("播放完毕")
        assert(not next(voices) and not find("button",1348,12).enabled)
        hit(32,12)
        assert(not next(voices) and not last.player.playing)
    end
    assert(n==97 and cueCount>=100 and #writes==0)
    checkMusic(false)
    ResourceAmend.IsFix=function() return true end
    assert(not api.resolve("scene_m_chapterdlc00_act1_ep1"))
    assert(api.resolve("scene_m_chapterdlc00_act1_ep1_a"))
    ResourceAmend.IsFix=function() return false end
    tap(0,148)
    pictures(0)
    assert(not find("text",342,232))
    tap(36,790)
    text("打开卡池目录")
    search("常驻")
    tap(0,492)
    text("模组    2 项")
    tap(950,214)
    text("停用模组")
    text("单机中心 › CG 鉴赏")
    local editor=field()
    editor:SetText("snow.cg")
    tap(1284)
    assert(field()==editor and current()==screen)
    search("snow.cg")
    text("已停用")
    text("启用模组")
    assert(not find("button",0,492))
    assert(not Gacha.LocalMovies.poolEnabled())
    -- A host may still read earlier preferences when writes are unavailable.
    tap(1498,32)
    closed()
    loaded = {} -- One native surface per kind per Screen lifetime.
    local savePreference = UE4.UUserSetting.SetBool
    UE4.UUserSetting.SetBool = nil
    click(context.main.BtnSurvey)
    frame()
    tap(0,234)
    assert(not find("button",950,214))
    text("打开卡池目录")
    tap(0,406)
    tap(950,214)
    text("已停用")
    text("查看信息")
    tap(1284)
    text("当前环境只支持查看模组信息")
    assert(#writes==1 and not Gacha.LocalMovies.poolEnabled())
    tap(1498,32)
    closed()
    assert(not next(loaded))
    UE4.UUserSetting.SetBool = savePreference
    click(context.main.BtnSurvey)
    frame()
    screen = current()
    tap(0,406)
    tap(950,214)
    tap(1284)
    text("停用模组")
    assert(Gacha.LocalMovies.poolEnabled() and #writes==2 and writes[1]==false and writes[2]==true)
    library()
    local beforeReopen = #events
    tap(1284)
    assert(#events == beforeReopen+1 and events[#events].player.playing)
    assert(replay.weaponClosed and replay.weaponClosed>=32)
    local last=events[#events]
    local closing=music.selected
    checkMusic(true)
    click(assert(find("button",1512,12)))
    frame()
    assert(not last.player.playing and not last.player.OnEndReached.fn and replay.sound==3040)
    checkMusic(false,closing+1)
    closed()
    archiveReplay(context,current,find,tap,text,field,closed,settings,music,events,checkMusic,
        function() loaded = {} end)
    assert(#writes==2 and not next(voices))
end
return replay
