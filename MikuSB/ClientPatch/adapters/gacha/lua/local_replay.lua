-- A standard and a special banner can share a movie while only one auto-plays.
-- Match the native widget, movie and featured item. Never change the pool itself.
local function replayKey(cfg)
    if not cfg or cfg.tbPickUp or cfg.sWeaponSpine then return end
    local info = cfg.tbResourceInfo
    if not info or type(info[2]) ~= "string" or info[2] == "" then return end
    local slot = info[1] == "uw_gacha_roleup" and 9 or info[1] == "uw_gacha_weaponup" and 4
    local item = slot and info[slot]
    if type(item) == "table" and #item == 4 then
        return table.concat({cfg.nType, info[1], info[2], table.concat(item, ".")}, "/")
    end
end

local function sharedMovie(view, cfg)
    if cfg.nPoolVideo ~= 1 or not view.pageOf[cfg.nId] then return end
    local key = replayKey(cfg)
    if not key then return end
    if not view.replaySources then
        local sources = {}
        for id in pairs(view.pageOf) do
            local other = Gacha.GetCfg(id)
            if other and other.nPoolVideo ~= 1 then
                local source = replayKey(other)
                if source then sources[source] = other end
            end
        end
        view.replaySources = sources
    end
    local source = view.replaySources[key]
    if source and source:IsPoolVideo() then
        return Gacha.GetMediaPath(cfg.tbResourceInfo[2])
    end
end

local function showPoolMedia(self, cfg, realCfg)
    local res, view = self.pCurrentRes, self.localView
    if not view or view ~= Gacha.localView or view.owner ~= self then
        self:HideReplayBtn(not res:IsShowReplayBtn())
        res:OnShow(cfg, realCfg)
        return
    end

    -- OnShow rebinds a cached widget and starts its native intro or still frame.
    -- The previous widget's completion callback is cancelled when switching pools.
    view.manualReplayId = nil
    res:OnShow(cfg, realCfg)
    if res.cfg ~= cfg then return end
    local path = sharedMovie(view, cfg)
    if path then
        res.sCoverPath = path
        view.manualReplayId = realCfg.nId
    end
    self:HideReplayBtn(res.bIsPlayMedia or res.nDelayPlayAnim)
end
