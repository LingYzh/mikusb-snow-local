-- Display policy belongs to this local screen. Leave pool data, availability,
-- the native version resolver and the client's first-play flags untouched.
local function poolMovie(cfg, realCfg)
    local info = cfg.tbResourceInfo
    local name = info and info[2]
    local api = Gacha.LocalMovies
    local entry = api.poolEntry(name)
    if not entry or not ResourceAmend then return end
    if (cfg.nPoolVideo == 2 and not cfg:IsPoolVideo())
        or (realCfg.nPoolVideo == 2 and not realCfg:IsPoolVideo())
        or (entry.guarded and ResourceAmend.IsFix()) then return end

    local role = info[1] == "uw_gacha_roleup"
    local loop = info[1] == "uw_gacha_weapondefault"
    if loop then
        if #entry.item ~= 0 then return end
    else
        if not role and info[1] ~= "uw_gacha_weaponup" then return end
        local item = info[role and 9 or 4]
        if type(item) ~= "table" or #item ~= 4 or item[1] ~= (role and 1 or 2)
            or table.concat(item, ".") ~= table.concat(entry.item, ".") then return end
    end

    local path = api.poolPath(entry)
    if not path then return end
    return {id = realCfg.nId, cfg = cfg, real = realCfg, role = role, loop = loop, path = path}
end

local function stopPoolMovie(self)
    local view = self.localView
    local movie = view and view.movie
    if not movie then return end
    view.movie = nil
    local res = movie.res
    if not res then return end
    if not movie.loop then
        Gacha.LocalMovies.stop(movie.run)
        return
    end
    local player = res.MediaWidget:GetMediaPlayer()
    if player then
        player.OnEndReached:Clear()
        if player:IsPreparing() then
            player:Close()
            res.localMoviePath = nil
            if movie.loop then res.bHasPlay = false end
        end
    end
end

local function showPoster(res, movie)
    local cfg = movie.cfg
    if movie.role or cfg.sWeaponSpine then
        res:PlayCGSpine(true, cfg)
    else
        -- Hold the configured display frame only after the complete clip.
        res.MediaWidget:Pause()
        res.MediaWidget:Seek(tonumber(cfg.tbResourceInfo[5]) or 2)
        WidgetUtils.SelfHitTestInvisible(res.Title)
        res:PlayAnimationForward(res.AllEnter)
    end
end

local function playPoolMovie(self, movie, replay)
    local res, cfg = movie.res, movie.cfg
    local api, media = Gacha.LocalMovies, res.MediaWidget
    local player = media:GetMediaPlayer()
    if replay and ((movie.run and movie.run.waiting) or (player and player:IsPreparing())) then return end
    api.stop(movie.run)
    if replay then
        Audio.PlaySounds(3040)
        res:PlayAnimation(res.VideoEnter)
    end
    if movie.role then
        res.bIsPlayMedia = true
        res:PlayCGSpine(false, cfg)
    else
        res:ClearTimer()
        if cfg.sWeaponSpine then res:PlayCGSpine(false) end
        WidgetUtils.HitTestInvisible(media)
        WidgetUtils.Collapsed(res.Title)
    end

    Gacha.TryGC()
    local run = {owner=res, media=media, weapon=not movie.role, path=movie.path,
                 audio=tonumber(cfg.tbResourceInfo[movie.role and 11 or 6])}
    movie.run = run
    api.start(run, function()
        print(replay and "[LocalGacha] replay" or "[LocalGacha] auto", movie.id, cfg.nId, movie.path, true)
    end, function()
        print("[LocalGacha] end", movie.id, cfg.nId)
        showPoster(res, movie)
    end, function()
        -- Retain the native title and replay button even if a decoder rejects a file.
        if movie.role or cfg.sWeaponSpine then
            showPoster(res, movie)
        else
            res.sCoverPath = movie.path
            res.nSecond = tonumber(cfg.tbResourceInfo[5]) or 2
            res.nMovieLength = tonumber(cfg.tbResourceInfo[7])
            res.nDelayNum = tonumber(cfg.tbResourceInfo[8]) or 0
            WidgetUtils.SelfHitTestInvisible(res.Title)
            res:PlayAnimationForward(res.AllEnter)
            res:PlayMedia(false)
        end
    end)
end

local function tryPoolMovie(self, cfg, realCfg)
    local res, view = self.pCurrentRes, self.localView
    if not view or view ~= Gacha.localView or view.owner ~= self then return false end
    stopPoolMovie(self)
    if not Gacha.LocalMovies.poolEnabled() then return false end
    view.manualReplayId = nil
    local movie = view.pageOf[realCfg.nId] and poolMovie(cfg, realCfg)
    view.movie = movie
    if movie and not movie.loop then
        res:OnShow(cfg, realCfg, function(widget)
            movie.res = widget
            playPoolMovie(self, movie, false)
        end)
    else
        -- The permanent weapon pool already plays its complete movie on loop.
        res:OnShow(cfg, realCfg)
        if movie and res.cfg == cfg then
            movie.res = res
            print("[LocalGacha] auto", movie.id, cfg.nId, movie.path, res.bHasPlay)
        end
    end
    self:HideReplayBtn(not movie and (res.bIsPlayMedia or res.nDelayPlayAnim))
    return true
end

local function clickPoolReplay(self)
    local res, view = self.pCurrentRes, self.localView
    if not res or not self:IsOpen() then return end
    if not view then return res:OnClickReplay() end
    if view ~= Gacha.localView or view.owner ~= self or not WidgetUtils.IsVisible(self.BtnReplay) then return end
    local movie = view.movie
    if not movie then return res:OnClickReplay() end
    if movie.res ~= res or movie.id ~= self.nId or movie.cfg ~= self:GetLinkCfg() or res.cfg ~= movie.cfg then return end
    if movie.loop then
        local player = res.MediaWidget:GetMediaPlayer()
        if player and player:IsPreparing() then return end
        res:OnHide()
        res:OnShow(movie.cfg)
        print("[LocalGacha] replay", movie.id, movie.cfg.nId, movie.path, res.bHasPlay)
    else
        playPoolMovie(self, movie, true)
    end
end
