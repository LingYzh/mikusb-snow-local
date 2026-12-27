"""Scope the native SevenDays calendar to the DLC already selected by the local server."""
FILES = ("Launch/FunTimed/FunTimed.lua", "DLC/DLCFunc/DlcFuncSevendays.lua")


def once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"Expected one anchor, found {text.count(old)}: {old[:80]}")
    return text.replace(old, new, 1)


_TIMES = """-- DLC12 (= 23), 24 and 26 hardcode these session IDs in their main widgets.
-- Later widgets read Sevendays from the DLC configuration.
local legacySessions = {[23] = 1, [24] = 2, [26] = 3}
local function offlineSession()
    local current = me and DLC_Logic and DLC_Logic.GetCurConf and DLC_Logic.GetCurConf()
    if current and current.tbOfflineGroups then
        return current.tbDlcFuncConfId.Sevendays or legacySessions[current.nId], current
    end
end

function FunTimed.GetOfflineSession()
    local id = offlineSession()
    if id then return FunTimed.GetSession(id) end
end

"""


def compose(name, text):
    if name == FILES[0]:
        anchor = "FunTimed = FunTimed or {}\n"
        text = once(text, anchor, anchor + "\n" + _TIMES)
        for field in ("tbTimeLimit", "tbOpenTime"):
            for index, local_name, key in ((1, "nStarTime", "nStartTime"), (2, "nEndTime", "nEndTime")):
                anchor = f"        local {local_name} = self.{field}[{index}]"
                text = once(text, anchor, f"""        local id, period = offlineSession()
        if id and id == self.nSession then return period.{key} end
{anchor}""")
        return text
    if name == FILES[1]:
        anchor = "    if not tbSessionConf then return false, '' end"
        return once(text, anchor, anchor + """
    if tbSessionConf == FunTimed.GetOfflineSession() then return tbSessionConf:CheckOpen() end""")
    raise ValueError(name)
