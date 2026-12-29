-- A list slot can be reused for a different movie, a blank slot, or a regular menu.
local function movieCard(kit, cell, id, left, top)
    if cell.stamp then cell.stamp.show(false); cell.time.show(false) end
    if not id then
        if cell.art then cell.art.show(false); cell.artPlate.show(false) end
        return false
    end
    local entry = Gacha.LocalMovies.scene(id)
    if entry then
        if cell.art then cell.art.show(false); cell.artPlate.show(false) end
        if not cell.stamp then
            cell.stamp = kit.block(left+10,top+14,72,40,"324866",3)
            cell.time = kit.label(left+10,top+18,72,34,22,"EDF5FF",true,5)
        end
        kit.move(cell.stamp,left+10,top+14,72,40)
        kit.move(cell.time,left+10,top+18,72,34)
        cell.duration = Gacha.LocalMovies.duration(entry)
        cell.stamp.show(true)
        cell.time.show(true)
        return 80
    end
    if not cell.art then
        cell.artPlate = kit.block(left+10,top+6,56,56,"EFF2F7",3)
        cell.art = makeSeasonArt(kit,left+10,top+6,56,56,5)
    end
    if cell.movieId ~= id then
        cell.movieId, cell.movieArt = id, false
        local row = Gacha.LocalMovies.resolve(id)
        local g = row and (row.posterItem or row.item)
        if g and #g == 4 then
            local item = UE4.UItem.FindTemplate(g[1],g[2],g[3],g[4])
            if item then
                cell.artInset = row.kind=="weapon" and 2 or 0
                cell.movieArt = cell.art.load(item.Icon, {kind=row.kind, gdpl=g}, "thumbnail")
                if not cell.movieArt then modHost.log("warn","movies.icon",id) end
            end
        end
    end
    if cell.movieArt then
        local inset = cell.artInset
        kit.move(cell.artPlate,left+10,top+6,56,56)
        cell.art.place(left+10+inset,top+6+inset,56-2*inset,56-2*inset)
    end
    cell.artPlate.show(cell.movieArt)
    cell.art.show(cell.movieArt)
    return cell.movieArt and 64 or 0
end

local function stampStyle(cell, selected)
    if cell.stamp and cell.stamp.requested then
        cell.stamp.tint(selected and "FFFFFF" or "324866")
        cell.time.set(cell.duration,selected and "5055D6" or "EDF5FF")
    end
end

-- A single overlay on the current Screen. Borrow only the native video surface.
-- No pool window is opened. Layout checks run only while in fullscreen.
local function makeMoviePlayer(view, kit)
    local screen, api = view.screen, Gacha.LocalMovies
    local controls, surfaces = {}, {}
    local queue, pos, current, run, switch
    -- One music pause for the whole viewing, including clip changes and version swaps.
    -- The native lobby selector knows the user's track, scene and skin overrides.
    local music
    local function takeMusic()
        if music or UI.bDisabledSwitchBGM or not modHost.atSource(view.riki) then return end
        local main = UI.GetTop()
        if not main then return end
        music = {owner=main}
        local manager = UE4.UMapManager
        if manager and manager.PauseMusic and manager.ResumeMusic then
            local ok, result = pcall(manager.PauseMusic)
            music.paused = ok and result ~= false
        end
        modHost.log("info","movies.music",music.paused and "pause" or "capture")
    end
    local function restoreLobby()
        if view.riki then
            local cfg = UI.GetConfig("rikimain")
            if UI.GetWidgetMusic("rikimain") ~= "" or cfg and cfg.Music and cfg.Music ~= "" then
                UI.PlayMusicByName("rikimain")
                return "rikimain"
            end
        end
        -- The active interaction widget can override the base scene's Wwise state.
        -- Leave its separate ambience component alone and respect the user's track.
        local skin, id = PreviewMain.IsSkinMain()
        if skin and UI.GetWidgetMusic("main") == "" then
            local cfg = PreviewSkin.GetCurrentCfg()
            if cfg and cfg == PreviewSkin.GetSupportManifestationCfg(id)
                and cfg.sMapMuisc and cfg.sMapMuisc ~= "" then
                UE4.UWwiseLibrary.SetStateGroup(cfg.sMapMuisc)
                return "skin"
            end
        end
        UI.PlayMusicByName("main")
        return "main"
    end
    local function releaseMusic()
        local saved = music
        if not saved then return end
        music = nil
        if saved.paused then
            local ok = pcall(UE4.UMapManager.ResumeMusic)
            if not ok then modHost.log("warn","movies.music","resume failed") end
        end
        if UI.bDisabledSwitchBGM or not modHost.atSource(view.riki) or UI.GetTop() ~= saved.owner then
            modHost.log("info","movies.music","released")
            return
        end
        if saved.sceneChanged and UE4.UMapManager and UE4.UMapManager.RestoreMusic then
            -- Match the native sequence end order before selecting the lobby track.
            pcall(UE4.UMapManager.RestoreMusic)
        end
        local ok, source = pcall(restoreLobby)
        modHost.log(ok and "info" or "warn","movies.music",ok and "restore " .. source or "restore failed")
    end
    local function stopInterview()
        if not run or run.scene or run.interviewStopped then return end
        run.interviewStopped = true
        Audio.PlaySounds(3040)
    end
    local function action(x, y, w, label, fn)
        local btn = kit.button(x,y,w,56,24,label,function()
            if view.active() and controls.open then fn() end
        end)
        btn.style("314760","FFFFFF","405C7C")
        return btn
    end
    local mask = NewObject(UE4.UImage, screen)
    mask:SetColorAndOpacity(kit.color("0C1524").SpecifiedColor)
    kit.add(mask,0,0,1600,896,0,true)
    kit.block(0,0,1600,80,"19283D",2)
    kit.block(0,800,1600,96,"19283D",2)
    local name = kit.label(246,18,858,48,28,"FFFFFF")
    local count = kit.label(1120,19,204,46,24,"CFD9E6",true)
    local status = kit.label(448,824,624,48,24,"CFD9E6",true)
    local message = kit.label(184,414,1232,60,32,"FFFFFF",true)
    -- Keep the native player and its clock alive. Only resize its slot.
    local wide, guideTimer, overlay, tap, guide, instruction = false
    local resizeTimer, lastWidth, lastHeight
    local function hideGuide()
        if guideTimer then UE4.Timer.Cancel(guideTimer); guideTimer=nil end
        if guide then guide.show(false); instruction.show(false) end
    end
    local function sizeFull()
        if not wide or not run then return end
        local x0,y0,w,h = kit.bounds()
        if w <= 0 or h <= 0 or (w == lastWidth and h == lastHeight) then return end
        lastWidth, lastHeight = w,h
        local width = math.min(w,h*16/9)
        kit.move(overlay,x0,y0,w,h)
        kit.move(tap,x0,y0,w,h)
        kit.move(run.surface,800-width/2,448-width*9/32,width,width*9/16)
        kit.move(guide,581,y0+h*.06,438,58)
        kit.move(instruction,581,y0+h*.06+10,438,40)
    end
    local function watchSize()
        -- The stock viewport event only notifies two specific game windows.
        local timer
        timer = UE4.Timer.Add(.3,function()
            if not wide or resizeTimer ~= timer or not view.active() then return end
            sizeFull()
            watchSize()
        end)
        resizeTimer = timer
    end
    local function fullscreen(on)
        if on == wide then return end
        if on and (not run or not run.active or run.waiting) then return end
        wide = on
        if on then
            overlay.show(true)
            tap.show(true)
            sizeFull()
            watchSize()
            run.surface.slot:SetZOrder(8028)
            guide.show(true)
            instruction.show(true)
            local timer
            timer = UE4.Timer.Add(2.4,function()
                if guideTimer == timer then guideTimer=nil; hideGuide() end
            end)
            guideTimer = timer
        else
            if resizeTimer then UE4.Timer.Cancel(resizeTimer) end
            resizeTimer, lastWidth, lastHeight = nil,nil,nil
            hideGuide()
            overlay.show(false)
            tap.show(false)
            run.surface.slot:SetZOrder(8021)
            kit.move(run.surface,160,80,1280,720)
            screen:SetFocus()
        end
        modHost.log("info","movies.fullscreen",on and "on" or "off")
    end
    local function stop()
        fullscreen(false)
        if run then
            api.stop(run, true)
            run.surface.show(false)
            stopInterview()
            run = nil
        end
    end
    function controls.close()
        if not controls.open then return end
        controls.open = false
        local ok, err = pcall(stop)
        releaseMusic()
        if not ok then modHost.log("warn","movies.stop",tostring(err)) end
        current, queue = nil, nil
    end
    local function leave(all)
        if view.active() and controls.open then view.dispatch(nil,all) end
    end
    function controls.back()
        if wide then fullscreen(false) else leave(false) end
    end
    local zoom = action(1348,12,138,"全屏",function() fullscreen(true) end)
    overlay = kit.block(0,0,1600,896,"030609",7)
    guide = kit.block(581,60,438,58,"19283D",9)
    instruction = kit.label(581,70,438,40,24,"FFFFFF",true,10)
    instruction.set("点击画面或按 Esc 退出全屏")
    tap = kit.cover(controls.back)
    overlay.show(false)
    tap.show(false)
    hideGuide()
    action(32,12,194,"‹ 返回片库",controls.back)
    local x = action(1512,12,56,"×",function() leave(true) end)
    x.style("19283D","FFFFFF","405C7C")
    local function move(delta)
        pos = (pos - 1 + delta) % #queue + 1
        switch(queue[pos],delta>0 and "next" or "previous")
    end
    local prev = action(32,820,174,"上一部",function() move(-1) end)
    local nextOne = action(222,820,174,"下一部",function() move(1) end)
    local alt = action(1144,820,208,"切换至另版",function()
        if current and current.pair then switch(current.pair,"version") end
    end)
    local restart = action(1368,820,200,"重新播放",function()
        if current and (not run or not run.waiting) then switch(current.id,"replay") end
    end)
    restart.style("5055D6","FFFFFF","4246C6")

    local function surface(kind)
        if surfaces[kind] then return surfaces[kind] end
        local cls = "uw_gacha_" .. kind
        local donor = LoadWidget(string.format("/Game/UI/UMG/Gacha/Widgets/%s.%s_C",cls,cls))
        if not donor or not donor.MediaWidget then return end
        local media = donor.MediaWidget
        media:RemoveFromParent()
        kit.templates[#kit.templates+1] = donor
        local pane, layer = kit.pane, kit.layer
        kit.pane, kit.layer = "movie", 20
        local ok, element = pcall(kit.add,media,160,80,1280,720,1)
        kit.pane, kit.layer = pane, layer
        if not ok then error(element) end
        surfaces[kind] = element
        return element
    end
    local function unavailable()
        stopInterview()
        releaseMusic()
        fullscreen(false)
        zoom.enable(false)
        if run then run.surface.show(false) end
        modHost.log("warn","movies.failed",current.id)
        message.set("暂时无法播放这部影片，可以重试或切换到另一部。")
        status.set("播放失败")
        restart.enable(true)
    end
    switch = function(id,reason)
        stop()
        local row, path = api.resolve(id)
        current = {id=id}
        local scene = row and row.kind=="scene"
        local other = row and (scene and row.pair or row.alt and (id == row.id and id .. "_a" or row.id))
        if other and api.resolve(other) then current.pair = other end
        local main = row and row.id == id and row.version ~= "alternate"
        local edition = row and api.alternateLabel(row) or "另版"
        name.set(row and (row.name .. "　·　" .. (main and "主版本" or edition)) or "CG 鉴赏")
        count.set(pos .. " / " .. #queue)
        prev.show(#queue > 1)
        nextOne.show(#queue > 1)
        alt.show(current.pair ~= nil)
        alt.name(main and "切换至" .. edition or "切换至主版")
        if not row then return unavailable() end
        local kind = (scene or row.kind == "role") and "roleup" or id == "weapon_default" and "weapondefault" or "weaponup"
        local ok, element = pcall(surface,kind)
        if not ok or not element then
            modHost.log("warn","movies.surface",kind .. " " .. tostring(element))
            return unavailable()
        end
        message.set("")
        status.set("正在载入…")
        zoom.enable(false)
        restart.enable(false)
        element.show(true)
        run = {owner=screen, surface=element, media=element.widget, weapon=kind=="weaponup", path=path, audio=row.audio, scene=scene and row or nil}
        modHost.log("info","movies.action",reason .. " " .. id)
        takeMusic()
        run.lobbyMusic = music
        api.start(run, function()
            zoom.enable(true)
            status.set("正在播放")
            restart.enable(true)
            modHost.log("info","movies.play",id)
        end, function()
            stopInterview()
            releaseMusic()
            fullscreen(false)
            zoom.enable(false)
            status.set("播放完毕")
            modHost.log("info","movies.end",id)
        end, unavailable)
    end
    function controls.play(id, list, index)
        queue, pos, controls.open = list, index, true
        kit.switch("movie")
        switch(id,"open")
    end
    return controls
end
