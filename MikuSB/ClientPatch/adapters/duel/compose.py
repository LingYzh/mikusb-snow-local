"""Selected DLC35 DonoDuel dates. Preserve the native card, quest and arena conditions."""
FILES = ('DLC/DonoDuel/DonoDuelConfig.lua','DLC/DonoDuel/DonoDuelArena.lua','DLC/DLCFunc/DlcFuncDonoduel.lua')


def once(text, old, new):
    if text.count(old)!=1: raise ValueError(old)
    return text.replace(old,new,1)


_VIEW="""local selectedPeriod, selectedSeason, seasonView
function DonoDuelConfig:GetOfflineSeason()
    local period = me and DLC_Logic and DLC_Logic.GetCurConf and DLC_Logic.GetCurConf()
    if not (period and period.tbOfflineGroups) then return end
    local id = period.tbDlcFuncConfId.Donoduel
    if not id or DonoDuel:GetActId() ~= id then return end
    local source = self.tbSeasonList[id]
    if not source then return end
    if selectedPeriod == period and selectedSeason == source then return seasonView end
    selectedPeriod, selectedSeason = period, source
    seasonView = {}
    for k, v in pairs(source) do seasonView[k] = v end
    seasonView.nOpenTime, seasonView.nCloseTime = period.nStartTime, period.nEndTime
    return seasonView
end

"""


_ARENA="""-- These rows have no explicit season ID. Restrict retiming to the original
-- calendar of the selected season. The UMG lists copy rows using pairs().
local cachedSeason, cachedRows, cachedTypes, cachedLevels
local function offlineArena()
    local season = DonoDuelConfig:GetOfflineSeason()
    if not season then return end
    local rows = DonoDuelArena.tbArenaTypeList
    if cachedSeason == season and cachedRows == rows then return cachedTypes, cachedLevels end
    local source = DonoDuelConfig:GetSeasonConfig(season.nSeasonId)
    cachedSeason, cachedRows, cachedTypes, cachedLevels = season, rows, {}, {}
    for kind, list in pairs(rows) do
        cachedTypes[kind] = {}
        for _, row in ipairs(list) do
            local view = row
            if row.nOpenTime >= source.nOpenTime and row.nCloseTime <= source.nCloseTime then
                view = {}
                for k, v in pairs(row) do view[k] = v end
                view.nOpenTime, view.nCloseTime = season.nOpenTime, season.nCloseTime
            end
            table.insert(cachedTypes[kind], view)
            cachedLevels[row.nLevelId] = view
        end
    end
    return cachedTypes, cachedLevels
end

"""


def compose(name,text):
    if name==FILES[0]:
        anchor='function DonoDuelConfig:GetCurSeasonConfig()\n'
        text=once(text,anchor,_VIEW+anchor+"""    local selected = self:GetOfflineSeason()
    if selected then return selected end
""")
        anchor='    if not IsInTime(tbFunctionConfig.nOpenTime, tbFunctionConfig.nCloseTime) then'
        text=once(text,anchor,"""    local selected = self:GetOfflineSeason()
    local active = selected and selected.nSeasonId == tbFunctionConfig.nSeasonId
        and Contains(selected.tbEnableFunction, nFunctionId)
    if not active and not IsInTime(tbFunctionConfig.nOpenTime, tbFunctionConfig.nCloseTime) then""")
        return text
    if name==FILES[1]:
        anchor='function DonoDuelArena:GetArenaBattleConfig(nLevelId)\n'
        text=once(text,anchor,_ARENA+anchor)
        text=once(text,'    return DonoDuelArena.tbArenaBattle[nLevelId]',"""    local _, levels = offlineArena()
    return (levels or DonoDuelArena.tbArenaBattle)[nLevelId]""")
        return once(text,'    return DonoDuelArena.tbArenaTypeList[nType]',"""    local types = offlineArena()
    return (types or DonoDuelArena.tbArenaTypeList)[nType]""")
    if name==FILES[2]:
        anchor='    local tbConf = DonoDuelConfig:GetSeasonConfig(obj:GetFuncConfigId())'
        return once(text,anchor,'    local tbConf = DonoDuelConfig:GetOfflineSeason() or DonoDuelConfig:GetSeasonConfig(obj:GetFuncConfigId())')
    raise ValueError(name)
