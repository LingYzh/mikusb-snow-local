-- Keep the native activity, score and Journey checks in agreement after a
-- local period selection. Only these registered rows are changed.
function Rogue3DLogic.ApplyOfflineWindow(window)
    if not window then return end
    local act = Rogue3DLogic.tbTimeList[window.nActId]
    local season = Rogue3DLogic.GetSeasonConfig(window.nSeasonId)
    if not act or not season or not window.nEndTime then return end
    act.nEndTime = math.max(act.nEndTime, window.nEndTime)
    for _, cfg in pairs(Rogue3DLogic.tbSeason) do
        cfg.nOfflineOriginalEnd = cfg.nOfflineOriginalEnd or cfg.nEndTime
        cfg.nEndTime = cfg == season and math.max(cfg.nOfflineOriginalEnd, window.nEndTime) or cfg.nOfflineOriginalEnd
    end
    for id, row in pairs(Rogue3DLogic.tbJourneyPeriod) do
        row.nOfflineOriginalEnd = row.nOfflineOriginalEnd or row.nEndTime
        row.nEndTime = row.nOfflineOriginalEnd
        if row.sMapResource ~= "" and Contains(season.tbPeriodsID, id) then
            row.nEndTime = math.max(row.nEndTime, window.nEndTime)
        end
    end
    local challenge = Rogue3DLogic.tbGameMode and Rogue3DLogic.tbGameMode[3]
    if challenge then
        if challenge.bOfflineWasOpen == nil then challenge.bOfflineWasOpen = challenge.bIsOpen end
        challenge.bIsOpen = challenge.bOfflineWasOpen and season.nType == Rogue3DLogic.SeasonType.ScoreModel
            and #season.tbScoreBattle > 0
    end
    if Rogue3DScoreModel then
        local score = {}
        for id, row in pairs(Rogue3DScoreModel.tbScoreBattle or {}) do
            row.nOfflineOriginalEnd = row.nOfflineOriginalEnd or row.nCloseTime
            row.nCloseTime = row.nOfflineOriginalEnd
            if Contains(season.tbScoreBattle, id) then
                row.nCloseTime = math.max(row.nCloseTime, window.nEndTime)
                score[id] = row
            end
        end
        Rogue3DScoreModel.tbOfflineScoreBattle = score
    end
    if Rogue3DLogic.nOfflineSeason ~= window.nSeasonId then
        Rogue3DLogic.tbCacheSeasonSettlementData = nil
        Rogue3DLogic.nOfflineSeason = window.nSeasonId
    end
end

function Rogue3DLogic.OpenOfflinePeriods()
    if not (NativeSoloMenu and NativeSoloMenu.Choose) then return UI.ShowTip(Text("ui.TxtNotOpen")) end
    if not FunctionRouter.IsOpenById(FunctionType.Rogue3d) then return UI.ShowTip(Text("tip.not_open")) end
    local rows = {}
    for id, cfg in pairs(Rogue3DLogic.tbSeason or {}) do
        if cfg.nStartTime <= GetTime() then
            local kind = cfg.nType == 1 and "赛季奖池" or cfg.nType == 2 and (#cfg.tbPeriodsID == 2 and "思维译码" or "迷宫与理智") or "积分挑战"
            local active = id == Rogue3DLogic.GetSeasonId() and " · 当前" or ""
            table.insert(rows, {id = id, label = string.format("第 %d 期 · %s%s", id, kind, active)})
        end
    end
    if #rows == 0 then return UI.ShowTip(Text("ui.TxtNotOpen")) end
    table.sort(rows, function(a,b) return a.id < b.id end)
    table.insert(rows, {id = 0, label = "恢复默认期次"})
    return NativeSoloMenu.Choose("悖论迷宫", rows, function(_, row)
        if not row then return end
        Rogue3DLogic.sReq_CheckOpenActFrom = "OfflinePeriods"
        UI.ShowConnection()
        me:CallGS("Rogue3D_CheckOpenAct", json.encode({nOfflineSeason = row.id}))
    end, DLC_Logic and DLC_Logic.OpenOfflineHistory)
end
