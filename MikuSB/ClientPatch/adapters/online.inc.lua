-- Local client capability is negotiated once per login. Unknown servers and
-- unmodified clients keep their original training lists and room behavior.
local localCfg, localExit, localWait

function Online.IsLocalTraining(onlineId, levelId)
    return localCfg and localCfg.nOnlineId == onlineId and localCfg.nID == levelId
end

function Online.RequestLocalPractice()
    localExit, localWait = nil, nil
    if localCfg then
        -- A dropped entry reply must not lock the next login out of training.
        if OnlineTraining.bReqEnter and Online.IsLocalTraining(OnlineTraining:GetLevelOnineId(), OnlineTraining:GetLevelID()) then
            OnlineTraining.bReqEnter = false
            Launch.Class(LaunchType.ONLINE_CHAPTER):UnRegister(OnlineTraining.REQ_ENTER_LEVEL)
        end
        local mode = Online.GetConfig(localCfg.nOnlineId)
        if mode and mode.tbTraining == localCfg.list then mode.tbTraining = {} end
        localCfg = nil
    end
    if me and not Login.bOffLine then
        me:CallGS("OnlineActivity_Request", json.encode({
            nLocalPracticeVersion = 1,
            nLocalBossVersion = WorldBossLogic and WorldBossLogic.nLocalPracticeVersion or 0
        }))
    end
end

local function localLevel(r)
    if not Online.IsLocalTraining(r.nOnlineId, r.nID) then return end
    local mode = Online.GetConfig(r.nOnlineId)
    local level = OnlineTrainingLevel.Get(r.nID)
    if mode and level and Online.CheckOpen(mode) and OnlineTraining:CheckLevel(mode, level)
        and Map.IsCanOpen(level.nMapID) then return level end
end

local function sameRoom(r)
    return me and Map.GetCurrentID() == 2 and Online.GetRoomUnique() == r.nRoom
        and Online.GetOnlineId() == r.nOnlineId and Online.GetPreId() == r.nOnlineId
        and Online.GetOnlineState() <= Online.STATUS_READY
end

local function localRoom(r)
    if not sameRoom(r) then return end
    if r.sFrom == "wait" then
        localWait = r
        UE4.Timer.Add(r.nWait, function()
            if localWait == r and sameRoom(r) and Online.GetMatchState() then Online.MatchSwitch(false) end
        end)
        return
    end
    localWait = nil
    if not r.bSolo then
        UI.ShowTip("本地房间可以组队和准备，暂不支持多人战斗。退出房间后可选单人教学。")
        return
    end
    local function valid()
        local captains = Online.GetCaptain()
        return sameRoom(r) and #captains == 1 and captains[1] and not Online.GetMatchState()
            and UI.IsTop("Formation") and localLevel(r)
    end
    if localExit or UI.IsOpen("MessageBox") or not valid() then return end
    local text = r.sFrom == "match" and "暂时没有可匹配的本地队长。" or "本地房间未连接多人战斗服务。"
    UI.Open("MessageBox", text .. "退出当前房间，改为单人本地训练？仅记录教学通关。", function()
        if localExit or not valid() then return end
        localExit = r
        Online.ExitRoom(0)
        UE4.Timer.Add(15, function()
            if localExit ~= r then return end
            localExit = nil
            UI.CloseConnection()
            UI.ShowTip("退房尚未确认，请检查房间状态后重试。")
        end)
    end, function() end)
end

local function afterLocalExit(oldRoom)
    local r = localExit
    localExit, localWait = nil, nil
    if not r or r.nRoom ~= oldRoom or Online.GetPreId() ~= 0 or not UI.IsTop("Formation") then return end
    Online.SetMatchState(false)
    UI.Close("Formation", function()
        local level = localLevel(r)
        if not level or Online.GetPreId() ~= 0 or Map.GetCurrentID() ~= 2 then
            UI.ActiveTop()
            return
        end
        Launch.SetType(LaunchType.ONLINE_CHAPTER)
        OnlineTraining:SetLevelID(level.nID, r.nOnlineId)
        UI.SafeOpen("Formation", level.nID, false, level)
    end, true)
end

s2c.Register('OnlineActivity_Request', function(data)
    if not data then return end
    if data.tbLocalRoom then return localRoom(data.tbLocalRoom) end
    local cfg = data.tbLocalTraining
    if cfg and cfg.nOnlineId == 106 and cfg.nID == 60208 then
        local mode = Online.GetConfig(cfg.nOnlineId)
        local level = OnlineTrainingLevel.Get(cfg.nID)
        if mode and mode.nType == Online.AssaultOps_Type and #mode.tbTraining == 0 and level
            and level.nMapID == cfg.nID and level.nTeamRuleID == 7005 and Online.CheckOpen(mode) then
            cfg.list = {cfg.nID}
            mode.tbTraining, localCfg = cfg.list, cfg
        end
    end
    if data.bLocalBoss and WorldBossLogic and WorldBossLogic.RefreshLocalPersonal then
        WorldBossLogic.RefreshLocalPersonal()
    end
end)
