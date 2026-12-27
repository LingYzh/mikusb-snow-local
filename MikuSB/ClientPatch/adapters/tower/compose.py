"""Selected-season date views for the DLC33 tower. Permanent towers are independent."""
FILES=("DLC/ClimbTower/ClimbTower.lua", "DLC/DLCFunc/DlcFuncClimbTower.lua",
       "UMG/ClimbTower/umg_climbtower.lua", "UMG/ClimbTower/umg_climbtower_reward.lua")


def replace(text, old, new, count=1):
    if text.count(old)!=count:
        raise ValueError(f"Expected {count} anchors, found {text.count(old)}: {old}")
    return text.replace(old,new)


_VIEW="""local cachedPeriod, cachedSeason, cachedView
function ClimbTower.GetSeasonView(id)
    local source = ClimbTower.tbSeason[id]
    local period = source and me and DLC_Logic and DLC_Logic.GetCurConf and DLC_Logic.GetCurConf()
    if not period or not period.tbOfflineGroups or period.tbDlcFuncConfId.ClimbTower ~= id
        or me:GetAttribute(ClimbTower.GroupId, ClimbTower.ActId) ~= id then return source end
    if cachedPeriod == period and cachedSeason == source then return cachedView end
    local battles = {}
    for _, battle in ipairs(source.tbBattles) do battles[battle] = true end
    cachedPeriod, cachedSeason = period, source
    cachedView = setmetatable({
        nOpenTime = period.nStartTime, nCloseTime = period.nEndTime, tbOfflineBattles = battles,
    }, {__index = source})
    return cachedView
end

local function battleInTime(row)
    local season = ClimbTower.GetSeasonView(me:GetAttribute(ClimbTower.GroupId, ClimbTower.ActId))
    if season and season.tbOfflineBattles then return season.tbOfflineBattles[row.nId] == true end
    return IsInTime(row.nOpenTime, row.nCloseTime)
end

"""


def compose(name,text):
    if name==FILES[0]:
        anchor='function ClimbTower.CheckInSeason()'
        text=replace(text,anchor,_VIEW+anchor)
        text=replace(text,'local tbSeason = ClimbTower.tbSeason[nActId]','local tbSeason = ClimbTower.GetSeasonView(nActId)')
        return replace(text,'IsInTime(tbConf.nOpenTime, tbConf.nCloseTime)','battleInTime(tbConf)',6)
    if name==FILES[1]:
        return replace(text,'ClimbTower.tbSeason[obj:GetFuncConfigId()]','ClimbTower.GetSeasonView(obj:GetFuncConfigId())',2)
    if name in FILES[2:]:
        return replace(text,'ClimbTower.tbSeason[me:GetAttribute(ClimbTower.GroupId, ClimbTower.ActId)]',
                       'ClimbTower.GetSeasonView(me:GetAttribute(ClimbTower.GroupId, ClimbTower.ActId))')
    raise ValueError(name)
