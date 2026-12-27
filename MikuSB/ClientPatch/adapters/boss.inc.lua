-- Local solo challenges use the selected save's personal board. Never change
-- the exported event or Top-N mail periods.
WorldBossLogic.nLocalPracticeVersion = 1

function WorldBossLogic.RefreshLocalPersonal()
    local id = me:GetAttribute(WorldBossLogic.GID, 0)
    local phase = me:GetAttribute(WorldBossLogic.GID, 1)
    local rows = WorldBossLogic.tbBossListCfg[id]
    local cfg = rows and rows[phase]
    if cfg and cfg.nReferRank2 then
        me:CallGS("WorldBossLogic_CheckReward", json.encode({
            bLocalPersonal = true, nID = id, nActID = phase, tbID = {cfg.nReferRank2}
        }))
    end
end

local function localBossPrompt(offer)
    local function check()
        if not me or Login.bOffLine or Map.GetCurrentID() ~= 2 or not UI.IsTop("Main")
            or Online.GetPreId() ~= 0 or Online.GetJoinId() ~= 0 or GuideLogic.IsGuiding()
            or GetTime() >= offer.nEndTime then return end
        local id = me:GetAttribute(WorldBossLogic.GID, 0)
        local phase = me:GetAttribute(WorldBossLogic.GID, 1)
        local rows = WorldBossLogic.tbBossListCfg[id]
        local cfg = rows and rows[phase]
        local level = WorldBossLogic.GetLevelCfg(offer.nLevelID)
        if id ~= offer.nID or phase ~= offer.nActID or not cfg or not level
            or cfg.tbLevelList[1] ~= offer.nLevelID or not Map.IsCanOpen(level.nMapID)
            or not FunctionRouter.IsOpenById(FunctionType.WorldBoss)
            or not Condition.Check(cfg.tbCondition) or not Condition.Check(level.tbCondition)
            or WorldBossLogic.GetChallengeNum() <= 0 then return end
        return level
    end
    if UI.IsOpen("MessageBox") then return end
    if not check() then
        UI.ShowTip("请回到主界面，确认已解锁世界首领且还有挑战次数，再发起本地挑战。")
        return
    end
    UI.Open("MessageBox", "进入世界首领本地挑战？保存战报会消耗一次挑战次数，只计个人任务。", function()
        local level = check()
        if not level then UI.ShowTip("ui.TxtNotOpen") return end
        var.nID, var.nActID = offer.nID, offer.nActID
        var.localBoss = offer
        WorldBossLogic.SetLevelID(offer.nLevelID)
        Launch.SetType(LaunchType.WORLD_BOSS)
        UI.SafeOpen("Formation", nil, nil, level)
    end, function() end)
end
