-- Inert until the user opens the local DLC32 menu and the local server replies.
local solo, opening, serial = nil, nil, 0
local enterApi = 'DLC_RMOL_EnterLevel'
local giveupApi = 'DLC_RMOL_LevelGiveup'
local endApi = 'DLC_RMOL_LevelEnd'
-- Keep the three native sends explicit, including retries and capability checks.
local function dispatchLevel(api, body)
    if api == enterApi then
        me:CallGS('DLC_RMOL_EnterLevel', body)
    elseif api == giveupApi then
        me:CallGS('DLC_RMOL_LevelGiveup', body)
    elseif api == endApi then
        me:CallGS('DLC_RMOL_LevelEnd', body)
    end
end

local function notify(message)
    UI.CloseConnection()
    UI.Open('MessageTip', message)
end

function DLC_RMOL.IsOffline()
    return solo and me and me:Id() == solo.uid
end

local function fileExists(path)
    local library = UE4 and UE4.UUMGLibrary
    if not library or not library.IsFileExist then return false end
    local ok, found = pcall(library.IsFileExist, path)
    return ok and found == true
end

local function checkFile(path)
    if fileExists(path) then return true end
    notify('绘梦沙盘无法确认本地资源，已停止加载\n' .. path)
    return false
end

local function blueprint(path)
    local file = type(path) == 'string' and path:match('^/Game/([^%.]+)')
    return file and file .. '.uasset'
end

local function modelReady(modelPath)
    local file = blueprint(modelPath)
    return file and fileExists(file)
end

function DLC_RMOL.CheckOfflineLevel(level, girl)
    if not DLC_RMOL.IsOffline() then return true end
    if not level or not level.Session or level.Session.ID ~= 1 or (level.Type ~= 'Normal' and level.Type ~= 'Challenge') then
        notify('单机模式仅支持沙盒推演和棋盘挑战')
        return false
    end
    local cfg = RMOL_Config:GetLevel(level.ID)
    if not cfg or not cfg.MapName or #cfg.MapName == 0 or not cfg.ChessFile or #cfg.ChessFile == 0
        or not cfg.MapId or cfg.MapId <= 0 or not cfg.AIId then
        notify('绘梦沙盘缺少此关的地图配置')
        return false
    end
    local unlocked, tip = level:Available()
    if not unlocked then UI.ShowTip(tip or 'ui.TxtNotOpen') return false end
    if not girl then
        girl = UE4.UUserSetting.GetInt(string.format('DLC_RMOL_SelectedRole_%d', me:Id()), 1)
        local selected = DLC_RMOL.GetGirl(girl)
        if not selected or not selected:Available() then girl = 1 end
    end
    local files = {
        'Mod/RMOL/Maps/' .. cfg.MapName .. '.umap',
        'Mod/RMOL/Blueprints/BP_RMOL_GM.uasset',
        'Settings/_Mod/RMOL/maps/' .. cfg.ChessFile,
        'Settings/_Mod/RMOL/rmol_config.lua',
        'Mod/RMOL/Blueprints/ImagEffect/BP_ColorBlend.uasset',
        'Mod/RMOL/Blueprints/Items/RMOL_Touzi.uasset',
        'UI/Config/FormationRmolActor.uasset',
        'UI/UMG/Rmol/umg_rmol_formation.uasset',
        'UI/UMG/Rmol/umg_fight_rmol.uasset',
        'UI/UMG/Rmol/umg_fight_rmol_pause.uasset'
    }
    if not level:IsPassed() and cfg.GuidePath and #cfg.GuidePath > 1 then
        local guide = blueprint(cfg.GuidePath)
        if not guide then notify('绘梦沙盘缺少此关的引导配置') return false end
        files[#files+1] = guide
    end
    for _, id in ipairs({girl, cfg.AIId}) do
        local npc = RMOL_Config:GetNpc(id)
        local file = npc and blueprint(npc.ModelPath)
        if not file or not RMOL_Config:GetSkill(npc.SkillId) then
            notify('绘梦沙盘缺少此关的角色或技能配置')
            return false
        end
        files[#files+1] = file
    end
    for _, file in ipairs(files) do
        if not checkFile(file) then return false end
    end
    local ok, found = pcall(UE4.UMapManager and UE4.UMapManager.Find, cfg.MapId)
    if not ok or not found then
        notify('绘梦沙盘无法找到地图编号 ' .. tostring(cfg.MapId))
        return false
    end
    return true
end

local function finishWait(request)
    if request.timer then UE4.Timer.Cancel(request.timer) end
    request.timer = nil
    UI.CloseConnection()
end

local function openPage()
    if DLC_RMOL.IsOffline() then UI.SafeOpen('RMOLMain', 1) end
end

function DLC_RMOL.OpenOffline(session)
    if session ~= 1 or not me then return false end
    if opening or (DLC_RMOL.IsOffline() and solo.pending) then return true end
    solo = nil
    local current = DLC_RMOL.GetSession(session)
    if not current or not current.GrowLevels or #current.GrowLevels ~= 30
        or #current.NormalLevels ~= 9 or #current.ChallengeLevels ~= 8 then
        notify('绘梦沙盘缺少本期配置')
        return true
    end
    local unlocked, tips = Condition.Check(current.Condition)
    if not unlocked then UI.ShowTip(tips and tips[1] or 'ui.TxtNotOpen') return true end
    for _, name in ipairs({'main','process_level','challenge','reward'}) do
        if not checkFile('UI/UMG/Rmol/umg_rmol_' .. name .. '.uasset') then return true end
    end
    serial = serial + 1
    local request = {uid=me:Id(), number=serial}
    opening = request
    UI.ShowConnection()
    request.timer = UE4.Timer.Add(3, function()
        if opening ~= request then return end
        opening, request.timer = nil, nil
        notify('本地服务未响应，暂时无法打开绘梦沙盘')
    end)
    dispatchLevel(enterApi, json.encode({Session=1, Probe=request.number}))
    return true
end

local function onProbe(param)
    local request = opening
    if not request or (param.Probe and param.Probe ~= request.number) then return end
    opening = nil
    finishWait(request)
    if not me or me:Id() ~= request.uid then return end
    if param.Offline ~= 1 or param.Probe ~= request.number or param.Session ~= 1 or type(param.Run) ~= 'number' then
        notify('本地服务暂时无法开启绘梦沙盘')
        return
    end
    local view = {uid=request.uid, run=param.Run}
    solo = view
    if param.Pending and param.Pending > 0 then
        local level = DLC_RMOL.GetLevel(param.Pending)
        if not level or level.Session.ID ~= 1 or level.Type == 'PVP' then
            notify('上次对局与当前版本不匹配，请保留存档并检查配置')
            return
        end
        UI.Open('MessageBox', '上次对局尚未结束。要放弃该局并返回选关吗？放弃不会结算奖励。', function()
            if view == solo and DLC_RMOL.IsOffline() then level:Giveup({}, openPage) end
        end)
    else
        openPage()
    end
end

local function sendRequest(view, request)
    if view ~= solo or not DLC_RMOL.IsOffline() or view.pending then return end
    view.pending = request
    UI.ShowConnection()
    request.timer = UE4.Timer.Add(5, function()
        if view.pending ~= request then return end
        view.pending, request.timer = nil, nil
        UI.CloseConnection()
        if view == solo and DLC_RMOL.IsOffline() then
            UI.Open('MessageBox', '尚未收到绘梦沙盘回执，是否重试？', function()
                sendRequest(view, request)
            end)
        end
    end)
    dispatchLevel(request.api, request.body)
end

local function sendLevel(api, params)
    if not DLC_RMOL.IsOffline() then
        dispatchLevel(api, json.encode(params))
        return
    end
    params.Session = 1
    params.Run = solo.run + (api == enterApi and 1 or 0)
    sendRequest(solo, {api=api, body=json.encode(params), level=params.Level, run=params.Run})
end

local function received(api, param)
    if api == enterApi and (opening or param.Probe) then
        onProbe(param)
        return true
    end
    if not DLC_RMOL.IsOffline() then return false end
    local request = solo.pending
    if not request or request.api ~= api or (param.Run and param.Run ~= request.run) then return true end
    local view = solo
    view.pending = nil
    finishWait(request)
    if param.Retry then
        UI.Open('MessageBox', '本次进度保存失败。要重试吗？', function() sendRequest(view, request) end)
        return true
    end
    if param.Err or param.sErr or param.Level ~= request.level or param.Run ~= request.run
        or (api == enterApi and param.Session ~= 1) then
        notify('绘梦沙盘请求未通过，请重新选关或检查队伍与进度')
        return true
    end
    view.run = request.run
    return false
end
