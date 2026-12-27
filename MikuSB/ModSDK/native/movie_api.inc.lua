-- Generated from the local inventory. The public API returns identifiers, never paths.
do
    local api = {provider = __MOVIE_PROVIDER__}
    local rows = __MOVIE_ROWS__
    local index = {}
    local folder = "./Movies/_mp4/Windows/gacha/"
    for _, row in ipairs(rows) do
        index[row.id] = row
        if row.alt then index[row.id .. "_a"] = row end
    end

    local scenes, clips = __SCENE_ROWS__, {}
    local roots = {win="_mp4/Windows",boss205="m_boss205",boss501="m_boss501",prologue="Prologue"}
    for _, entry in ipairs(scenes) do
        entry.kind = "scene"
        clips[entry.id] = entry
    end

    function api.scene(id) return clips[id] end
    function api.duration(row)
        local seconds = math.floor(row.seconds + .5)
        return string.format("%d:%02d", seconds//60, seconds%60)
    end
    function api.alternateLabel(row)
        return (row.alt=="mapped" or row.source=="declared") and "和谐版" or "另版"
    end

    local function sceneAvailable(row)
        if not ResourceAmend or UE4.UGameplayStatics.GetPlatformName() ~= "Windows" then return false end
        return not (row.pair and row.version=="main" and ResourceAmend.IsFix())
    end

    function api.poolEnabled()
        if not api.provider or not ResourceAmend then return false end
        local settings = UE4.UUserSetting
        return not settings or not settings.GetBool or settings.GetBool("SnowSDK.Mod." .. api.provider .. ".enabled", true)
    end

    function api.poolPath(row)
        if not row or not ResourceAmend or (row.guarded and ResourceAmend.IsFix()) then return end
        local path = Gacha.GetMediaPath(row.id)
        local base = folder .. row.id
        if path == base .. ".mp4" or (row.alt and path == base .. "_a.mp4") then return path end
    end

    function api.resolve(id)
        local scene = clips[id]
        if scene then
            if not sceneAvailable(scene) then return end
            return scene, "./Movies/" .. roots[scene.folder] .. "/" .. scene.clip .. ".mp4"
        end
        local row = index[id]
        local path = api.poolPath(row)
        if not path then return end
        local requested = folder .. id .. ".mp4"
        if requested ~= path and ResourceAmend.IsFix() then return end
        return row, requested
    end

    function api.catalog(includeScenes)
        local items = {}
        local function append(row, id, pair)
            items[#items + 1] = {id=id, kind=row.kind, name=row.name, pool=row.pool, poolId=row.poolId,
                version=id == row.id and "main" or "alternate", pair=pair, source=row.alt}
        end
        for _, row in ipairs(rows) do
            local key = row.id
            local other = row.alt and key .. "_a"
            local main = api.resolve(key)
            local alternate = other and api.resolve(other)
            if main then append(row, key, alternate and other) end
            if alternate then append(row, other, main and key) end
        end
        if includeScenes then
            for _, clip in ipairs(scenes) do
                if sceneAvailable(clip) then
                    local paired = clip.pair and sceneAvailable(clips[clip.pair])
                    items[#items+1] = {id=clip.id, kind=clip.kind, name=clip.name,
                        version=clip.version, pair=paired and clip.pair or nil, source=clip.source,
                        caption=clip.caption, keywords=clip.keywords, collection=clip.collection,
                        seconds=clip.seconds, sound=clip.sound}
                end
            end
        end
        return items
    end

    function api.poolEntry(id)
        local row = index[id]
        if row and row.id == id then return row end
    end

    local function cancelTimer(run)
        if run.timer then UE4.Timer.Cancel(run.timer); run.timer = nil end
    end

    -- A sequence can have a music bed and several voices. Stop only this viewing's sounds.
    local function stopSceneAudio(run)
        if run.cueTimers then
            for _, timer in pairs(run.cueTimers) do UE4.Timer.Cancel(timer) end
            run.cueTimers = nil
        end
        if run.voices then
            for _, voice in ipairs(run.voices) do pcall(function() voice:Stop(false) end) end
            run.voices = nil
        end
    end

    local function playSceneAudio(run)
        if not run.scene.cues then return end
        if not Audio or not Audio.PlaySoundsEvent then
            print("[SnowMovies] sound",run.scene.id,"unavailable")
            return
        end
        run.voices, run.cueTimers = {}, {}
        for i, cue in ipairs(run.scene.cues) do
            local function play()
                if not run.active then return end
                run.cueTimers[i] = nil
                local musicCue = cue[2]:find("BGM",1,true)
                if musicCue and UI and UI.bDisabledSwitchBGM then return end
                if musicCue and run.lobbyMusic then run.lobbyMusic.sceneChanged = true end
                local ok, voice = pcall(Audio.PlaySoundsEvent, cue[2])
                if ok and voice then
                    run.voices[#run.voices+1] = voice
                else
                    print("[SnowMovies] sound",run.scene.id,i,"unavailable")
                end
            end
            if cue[1] == 0 then play()
            else run.cueTimers[i] = UE4.Timer.Add(cue[1],play) end
        end
    end

    function api.stop(run, close)
        if not run then return end
        run.active = false
        stopSceneAudio(run)
        cancelTimer(run)
        local player = run.media:GetMediaPlayer()
        if player then player.OnEndReached:Clear() end
        if close or run.waiting or (player and player:IsPreparing()) then
            -- Cancel the component's pending open as well as the underlying player.
            if run.weapon then run.media:Close()
            elseif player then player:Close() end
            run.owner.localMoviePath = nil
        end
    end

    -- A fresh run owns the delegate and startup timeout. Never chain a late callback
    -- into a widget that is already showing a different pool or gallery title.
    function api.start(run, ready, ended, failed)
        local media, owner = run.media, run.owner
        run.active, run.waiting = true, true
        local function fail(reason)
            if not run.active then return end
            api.stop(run, true)
            run.waiting = false
            print("[SnowMovies] failed", run.path, tostring(reason))
            failed()
        end
        local function opened()
            if not run.active or not run.waiting then return end
            local player = media:GetMediaPlayer()
            if not player then return fail("no player") end
            cancelTimer(run)
            run.waiting = false
            owner.localMoviePath = run.path
            player.OnEndReached:Clear()
            player.OnEndReached:Add(owner, function()
                if not run.active then return end
                run.active = false
                player.OnEndReached:Clear()
                stopSceneAudio(run)
                ended()
            end)
            if run.scene then playSceneAudio(run)
            elseif run.audio then Audio.PlaySounds(run.audio) end
            ready()
        end
        local function onOpen()
            if not run.active then return end
            local ok, err = pcall(opened)
            if not ok then fail(err) end
        end
        -- A successful Play can mean only "queued". Wait briefly for the codec
        -- before starting external sound. No checks run during normal playback.
        local attempts = 0
        local function awaitReady()
            if not run.active or not run.waiting then return end
            run.timer = nil
            local player = media:GetMediaPlayer()
            if player and player:IsReady() then return opened() end
            attempts = attempts + 1
            if attempts > 160 then return fail("open timeout") end
            run.timer = UE4.Timer.Add(.05, function()
                if not run.active then return end
                local ok, err = pcall(awaitReady)
                if not ok then fail(err) end
            end)
        end
        local function start()
            local player = media:GetMediaPlayer()
            if player then player.OnEndReached:Clear() end
            local same = owner.localMoviePath == run.path
            if run.weapon then
                -- Weapon UP uses the alternate async component. It has no Play method.
                if same and media:IsReady() and media:Seek(0) and media:Resume() ~= false then
                    return opened()
                end
                run.timer = UE4.Timer.Add(8, function()
                    if run.active and run.waiting then fail("open timeout") end
                end)
                local ok = media:OpenPlay(run.path, false, false, {owner, onOpen})
                if ok == false and run.waiting then fail("open rejected") end
            else
                if same and player and player:IsReady() and player:Rewind() ~= false and player:Play() ~= false then
                    return opened()
                end
                if media:Play(run.path, false, false) then return awaitReady() end
                fail("play rejected")
            end
        end
        local ok, err = pcall(start)
        if not ok then fail(err) end
    end

    Gacha.LocalMovies = api
end
