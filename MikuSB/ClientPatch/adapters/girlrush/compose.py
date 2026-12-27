"""Native GirlRush calendar for the one DLC that owns the referenced activity."""
FILES = ("GirlRush/GirlRush.lua", "GirlRush/GirlRushConfig.lua", "DLC/DLCFunc/DlcFuncGirlrush.lua")


def once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"Expected one anchor: {old[:80]}")
    return text.replace(old, new, 1)


_PERIOD = """-- Use the same selected-DLC time view as the history menu. The original
-- dates and per-level unlock conditions stay on their source records.
local cachedPeriod, cachedActivity, cachedView
function GirlRush.GetOfflineSeason()
    local period = me and DLC_Logic and DLC_Logic.GetCurConf and DLC_Logic.GetCurConf()
    if not (period and period.tbOfflineGroups) then return end
    local source = GirlRushConfig.tbRushList[period.tbDlcFuncConfId.Girlrush]
    if not source then return end
    if cachedPeriod == period and cachedActivity == source then return cachedView end
    local levels = {}
    for _, group in ipairs(source.tbLevelList) do
        for _, id in ipairs(group) do levels[id] = true end
    end
    cachedPeriod, cachedActivity = period, source
    cachedView = setmetatable({
        nStartTime = period.nStartTime, nEndTime = period.nEndTime, tbOfflineLevels = levels,
    }, {__index = source})
    return cachedView
end

"""


def compose(name, text):
    if name == FILES[0]:
        anchor = "function GirlRush.GetCurrentOpenCfg()\n"
        text = once(text, anchor, _PERIOD + anchor + """    local active = GirlRush.GetOfflineSeason()
    if active then
        if Condition.Check(active.tbCondition) then return active end
        return
    end
""")
        anchor = "    return GirlRushConfig.tbRushList[nSeasonID]"
        return once(text, anchor, """    local active = GirlRush.GetOfflineSeason()
    if active and active.nId == nSeasonID then return active end
""" + anchor)
    if name == FILES[1]:
        anchor = "    IsInTime = function(self)\n"
        return once(text, anchor, anchor + """        local active = GirlRush and GirlRush.GetOfflineSeason and GirlRush.GetOfflineSeason()
        if active and active.tbOfflineLevels[self.nId] then return true end
""")
    if name == FILES[2]:
        anchor = "    return FunctionRouter.IsOpenById(FunctionType.GirlRush)"
        return once(text, anchor, """    local ok, msg = FunctionRouter.IsOpenById(FunctionType.GirlRush)
    if not ok then return ok, msg end
    local active = GirlRush.GetOfflineSeason()
    if active then return Condition.Check(active.tbCondition) end
    return true""")
    raise ValueError(name)
