"""Compose only UTF-8 Lua sources. The source tree remains read-only."""
from pathlib import Path
import sys

HERE = Path(__file__).resolve().parent

def once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"Expected one source anchor: {old[:100]!r}, found {text.count(old)}")
    return text.replace(old, new, 1)

def compose(path, text):
    if path == 'DLC/DLC_Logic.lua':
        text = once(text, '            tb.sDes = tbLine.Des', """            tb.sDes = tbLine.Des
            tb.sOfflineMonth = tostring(tbLine.StartTime or ''):match('20(%d%d%d%d)')""")
        red = "local tbSessionConf = FunTimed.GetSession(2)\n    if tbSessionConf and tbSessionConf:CheckOpen() then\n        if DLC_Logic.CheckFirst('dlc26sevendays')"
        text = once(text, red, red.replace('GetSession(2)', 'GetSession(3)'))
        anchor = 'function DLC_Logic.GetCurConf()'
        text = once(text, anchor, (HERE / 'history.lua').read_text('utf-8-sig') + '\n' + anchor)
        text = once(text, '        return DLC_Logic.tbActivityConf[id]', '        return offlinePeriod(DLC_Logic.tbActivityConf[id])')
        text = once(text, '    local uiCfg = UI.GetConfig(string.lower(conf.sMainUI))',
                    '    if not DLC_Logic.HasOfflineUI(conf.sMainUI) then return end\n    local uiCfg = UI.GetConfig(string.lower(conf.sMainUI))')
        text = once(text, 'function DLC_Logic.GetLimitMission()\n    local tb = {}',
                    'function DLC_Logic.GetLimitMission()\n    local list = DLC_Logic.OfflinePeriodic()\n    if list then return list end\n    local tb = {}')
        text = once(text, 'local tbActivityConf = Activity.GetFirstOpenActByClass("former_dlc")',
                    "local tbActivityConf = DLC_Logic.OfflineFormer(nChapterID, 'Story')\n        if tbActivityConf and tbActivityConf.tbCustomData.Preload then return tbActivityConf.tbCustomData.Preload end")
        text = once(text, '    return me:GetAttribute(DLC_Logic.nGID, DLC_Logic.OpFinish) == 1',
                    '    local conf = DLC_Logic.GetCurConf()\n    return conf and not DLC_Logic.CheckFirst(offlineOpKey(conf.nId))')
        text = once(text, '    me:SetAttribute(DLC_Logic.nGID, DLC_Logic.OpFinish, 1)',
                    '    local conf = DLC_Logic.GetCurConf()\n    if conf then DLC_Logic.SetFirstCheck(offlineOpKey(conf.nId), false) end')
        text = once(text, 'tbInfo.ID ~= 0 and IsInTime(tbConf.nEndTime, tbConf.nCloseEndTime)',
                    'tbInfo.ID ~= 0 and (tbConf.tbOfflineGroups ~= nil or IsInTime(tbConf.nEndTime, tbConf.nCloseEndTime))')
        text = once(text, 'function DLC_Logic.PlayPreview()\n',
                    'function DLC_Logic.PlayPreview()\n    if not DLC_Logic.CheckShowPreview() then return UI.ShowTip(Text("ui.TxtNotOpen")) end\n')
        text = once(text, '''        if not conf then return UI.ShowTip(Text("ui.TxtNotOpen")) end
        DLC_Logic.InitFuncObj()''', '''        if not conf or conf.nId ~= tbParam.nId then return UI.ShowTip(Text("ui.TxtNotOpen")) end
        if not Condition.Check(conf.tbCondition) or UI.bOpenNextDayMessage then return end
        local main = DLC_Logic.HasOfflineUI(conf.sMainUI)
        if main then DLC_Logic.InitFuncObj() end
        UI.Call2('Main', 'ShowBtnDlc')
        if not main or (type(tbParam.nRequested) == 'number' and tbParam.nRequested > 0) then
            return DLC_Logic.OpenOfflineContents(conf)
        end
        if conf.sOPUmg and conf.sOPUmg ~= '' and not DLC_Logic.HasOfflineUI(conf.sOPUmg) then
            conf.sOPUmg = ''
        end''')
        text = once(text, "s2c.Register('DLC_SyncTime', function(tbParam)\n", "s2c.Register('DLC_SyncTime', function(tbParam)\n    selectedSource = nil\n")
        text = once(text, '''function DLC_Logic.GetDLCRedState()
    local conf = DLC_Logic.GetCurConf()
    if not conf then return false end''', '''function DLC_Logic.GetDLCRedState()
    local conf = DLC_Logic.GetCurConf()
    if not conf or not DLC_Logic.HasOfflineUI(conf.sMainUI) then return false end''')
        text = once(text, '''function DLC_Logic.OnLogined()
    DLC_Logic.bFirstOpenDLC = true''', '''function DLC_Logic.OnLogined()
    selectedSource = nil
    rememberLegacyOp()
    DLC_Logic.bFirstOpenDLC = true''')
        text = once(text, '''    local nId = tbConf.nId
    LoadDirsScript({"UMG/DlcCommon", string.format("UMG/Dlc%d", nId)})''', '''    local nId = tbConf.nId
    -- The 23rd season ships in the original DLC12 widget directory.
    LoadDirsScript({"UMG/DlcCommon", string.format("UMG/Dlc%d", nId == 23 and 12 or nId)})''')
    elif path == 'Launch/Dlc/DLC_Chapter.lua':
        text = once(text, '''function DLC_Chapter.GetChapterCfg(nChapterID)
    return DLC_Chapter.tbChapter[nChapterID]''', '''function DLC_Chapter.GetChapterCfg(nChapterID)
    local row = DLC_Chapter.tbChapter[nChapterID]
    if DLC_Logic and DLC_Logic.OfflineChapter and me then return DLC_Logic.OfflineChapter(row) end
    return row''')
        text = once(text, '''function DLC_Chapter.GetCurConf()
    local nTime = GetTime()''', '''function DLC_Chapter.GetCurConf()
    local current = DLC_Logic.GetCurConf()
    if current and current.tbOfflineGroups then
        local chapter = DLC_Chapter.GetChapterCfg(DLC_Chapter.GetChapterID())
        if chapter and chapter.nDLCId == current.nId then return chapter end
        local links = current.tbDlcFuncConfId
        if current.nUnlockChapter == 0 and links.Story then return DLC_Chapter.GetChapterCfg(links.Story) end
        if links.Refresh then return DLC_Chapter.GetChapterCfg(links.Refresh) end
        for _, row in ipairs(DLC_Chapter.tbChapter) do
            if row.nDLCId == current.nId then return DLC_Chapter.GetChapterCfg(row.nID) end
        end
        return
    end
    local nTime = GetTime()''')
        text = once(text, '    UI.Open(sUIName, nChapterID)', '''    if not DLC_Logic.HasOfflineUI(sUIName) then return DLC_Logic.OpenOfflineLevels(nChapterID) end
    UI.Open(sUIName, nChapterID)''')
        text = once(text, 'nDlcId = tbDlcConf.nID', 'nDlcId = tbDlcConf.nId')
    elif path == 'Activity/FormerDlc.lua':
        text = once(text, 'local tbActivityConf = Activity.GetFirstOpenActByClass("former_dlc")',
                    "local tbActivityConf = DLC_Logic.OfflineFormer(nChapterId, 'Refresh')")
        text = once(text, '''    local tbTimeInfo = FormerDlc.GetTimeInfo(tbConfigId[1],sFuncName)''', '''    if tbActivityConf.sClass ~= 'former_dlc' or tbActivityConf.nHide ~= 0
        or not Activity.IsOpen(nActID) or not tbConfigId[1] then return DLC_Logic.FuncState.Lock, 'ui.TxtNotOpen' end
    local tbTimeInfo = FormerDlc.GetTimeInfo(tbConfigId[1],sFuncName)''')
        text = once(text, '    if sFuncName == "Refresh" then ', '    if sFuncName == "Refresh" or sFuncName == "Story" then ')
    elif path == 'Achievement/Achievement_DLC.lua':
        text = once(text, 'nPanelId > AchievementDLC.nMaxLoadId then', 'nPanelId > 0 then')
        text = once(text, '    return tbConfig;', '''    if DLC_Logic and DLC_Logic.OfflineMission and me then
        return DLC_Logic.OfflineMission(nil, nId) or tbConfig
    end
    return tbConfig;''')
        text = once(text, '    return AchievementDLC.tbGroupConfig[groupId]', '''    if DLC_Logic and DLC_Logic.OfflineMission and me then
        local rows = DLC_Logic.OfflineMission(groupId)
        if rows then return rows end
    end
    return AchievementDLC.tbGroupConfig[groupId]''')
        text = once(text, '''function AchievementDLC.GetGroupTime(groupId)
    return AchievementDLC.tbTiemConf[groupId]''', '''function AchievementDLC.GetGroupTime(groupId)
    if DLC_Logic and DLC_Logic.OfflineMissionTime and me then
        local first, last = DLC_Logic.OfflineMissionTime(groupId)
        if first then return {nGroupId = groupId, nStartTime = first, nEndTime = last} end
    end
    return AchievementDLC.tbTiemConf[groupId]''')
        text = once(text, '    local endTime = cfg.nEndTime', '''    local active = DLC_Logic and DLC_Logic.OfflineMission and me and DLC_Logic.OfflineMission(nil, cfg.nId)
    local fullEnd = active and active.nEndTime or cfg.nEndTime
    local endTime = fullEnd''')
        text = once(text, '    return endTime - now, cfg.nEndTime', '    return endTime - now, fullEnd')
    elif path == 'Activity/GachaTry.lua':
        text = once(text, 'function GachaTry.GetTimeConf(tbGroup)\n', '''function GachaTry.GetTimeConf(tbGroup)
    local rows = DLC_Logic and DLC_Logic.OfflineTrialActivities and me and DLC_Logic.OfflineTrialActivities(tbGroup)
    if rows then
        local first, last
        for _, row in ipairs(rows) do
            first = math.min(first or row.nStartTime, row.nStartTime)
            last = math.max(last or row.nEndTime, row.nEndTime)
        end
        return first, last
    end
''')
        text = once(text, '    local tbGroup = conf.tbTryID or {}', '''    if conf.tbOfflineGroups then
        if not FunctionRouter.IsOpenById(FunctionType.Activity) then return UI.ShowTip(Text('ui.TxtNotOpen')) end
        local ids = {}
        for _, act in ipairs(DLC_Logic.OfflineTrialActivities(conf.tbTryID)) do table.insert(ids, act.nId) end
        if #ids == 0 then return UI.ShowTip(Text('ui.TxtNotOpen')) end
        if not DLC_Logic.HasOfflineUI('Dlc1Try') then return DLC_Logic.OpenOfflineTrials(conf) end
        return UI.Open('Dlc1Try', ids[1], nil, 1, ids)
    end
    local tbGroup = conf.tbTryID or {}''')
    elif path == 'DLC/DLCFunc/DlcFuncTry.lua':
        text = once(text, '    local tbConf = obj:GetFuncConfigId()', '''    local tbConf = obj:GetFuncConfigId()
    local rows = DLC_Logic.OfflineTrialActivities(tbConf)
    if rows then return #rows > 0 and Activity.CheckAllCaseRed(rows) end''')
    elif path == 'Activity/JigsawPuzzle.lua':
        text = once(text, "    me:CallGS('JigsawPuzzle_GetPiece', json.encode({nId = nId, nStage = nStage, nNum = nNum, nActivityId = nActivityId}))", """    local nDrawn = 0
    for _, state in pairs(JigsawPuzzle.GetAllPieceState(nId)) do
        if state ~= JPPieceState.NoGot then nDrawn = nDrawn + 1 end
    end
    me:CallGS('JigsawPuzzle_GetPiece', json.encode({nId = nId, nStage = nStage, nNum = nNum, nActivityId = nActivityId, nDrawn = nDrawn}))""")
    elif path == 'Activity/NitaMonolopy.lua':
        text = once(text, 'function AwardCell:Recover(tbData)', '''-- JSON object keys can be strings even when all item IDs are numbers.
-- Normalize only the two ID-indexed ledgers. Ordinary arrays retain their shape.
local function offlineMagicItems(raw)
    local result = {}
    for key, value in pairs(raw or {}) do
        local id = tonumber(key)
        if id and NitaMonolopy.MagicItemConfigs[id] then result[id] = value end
    end
    return result
end

function AwardCell:Recover(tbData)''')
        text = once(text, '    self.AwardMagicItem = tbData.AwardMagicItem', '    self.AwardMagicItem = tbData.AwardMagicItem and offlineMagicItems(tbData.AwardMagicItem)')
        text = once(text, '        self.MagicItems = tbData.MagicItems', '        self.MagicItems = offlineMagicItems(tbData and tbData.MagicItems)')
        text = once(text, 'local function attachDumpGame(tbGame)', '''local function attachDumpGame(tbGame)
    tbGame.nOfflineRound = me:GetAttribute(NitaMonolopy.GID, NitaMonolopy.SID.SumRound)''')
        text = once(text, '            nUniqueNum = nCurUniqueNum', '''            nRound = tbGame.nOfflineRound,
            nUniqueNum = nCurUniqueNum''')
    elif path == 'UMG/NitaMonopoly/umg_nitamonolopy_settlement.lua':
        text = once(text, '            nMoney = tbGame.CurMoney,', '''            nRound = tbGame.nOfflineRound,
            nMoney = tbGame.CurMoney,''')
    else:
        raise ValueError(path)
    return text

FILES = (
    'DLC/DLC_Logic.lua', 'Launch/Dlc/DLC_Chapter.lua', 'Activity/FormerDlc.lua',
    'Achievement/Achievement_DLC.lua', 'Activity/JigsawPuzzle.lua',
    'Activity/GachaTry.lua', 'DLC/DLCFunc/DlcFuncTry.lua',
    'Activity/NitaMonolopy.lua', 'UMG/NitaMonopoly/umg_nitamonolopy_settlement.lua',
)
def compose_tree(source, destination):
    if source.resolve() == destination.resolve():
        raise ValueError('Please specify a separate plaintext staging directory')
    outputs = {name: compose(name, (source/name).read_text('utf-8-sig')) for name in FILES}
    for name, body in outputs.items():
        path = destination/name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(body, encoding='utf-8', newline='\n')
    print(f'Composed {len(outputs)} Lua files')

if __name__ == '__main__':
    compose_tree(*(Path(p) for p in sys.argv[1:]))
