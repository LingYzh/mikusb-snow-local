-- Original LuckyMap has three challenge slots and one endless slot. The
-- authoritative response also syncs 152/0 and the active 62/* board.
local function offlineDreamPeriod(info)
    if not info then return true end
    local periods = DreamCardConf.tbChallTimeConf
    local selected = periods[info.nId]
    local endless = DreamCardConf.tbEndlessLevelConf[info.nEndless]
    if not (selected and endless and info.nStartTime and info.nEndTime) then return false end
    for _, id in ipairs(selected.tbLevelID) do
        if not DreamCardConf.GetLevelConf(id, DreamCard.Level_challenge, 1) then return false end
    end
    local function setWindow(cfg, active)
        if active then
            cfg.nStartTime, cfg.nEndTime = info.nStartTime, info.nEndTime
        else
            cfg.nEndTime = cfg.nStartTime
        end
    end
    for id, group in pairs(periods) do
        setWindow(group, id == info.nId)
        for _, level in ipairs(group.tbLevelID) do
            for _, cfg in pairs(DreamCardConf.tbChallLevelConf[level] or {}) do
                setWindow(cfg, id == info.nId)
            end
        end
    end
    for id, cfg in pairs(DreamCardConf.tbEndlessLevelConf) do
        setWindow(cfg, id == info.nEndless)
    end
    DreamCard.nOfflinePeriod = info.nId
    return true
end

function DreamCard.OpenOfflinePeriods()
    if not (NativeSoloMenu and NativeSoloMenu.Choose) then return UI.ShowTip(Text("ui.TxtNotOpen")) end
    if not FunctionRouter.IsOpenById(FunctionType.DreamCard) then return UI.ShowTip(Text("ui.TxtNotOpen")) end
    local rows = {}
    for id, group in pairs(DreamCardConf.tbChallTimeConf or {}) do
        if group.nStartTime <= GetTime() and #group.tbLevelID == 3 then
            local active = me:GetAttribute(DreamCard.LevelGID, 0) == id and " · 当前" or ""
            table.insert(rows, {id = id, label = string.format("第 %d 期 · 挑战和无尽%s", id, active)})
        end
    end
    if #rows == 0 then return UI.ShowTip(Text("ui.TxtNotOpen")) end
    table.sort(rows, function(a,b) return a.id < b.id end)
    table.insert(rows, {id = 0, label = "恢复默认期次"})
    return NativeSoloMenu.Choose("纷愿绮梦", rows, function(_, row)
        if not row then return end
        UI.ShowConnection()
        me:CallGS("DreamCard_CheckOpen", json.encode({nOfflinePeriod = row.id}))
    end, DLC_Logic and DLC_Logic.OpenOfflineHistory)
end

local function dreamBoardRow(id, data)
    local row = {id = id, data = data}
    if DreamCard.nOfflinePeriod then
        row.nOfflinePeriod = DreamCard.nOfflinePeriod
        row.nOfflineSeed = DreamCard.nSeed
    end
    return row
end
