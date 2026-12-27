"""Produce only local plaintext client adaptations. Never read or emit asset packages."""
from pathlib import Path
here=Path(__file__).resolve().parent
rules={
'DLC/Rogue3D/Rogue3DLogic.lua':[
('    if bSeason then \n        Lineup = Formation.GetLineup(Formation.ROGUE_TEAM_INDEX)',
 '    if bSeason == false or bSeason == nil and Rogue3DLogic.CheckNormalMode() then\n        Lineup = Formation.GetLineup(Formation.ROGUE_TEAM_INDEX)'),
('function Rogue3DLogic.Req_CheckOpenAct(sFrom)', (here/'maze-periods.lua').read_text('utf-8-sig')+'\nfunction Rogue3DLogic.Req_CheckOpenAct(sFrom)'),
('s2c.Register("Rogue3D_CheckOpenAct", function(ret)',
 '''s2c.Register("Rogue3D_CheckOpenAct", function(ret)
    if ret.bFinishNormal then
        UI.CloseConnection()
        return UI.ShowTip("请先结束或重置普通迷宫对局，再切换赛季")
    end
    if ret.bOpen then Rogue3DLogic.ApplyOfflineWindow(ret.tbOfflineWindow) end'''),
('function Rogue3DLogic.Req_RecoverJourneySan()',
 '''function Rogue3DLogic.Req_RecoverJourneySan()
    local season = Rogue3DLogic.GetCurSeasonConfig()
    if Rogue3DLogic.nOfflineSeason and not (season and season.tbEnergyRecover and season.tbEnergyRecover[1]) then return end'''),
('    local cmd = {nTalentId = nTalentID}', '    local cmd = {nTalentId = nTalentID, nOfflineSeason = Rogue3DLogic.nOfflineSeason}'),
('        nTeamID = Formation.ROGUE_SEASON_TEAM_INDEX,',
 '        nTeamID = Formation.ROGUE_SEASON_TEAM_INDEX,\n        nOfflineSeason = Rogue3DLogic.nOfflineSeason,'),
('        tbMember = Rogue3DLogic.tbCacheSeasonSettlementData.tbMember',
 '        nOfflineSeason = Rogue3DLogic.nOfflineSeason,\n        tbMember = Rogue3DLogic.tbCacheSeasonSettlementData.tbMember'),
('    me:CallGS("Rogue3D_SeasonRoomSettlement", json.encode(cmd))\nend',
 '    cmd.nSeed = Rogue3DLogic.nSeed\n    me:CallGS("Rogue3D_SeasonRoomSettlement", json.encode(cmd))\nend'),
('    if not Rogue3DLogic.CheckNormalMode() then\n        me:CallGS("Rogue3D_SeasonRoomSettlement", json.encode(cmd))',
 '    cmd.nSeed = Rogue3DLogic.nSeed\n    if not Rogue3DLogic.CheckNormalMode() then\n        me:CallGS("Rogue3D_SeasonRoomSettlement", json.encode(cmd))'),
*[("s2c.Register('"+api+"', function(tbRet)\n    if tbRet.sErr then",
   "s2c.Register('"+api+"', function(tbRet)\n    if tbRet.sErr then\n        UI.CloseConnection()")
   for api in ('Rogue3D_EnterSeasonLevel','Rogue3D_EnterLevel')]],
'DLC/Rogue3D/Rogue3DSave.lua':[
    ('Rogue3DLogic.JsonEncode({tbData = tbSave, chaosWave = self.chaosWave}))\n\t\telseif gameType == 2',
     'Rogue3DLogic.JsonEncode({tbData = tbSave, chaosWave = self.chaosWave, nSeed = Rogue3DLogic.nSeed}))\n\t\telseif gameType == 2'),
    ('me:CallGS("Rogue3D_SaveSeasonFightData", Rogue3DLogic.JsonEncode({tbData = tbSave, chaosWave = self.chaosWave}))',
     'me:CallGS("Rogue3D_SaveSeasonFightData", Rogue3DLogic.JsonEncode({tbData = tbSave, chaosWave = self.chaosWave, nSeed = Rogue3DLogic.nSeed, nOfflineSeason = Rogue3DLogic.nOfflineSeason}))')],
'DLC/Rogue3D/Rogue3DScoreModel.lua':[
('    return not nId and Rogue3DScoreModel.tbScoreBattle or Rogue3DScoreModel.tbScoreBattle[nId]',
 '''    if not nId and Rogue3DScoreModel.tbOfflineScoreBattle then return Rogue3DScoreModel.tbOfflineScoreBattle end
    return not nId and Rogue3DScoreModel.tbScoreBattle or Rogue3DScoreModel.tbScoreBattle[nId]'''),
('function Rogue3DScoreModel.IsScoreLevelOpen(nScoreBattleId)',
 '''function Rogue3DScoreModel.IsScoreLevelOpen(nScoreBattleId)
    if Rogue3DScoreModel.tbOfflineScoreBattle and not Rogue3DScoreModel.tbOfflineScoreBattle[nScoreBattleId] then return false end''')],
'UMG/Rogue/umg_rogue.lua':[
('    if self.tbSeasonCfg and self.tbSeasonCfg.nType == Rogue3DLogic.SeasonType.LogicCode then\n        WidgetUtils.Visible(self.BtnMap)',
 '''    if self.tbSeasonCfg and self.tbSeasonCfg.nType == Rogue3DLogic.SeasonType.LogicCode
        and #self.tbSeasonCfg.tbPeriodsID == 2
        and Rogue3DLogic.tbJourneyPeriod[self.tbSeasonCfg.tbPeriodsID[1]]
        and Rogue3DLogic.tbJourneyPeriod[self.tbSeasonCfg.tbPeriodsID[2]]
        and Rogue3DLogic.tbJourneyPeriod[self.tbSeasonCfg.tbPeriodsID[1]].sMapResource ~= ""
        and Rogue3DLogic.tbJourneyPeriod[self.tbSeasonCfg.tbPeriodsID[2]].sMapResource ~= "" then
        WidgetUtils.Visible(self.BtnMap)'''),
('    WidgetUtils.Collapsed(self.BtnGacha)\nend\n\nfunction tbClass:UpdateBtnState()',
 '''    if self.tbSeasonCfg and #self.tbSeasonCfg.tbPoolList > 0 and #self.tbSeasonCfg.tbPoolTicket > 0 then
        WidgetUtils.Visible(self.BtnGacha)
    else
        WidgetUtils.Collapsed(self.BtnGacha)
    end
end

function tbClass:UpdateBtnState()''')],
'DLC/DreamCard/DreamCard.lua':[
('function DreamCard.SaveData4()', '''function DreamCard.SaveData4()
    if not GameInfo or GameInfo.LevelType ~= DreamCard.Level_Endless then return end'''),
('function DreamCard.CheckOpen()', (here/'dream-periods.lua').read_text('utf-8-sig')+'\nfunction DreamCard.CheckOpen()'),
('        UI.Open("LuckyMap", tbParam.tbID)',
 '''        if not offlineDreamPeriod(tbParam.tbOfflinePeriod) then return UI.ShowTip(Text("ui.TxtNotOpen")) end
        UI.Open("LuckyMap", tbParam.tbID)'''),
('s2c.Register("DreamCard_EnterLevel", function(tbParam)\n    UI.CloseConnection()',
 '''s2c.Register("DreamCard_EnterLevel", function(tbParam)
    UI.CloseConnection()
    if not tbParam or not tbParam.nSeed or tbParam.sErr then
        return UI.ShowTip(Text(tbParam and tbParam.sErr or "error.BadParam"))
    end'''),
('s2c.Register("DreamCard_LevelSettlement", function(tbParam)\n    UI.CloseConnection()',
 '''s2c.Register("DreamCard_LevelSettlement", function(tbParam)
    UI.CloseConnection()
    if tbParam and tbParam.sErr then return UI.ShowTip(Text(tbParam.sErr)) end'''),
('        table.insert(tb, {id = id, data = data})\n        if #tb >= 5',
 '        table.insert(tb, dreamBoardRow(id, data))\n        if #tb >= 5'),
('        table.insert(DreamCard.tbRecordData, {id = id, data = data})',
 '        table.insert(DreamCard.tbRecordData, dreamBoardRow(id, data))'),
('            table.insert(tb, {id = id, data = data})\n            if #tb >= 20',
 '            table.insert(tb, dreamBoardRow(id, data))\n            if #tb >= 20'),
('s2c.Register(\'DreamCard_UpdateData\',function()',
 '''s2c.Register('DreamCard_UpdateData',function(tbParam)
    if tbParam and tbParam.sErr then
        DreamCard.tbRecordData, DreamCard.FunUpdateDataComplete = nil, nil
        UI.CloseConnection()
        return UI.ShowTip(Text(tbParam.sErr))
    end'''),
('    me:CallGS("DreamCard_CleanData")',
 '''    if DreamCard.nOfflinePeriod then
        me:CallGS("DreamCard_CleanData", json.encode({nOfflinePeriod = DreamCard.nOfflinePeriod, nOfflineSeed = DreamCard.nSeed}))
    else
        me:CallGS("DreamCard_CleanData")
    end''')],
'DLC/VirCapture/VirCapture.lua':[
('function VirCapture:MergeItems(tbAwardList)\n    if type(tbAwardList) ~= "table" or #tbAwardList == 0 then return end',
 'function VirCapture:MergeItems(tbAwardList)\n    if type(tbAwardList) ~= "table" or #tbAwardList == 0 then return {} end'),
('    if #tbAllList > 0 then\n        return tbAllList\n    end\nend\n\n--获得当前进入的地图id',
 '    return tbAllList\nend\n\n--获得当前进入的地图id'),
('        VirCapture:CheckForOpenUI(tbGetConfig)',
 '''        local trial = tbParam.tbTrial
        local trialCfg = trial and VirCaptureConfig:GetTrialTimeConfig(trial.nId)
        if trialCfg and trial.nStartTime and trial.nEndTime then
            trialCfg.nStartTime, trialCfg.nEndTime = trial.nStartTime, trial.nEndTime
            trialCfg.nAwardTime = math.max(trialCfg.nAwardTime or 0, trial.nEndTime)
        end
        VirCapture:CheckForOpenUI(tbGetConfig)'''),
('    var.nSeed = tbParam.nSeed\n    Launch.Response(VirCapture.REQ_ENTER_LEVEL)',
 '    var.nSeed = tbParam.nSeed\n    var.positionSerial = 0\n    Launch.Response(VirCapture.REQ_ENTER_LEVEL)'),
('function VirCapture:SavePos(nPosX, nPosY, nPosZ, nToward)',
 'function VirCapture:SavePos(nPosX, nPosY, nPosZ, nToward)\n    var.positionSerial = (var.positionSerial or 0) + 1'),
('        nPosX = nPosX,','        nSerial = var.positionSerial,\n        nPosX = nPosX,')],
'Challenge/Tower/ClimbTower.lua':[
('local data = {nID = nlevelid, nArea = nArea, nStar = nStar}',
 'local data = {nID = nlevelid, nArea = nArea, nStar = nStar, nSeed = TowerLevel and TowerLevel.nSeed}')],
'Challenge/BossPvp/BossPvp.lua':[
('s2c.Register("BossPvpLogic_LevelSettlement", function(tbParam)',
 '''s2c.Register("BossPvpLogic_LevelSettlement", function(tbParam)
    if tbParam and tbParam.sErr then
        UI.CloseConnection()
        return UI.ShowTip(Text(tbParam.sErr))
    end'''),
('        BossPvpLogic.NowOpenID = tbParam.nID',
 '''        BossPvpLogic.NowOpenID = tbParam.nID
        local period, extra = BossPvpLogic.GetTimeCfg(), tbParam.tbOfflineBoss
        local source = extra and BossPvpLogic.tbTimeCfg[extra.nSource]
        if period and source and source.tbBuffID[extra.nId] and BossPvpLogic.GetBossLevelCfg(extra.nId) then
            local exists = false
            for _, id in ipairs(period.tbBossID) do
                if id == extra.nId then exists = true; break end
            end
            if not exists then
                table.insert(period.tbBossID, extra.nId)
                period.tbBuffID[extra.nId] = source.tbBuffID[extra.nId]
            end
        end'''),
('    BossPvpLogic.nSeed = tbRet.nSeed',
 '''    if not tbRet or tbRet.sErr or not tbRet.nSeed then
        BossPvpLogic.nSeed = nil
        UI.CloseConnection()
        return UI.ShowTip(Text(tbRet and tbRet.sErr or "error.BadParam"))
    end
    BossPvpLogic.nSeed = tbRet.nSeed''')]
}
FILES=tuple(rules)
def compose(path,text):
    text=text.replace('\r\n','\n')
    for old,new in rules[path]:
        if text.count(old) != 1:
            raise ValueError((path,old))
        text=text.replace(old,new)
    return text
