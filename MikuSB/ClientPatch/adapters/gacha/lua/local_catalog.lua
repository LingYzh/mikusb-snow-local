-- The configured dates and template identifiers come only from the local catalogue.
-- Neither the original display table nor the stored UP and pity records are rewritten.
local localRequest = 0
local pendingLocal, openingPool

function Gacha.OpenOfflinePools()
    return FunctionRouter.GoTo(FunctionType.Welfare)
end

local function directPool(id)
    if type(id) ~= "number" or id <= 0 or id % 1 ~= 0 then return false end
    local cfg = Gacha.tbGacha and Gacha.GetCfg(id)
    return cfg and cfg.nId == id and (cfg.nType == 2 or cfg.nType == 5)
        and not cfg.tbPickUp and type(cfg.tbPool) == "table" and #cfg.tbPool > 0
        and not cfg:IsOpenUpSelect() and cfg:IsOpen()
end

local function recruitmentOpen()
    local route = FunctionRouter.Get(FunctionType.Welfare)
    return route and route.sUI == "Gacha" and FunctionRouter.IsOpenById(FunctionType.Welfare)
end

-- UI registers the widget before OnInit. Bind that exact instance even if
-- initialization fails before the catalogue request in OnOpen.
function Gacha.BindOfflinePool(owner, id, options)
    if not openingPool or options ~= openingPool or id ~= openingPool.nLocalCenterPool then return false end
    openingPool.owner = openingPool.owner or owner
    return openingPool.owner == owner
end

-- SafeOpen would replace an existing window. Only issue a new, synchronous route
-- and accept the instance that received this particular intent.
function Gacha.OpenOfflinePool(id)
    if openingPool or pendingLocal or Gacha.localView or Gacha.bDisableInput
        or UI.bPoping or UI.bCloseAllIng or UI.bOpenConnection or (UI.nStackUICloseCount or 0) > 0
        or (UI.tbLoadingQueue and UI.tbLoadingQueue.gacha)
        or UI.GetUI("Gacha") or UI.IsOpen("GachaTap") or UI.IsOpen("Connection") then
        return false, "招募正在打开或切换，请稍后再试。"
    end
    if not me or not me:IsLogined() or not recruitmentOpen() or not directPool(id) then
        return false, "该招募暂未开放。"
    end
    local intent = {nLocalCenterPool=id}
    openingPool = intent
    local ok = pcall(FunctionRouter.GoTo, FunctionType.Welfare, id, intent)
    openingPool = nil
    local owner = intent.owner
    if not owner or UI.GetUI("Gacha") ~= owner then return false, "未能打开该招募。" end
    if not ok or owner.localCenterPool ~= id then
        if owner.localCenterPool then Gacha.bDisableInput = false end
        UI.Close(owner)
        return false, "未能打开该招募。"
    end
    return true
end

function Gacha.LocalFree(id)
    local view = Gacha.localView
    return view and view.uid == me:Id() and view.pageOf[id] ~= nil
end

-- The offline server owns both the daily counter and the lifetime retry token.
-- Client builds can omit the daily column or expose a different attribute value.
local function drawCounts(state)
    if type(state) == "table" and type(state.nTotal) == "number" and state.nTotal >= 0
        and type(state.nToday) == "number" and state.nToday >= 0
        and type(state.nReset) == "number" and state.nReset > 0 then return state end
end

function Gacha.RemainingDraws(id)
    local view = Gacha.localView
    local state = Gacha.LocalFree(id) and view.draw
    local limit = state and view.limits[id]
    if not limit then return Gacha.Check_GetDailyLeftTime() end
    if state.nToday == 0 or GetTime() >= state.nReset then return limit end
    return math.max(0, limit - state.nToday), state.nReset
end

local function acceptDrawCounts(reply)
    local view = Gacha.localView
    local state = drawCounts(reply.tbLocalDraw)
    if not state or not view or view.uid ~= me:Id() then return end
    if view.draw and (state.nTotal < view.draw.nTotal or state.nReset < view.draw.nReset) then return end
    view.draw = state
    local owner = view.owner
    if owner and owner.nId and UI.GetUI("Gacha") == owner then owner:UpdateDailyTime() end
    print("[LocalGacha] result", reply.sErr or "ok", state.nTotal, state.nToday)
end

local function localConfig(row, times)
    if type(row) ~= "table" or type(row[1]) ~= "number" or type(row[2]) ~= "number"
        or row[2] < 20000101 or row[2] > 29991231 or type(row[5]) ~= "table" then return end
    local cfg = Gacha.GetCfg(row[1])
    if not cfg or cfg.nType ~= row[3] or cfg.nProtectTag ~= row[4] or not cfg.tbTag
        or not cfg.tbResourceInfo or not cfg.tbResourceInfo[1] or not cfg.tbCastOne
        or not cfg.tbCastOne[1] or not cfg.tbCastTen or not cfg.tbCastTen[1] then return end
    local time = times[row[1]]
    if type(time) ~= "table" or not time[1] or not time[2] then return end
    local first, last = ParseTime(time[1]), ParseTime(time[2])
    if not first or not last or not IsInTime(first, last, GetTime()) then return end
    if cfg:IsNewPool() and cfg:GetTotalTime() >= cfg.nFreshmanTime then return end
    if cfg.tbPickUp then
        if #cfg.tbPickUp == 0 or #cfg.tbPickUp ~= #row[5] then return end
        local choices = {}
        for _, id in ipairs(row[5]) do choices[id] = true end
        for _, link in ipairs(cfg.tbPickUp) do
            if not choices[link[1]] or not link[2] then return end
            choices[link[1]] = nil
        end
        local current = cfg:GetCurrentPickUp()
        if current ~= 0 then
            local found = false
            for _, link in ipairs(cfg.tbPickUp) do
                if current == link[1] then found = true break end
            end
            if not found then return end
        end
    else
        if #row[5] ~= 0 or not cfg.tbPool or #cfg.tbPool == 0
            or not Gacha.GetPoolRarityCfg(cfg.nProbability) or not Gacha.GetPoolRarityCfg(cfg.nProbabilityTen) then return end
        for _, name in ipairs(cfg.tbPool) do
            local pool = Gacha.GetPoolCfg(name)
            if not pool or not next(pool) then return end
        end
        if cfg:IsOpenUpSelect() and #Gacha.GetUps(cfg) == 0 then return end
    end
    return cfg
end

local function localPages(reply)
    if reply.nLocalGacha ~= 1 or reply.bLocalNoCost ~= true or reply.sErr
        or type(reply.tbLocalPools) ~= "table" or type(reply.tbOpenTime) ~= "table" then return end
    local rows, usable, limits = {}, {}, {}
    for _, row in ipairs(reply.tbLocalPools) do
        local cfg = localConfig(row, reply.tbOpenTime)
        if cfg and not rows[cfg.nId] then
            rows[cfg.nId] = row
            if type(row[6]) == "number" and row[6] > 0 then limits[cfg.nId] = row[6] end
            if not cfg.tbPickUp then usable[cfg.nId] = true end
        end
    end
    for id, row in pairs(rows) do
        if #row[5] > 0 then
            local ready = true
            for _, child in ipairs(row[5]) do
                if not usable[child] then ready = false break end
            end
            if ready then usable[id] = true end
        end
    end
    if not next(usable) then return end

    local current, seen, extra = {}, {}, {}
    for _, info in ipairs(Gacha.tbDisplayGroup or {}) do
        local id = info.nGachaId
        if usable[id] and not seen[id] then
            current[#current + 1] = info
            seen[id] = true
        end
    end
    for id in pairs(usable) do
        if not seen[id] then extra[#extra + 1] = rows[id] end
    end
    table.sort(extra, function(a,b)
        if a[2] ~= b[2] then return a[2] > b[2] end
        if a[1] % 100 ~= b[1] % 100 then return a[1] % 100 > b[1] % 100 end
        return a[1] > b[1]
    end)

    local pages, pageOf, page, group, day, within, batch = {}, {}, nil, nil, nil, 0, 0
    if #current > 0 then pages[1] = current end
    for _, row in ipairs(extra) do
        local id, date = row[1], row[2]
        if date ~= day or within == 8 then
            batch = date == day and batch + 1 or 1
            day, within = date, 0
            if not page or #page >= 16 then
                page = {}
                pages[#pages + 1] = page
            end
            group = string.format("%04d.%02d.%02d", math.floor(date/10000), math.floor(date/100)%100, date%100)
            if batch > 1 then group = group .. " · " .. batch end
        end
        within = within + 1
        page[#page + 1] = {nGachaId=id, nId=id, sGroupName=group, sLocalName=group}
    end
    for n, display in ipairs(pages) do
        for _, info in ipairs(display) do
            local id = info.nGachaId
            pageOf[id] = n
            Gacha.GetCfg(id).tbPoolTime = reply.tbOpenTime[id]
        end
    end
    local state = drawCounts(reply.tbLocalDraw)
    if state then print("[LocalGacha] catalog", state.nTotal, state.nToday, state.nReset) end
    return {uid=me:Id(), pages=pages, pageOf=pageOf, previous={}, hasCurrent=#current > 0,
        draw=state, limits=limits,
        settingsKey="MikuSB.Gacha.Last." .. tostring(me:Id())}
end

local function clearPending()
    local request = pendingLocal
    pendingLocal = nil
    if request and request.timer then UE4.Timer.Cancel(request.timer) end
    return request
end

function Gacha.CloseLocalPools(owner)
    if pendingLocal and pendingLocal.owner == owner then clearPending() end
    local view = Gacha.localView
    if view and view.owner == owner then
        if not owner.localCenterPool and Gacha.LocalFree(owner.nId) then
            UE4.UUserSetting.SetInt(view.settingsKey, owner.nId)
        end
        Gacha.localView = nil
    end
    owner.localPage, owner.localRows, owner.localView = nil, nil, nil
    owner.localDailyReset = nil
    owner.bCheckInit = nil
end

local function showCenterPool(request, reply)
    local owner, target = request.owner, request.jump
    if not reply or reply.nLocalRequest ~= request.id or not me or not me:IsLogined()
        or me:Id() ~= request.uid or not recruitmentOpen() then return false end
    -- On stack resume the player may have manually selected another native tab.
    if target == owner.localCenterPool and not directPool(target) then return false end
    local view = localPages(reply)
    if not view or not view.pageOf[target] then return false end
    view.owner, owner.localView, Gacha.localView = owner, view, view
    owner:ShowLocalPage(view.pageOf[target], target)
    return owner.nId == target and owner.currentWidget and owner.currentWidget:GetDisplayId() == target
end

function Gacha.FinishLocalPools(reply)
    if not pendingLocal or (reply and reply.nLocalRequest and reply.nLocalRequest ~= pendingLocal.id) then return end
    local request = clearPending()
    local owner = request.owner
    if not IsValid(owner) then return end
    if owner.localCenterPool then
        if UI.GetUI("Gacha") ~= owner or not owner:IsOpen() then return end
        local ok, shown = pcall(showCenterPool, request, reply)
        if ok and shown then return end
        local active = UI.GetUI("Gacha")
        if active and active ~= owner then return end
        if active then UI.Close(owner) end
        -- UI.ShowTip also closes Connection, which may belong to another action.
        local tip = "本机招募目录暂不可用或该池未开放，请稍后再试。"
        if UI.bOpenConnection then UI.Open("MessageTip", tip) else UI.ShowTip(tip) end
        return
    end
    if me:Id() ~= request.uid then return end
    local view = reply and reply.nLocalRequest == request.id and localPages(reply) or nil
    if view then
        view.owner, owner.localView, Gacha.localView = owner, view, view
        local target = request.jump or UE4.UUserSetting.GetInt(view.settingsKey, 0)
        if not view.pageOf[target] then target = owner.nCacheID end
        owner:ShowLocalPage(view.pageOf[target] or 1, target)
    else
        owner:OnRspOpenTime()
    end
end

function Gacha.RequestLocalPools(owner, jump, options)
    clearPending()
    Gacha.CloseLocalPools(owner)
    if Gacha.BindOfflinePool(owner, jump, options) then
        owner.localCenterPool = jump
    elseif owner.localCenterPool and not jump then
        jump = owner.nId or owner.localCenterPool
    end
    localRequest = localRequest + 1
    local request = {owner=owner, id=localRequest, uid=me:Id(), jump=jump}
    pendingLocal = request
    request.timer = UE4.Timer.Add(0.8, function()
        if pendingLocal ~= request then return end
        request.timer = nil
        Gacha.FinishLocalPools()
    end)
    me:CallGS("Gacha_GetOpenTime", json.encode({nLocalGacha=1, nLocalRequest=request.id}))
end

function Gacha.ExpectLocalPick(cmd)
    if Gacha.LocalFree(cmd.nId) then
        cmd.nLocalGacha = 1
        cmd.nExpectedPick = Gacha.GetCfg(cmd.nId):GetPickUp() or 0
    end
end
