-- This entry is offered by the local history menu. It never rewrites the
-- original period rows, shared GID 18 values, rank configuration or quest IDs.
local localActs = {[24]=1,[25]=2,[26]=3,[27]=4,[28]=5,[30]=6,[31]=7,[32]=8,[33]=9,[35]=10,[36]=11}
local selection, waiting, sequence = nil, nil, 0
local practiceTip = '历史演练只保存本机战绩，不发放当期奖励，也不占用当期领取次数。'
local function inDlc(dlc)
    return me and not Login.bOffLine and me:GetAttribute(15, 1) == dlc
end

function SeasonBossLogic.LocalSeason()
    if selection and inDlc(selection.dlc) and me:Id() == selection.uid then return selection end
end

function SeasonBossLogic.LeaveLocalSeason()
    selection = nil
end

local function closeWait()
    if not waiting then return end
    UE4.Timer.Cancel(waiting.timer)
    waiting = nil
    UI.CloseConnection()
end

EventSystem.On(Event.Logined, function(reconnected)
    if not reconnected then selection = nil end
    closeWait()
end)

function SeasonBossLogic.HasOfflineTerms(dlc)
    local act = localActs[dlc]
    local group = act and SeasonBossLogic.tbTimeCfg and SeasonBossLogic.tbTimeCfg[act]
    return group and (group[1] or group[2]) ~= nil
end

local function openTerm(dlc, act, term)
    if waiting or not inDlc(dlc) then return UI.ShowTip('请重新选择对应的活动期次。') end
    local ok, reason = FunctionRouter.IsOpenById(FunctionType.SeasonBoss)
    if not ok then return UI.ShowMessage(reason[1]) end
    if not DLC_Logic.HasOfflineUI('DungeonsSeasonBoss') then return UI.ShowTip('客户端缺少弑神斗场界面。') end
    sequence = sequence + 1
    local request = {dlc=dlc, act=act, term=term, uid=me:Id(), serial=sequence}
    waiting = request
    UI.ShowConnection()
    request.timer = UE4.Timer.Add(5, function()
        if waiting == request then
            waiting = nil
            UI.CloseConnection()
            UI.ShowTip('未收到本机赛季确认，请重新选择。')
        end
    end)
    me:CallGS('SeasonBoss_CheckOpen', json.encode({nLocalSeason=1, nLocalDlc=dlc,
        nLocalAct=act, nLocalTerm=term, nLocalRequest=request.serial}))
end

function SeasonBossLogic.OpenOfflineTerms(dlc, back)
    if not inDlc(dlc) or not SeasonBossLogic.HasOfflineTerms(dlc) then return UI.ShowTip('此期没有对应的弑神斗场。') end
    local act = localActs[dlc]
    local rows = {}
    for _, term in ipairs(act == 11 and {2, 1} or {1, 2}) do
        local zones = SeasonBossLogic.tbTimeCfg[act][term]
        if zones and zones[1] and zones[2] then
            local name = term == 1 and '上半期' or '下半期'
            rows[#rows+1] = {label=name .. (act == 11 and '挑战' or '演练'), term=term}
        end
    end
    local title = act == 11 and '弑神斗场 · 仅限本机任务奖励' or '弑神斗场 · 演练不发当期奖励'
    NativeSoloMenu.Choose(title, rows, function(_, row) openTerm(dlc, act, row.term) end, back)
end

local function copyWindow(row)
    local view = {}
    for k, v in pairs(row) do view[k] = v end
    -- The client checks both the level and the zone at several points. Use
    -- the same local closing time as OfflineDlcHistory in these views only.
    view.nEndTime = 2082657600
    return view
end

local function viewSelection(request, reply)
    if not inDlc(request.dlc) or request.uid ~= me:Id() or not reply or reply.err
        or reply.nLocalAct ~= request.act or reply.nLocalDlc ~= request.dlc or reply.nLocalTerm ~= request.term
        or type(reply.nLocalVisit) ~= 'number' or reply.nLocalVisit <= 0
        or reply.bLocalPractice ~= (request.act ~= 11) or not reply.tbLocalZones then return end
    local original = SeasonBossLogic.tbTimeCfg[request.act]
    local zones = original and original[request.term]
    if not zones then return end
    local current = {}
    request.periods = {original[1], original[2]}
    request.periods[request.term] = current
    request.levels, request.missions = {}, {}
    request.visit, request.practice = reply.nLocalVisit, reply.bLocalPractice
    for side = 1, 2 do
        local src, server = zones[side], reply.tbLocalZones[side]
        if not src or src.nZoneID ~= side or not server or server.nZoneID ~= side or not server.tbLevels then return end
        local zone = copyWindow(src)
        current[side] = zone
        zone.nRewardTime, zone.tbTaskID = zone.nEndTime, {}
        for diff = 1, 5 do
            local id = src.tbLevelList[diff]
            local level = SeasonBossLogic.tbLevelCfg[id]
            if id ~= server.tbLevels[diff] or not level then return end
            local view = copyWindow(level)
            local task = server.tbTasks and server.tbTasks[diff] or 0
            view.tbAward = 0
            if not request.practice and task > 0 and task == src.tbTaskID[diff] then
                zone.tbTaskID[#zone.tbTaskID+1] = task
                request.missions[#request.missions+1] = task
                view.tbAward = task
            end
            request.levels[id] = view
        end
    end
    return request
end

local function receiveLocal(reply)
    if not (reply and reply.nLocalSeason == 1) then
        if not waiting then return false end
    elseif not waiting or reply.nLocalRequest ~= waiting.serial then return true end
    local request = waiting
    closeWait()
    selection = viewSelection(request, reply)
    if not selection then
        UI.ShowTip('本机未确认该期的分区与关卡，请返回活动列表重选。')
        return true
    end
    SeasonBossLogic.SetCurSelectZone(0)
    SeasonBossLogic.SetCurSelectLevelIndex(0)
    SeasonBossLogic.nSeed = nil
    UI.SafeOpen('DungeonsSeasonBoss', selection.act)
    if request.practice then UI.ShowTip(practiceTip)
    elseif #request.missions < 10 then UI.ShowTip('部分奖励缺少对应的本机任务，暂不可领取。') end
    return true
end

function SeasonBossLogic.LocalLevelReady(level)
    local active = SeasonBossLogic.LocalSeason()
    if not active then return true end
    if active.levels[level.nLevelID] ~= level then
        UI.ShowTip('关卡已切换，请重新选择。')
        return false
    end
    local found = UE4.UMapManager.Find(level.nMapID)
    local asset = level.sTaskPath and level.sTaskPath:match('^([^%.]+)%.')
    -- Every audited task path is <MapPath>_<difficulty>.<name>.
    local map = asset and asset:match('^(.+)_%d+$')
    if not found or not Map.IsCanOpen(level.nMapID) or not map
        or not UE4.UUMGLibrary.IsFileExist('Blueprints/LevelTask/Level/' .. map .. '.umap') then
        UI.ShowTip('无法进入弑神斗场地图 ' .. tostring(level.nMapID))
        return false
    end
    if not UE4.UUMGLibrary.IsFileExist('Blueprints/LevelTask/Tasks/' .. asset .. '.uasset') then
        UI.ShowTip('客户端缺少弑神斗场关卡资源 ' .. tostring(level.nLevelID))
        return false
    end
    return true
end

local function tagSeason(body)
    local active = SeasonBossLogic.LocalSeason()
    if not active then return end
    body.nLocalSeason, body.nLocalDlc, body.nLocalVisit = 1, active.dlc, active.visit
    body.nLocalAct, body.nLocalTerm = active.act, active.term
end

function SeasonBossLogic.ShowLocalRewards(active)
    if active.practice then return UI.ShowTip(practiceTip) end
    local claimable, valid, claimed = {}, 0, 0
    for _, id in ipairs(active.missions) do
        local quest = Achievement.GetQuestConfig(id)
        if quest then
            valid = valid + 1
            if Achievement.IsReceive(quest) then claimed = claimed + 1
            elseif Achievement.CheckAchievementReward(quest) == Achievement.STATUS_CAN then
                claimable[#claimable+1] = id
            end
        end
    end
    local status = string.format('本期任务已领取 %d/%d，可领取 %d。', claimed, valid, #claimable)
    if valid < 10 then status = status .. '其余任务缺少配置，暂不可领取。' end
    if #claimable == 0 then return UI.ShowTip(status) end
    UI.Open('MessageBox', status .. '\n领取已完成的本机任务奖励？', function()
        if SeasonBossLogic.LocalSeason() == active then SeasonBossLogic.GetReward(claimable) end
    end)
end
