"""Overlay only the two native SeasonBoss scripts. No table or shared DLC edits."""
from pathlib import Path

HERE = Path(__file__).resolve().parent
LOGIC = "Challenge/SeasonBoss/SeasonBoss.lua"
MAIN = "UMG/DungeonsSeasonBoss/umg_dungeonsseasonboss_main.lua"
FILES = (LOGIC, MAIN)


def compose(path, text):
    def put(mark, replacement):
        nonlocal text
        if text.count(mark) != 1:
            raise ValueError(f"{path}: missing or ambiguous anchor {mark!r}")
        text = text.replace(mark, replacement, 1)

    def after(mark, body):
        put(mark, mark + "\n" + body)

    active = "    local active = SeasonBossLogic.LocalSeason()"
    if path == LOGIC:
        if "function SeasonBossLogic.LocalSeason()" in text:
            raise ValueError(f"already overlaid {path}")
        mark = "function SeasonBossLogic.CheckOpen(ForceEnter)"
        body = (HERE / "season_history.lua").read_text(encoding="utf-8")
        put(mark, body + "\n" + mark + "\n    SeasonBossLogic.LeaveLocalSeason()")
        after('s2c.Register("SeasonBoss_CheckOpen", function(tbData)',
              '    if receiveLocal(tbData) then return end')
        after("function SeasonBossLogic.GetAttributeValue(SubId)", active + """
    if active then
        if SubId == SeasonBossLogic.ActID then return active.act end
        if SubId == SeasonBossLogic.TermID then return active.term end
    end""")
        put("return SeasonBossLogic.tbTimeCfg[nCurActID]", "return SeasonBossLogic.GetTimeCfg(nCurActID)")
        after("function SeasonBossLogic.GetTimeCfg(nActID)", active +
              "\n    if active and active.act == nActID then return active.periods end")
        after("function SeasonBossLogic.GetLevelConf(nLevelID)", active +
              "\n    if active and active.levels[nLevelID] then return active.levels[nLevelID] end")
        after("function SeasonBossLogic.GetUnlockMaxLevelIndex(nZoneID)", active + """
    if active then
        local zone = active.periods[active.term][nZoneID]
        local base = 0
        if active.act == 11 and active.term == 2 then
            local packed = SeasonBossLogic.GetAttributeValue(SeasonBossLogic.LevelIndex)
            base = nZoneID == 1 and math.floor(packed / 100) or packed % 100
        end
        if zone then
            for i = 5, base+1, -1 do
                if SeasonBossLogic.GetLevelPassTimes(zone.tbLevelList[i]) > 0 then return i end
            end
        end
        return base
    end""")
        after("function SeasonBossLogic.GetHistoryMaxLevelIndex(nHistoryZoneDiff)", active +
              "\n    if active and (active.act ~= 11 or active.term ~= 2) then return 0 end")
        for api, param in (("EnterLevel", "cmd"), ("LevelFail", "cmd"), ("Record", "tb"), ("GetReward", "data")):
            line = f'    me:CallGS("SeasonBoss_{api}", json.encode({param}))'
            put(line, f"    tagSeason({param})\n" + line)
        line = '    Reconnect.Send_SettleInfo("SeasonBoss_LevelSettlement", cmd)'
        put(line, "    tagSeason(cmd)\n" + line)
        after('function SeasonBossLogic.GetReward(tbTaskID)', active +
              '\n    if active and active.practice then return UI.ShowTip(practiceTip) end')
        after("s2c.Register('SeasonBoss_GetReward',function(tbParam)\n    UI.CloseConnection()",
              "    if tbParam.err then return UI.ShowTip(Text(tbParam.err)) end")
    elif path == MAIN:
        put("\n\tSeasonBossLogic.CheckOpen()\n", "\n" + active +
            "\n    if not active then SeasonBossLogic.CheckOpen() end\n")
        put("self.nCurActID = self.nCurActID or nActID or nDisPlayActID",
            "self.nCurActID = active and active.act or self.nCurActID or nActID or nDisPlayActID")
        put("self.nCurTerm  = self.nCurTerm or nDisPlayActIDTermID",
            "self.nCurTerm  = active and active.term or self.nCurTerm or nDisPlayActIDTermID")
        put("if self.bShowMain ~= false then ", "if self.bShowMain ~= false then\n            SeasonBossLogic.LeaveLocalSeason()")
        put("local fun = function(nLevelID,curLevel)",
            "if not SeasonBossLogic.LocalLevelReady(self.curLevel) then return end\n            local fun = function(nLevelID,curLevel)")
        after("function tbClass:UpdateLoopTime()", active + """
    if active then
        WidgetUtils.SelfHitTestInvisible(self.TimeBox)
        WidgetUtils.SelfHitTestInvisible(self.TxtDay)
        WidgetUtils.Collapsed(self.TxtTime)
        local term = active.term == 1 and '上半期' or '下半期'
        self.TxtDay:SetText(term .. (active.practice and '演练 · 无当期奖励' or ' · 本机挑战'))
        return
    end""")
        after("function  tbClass:ShowAwardUI(bOpen)", active + """
    if active then
        WidgetUtils.SetCollapsedOrSelfHitTestInvisible(self.New, SeasonBossLogic.CheckGetAward())
        if bOpen then SeasonBossLogic.ShowLocalRewards(active) end
        return
    end""")
    else:
        raise ValueError(path)
    return text


if __name__ == "__main__":
    root = Path(r"D:\Snow\Tools\Current_PAK_Extract\Game\Content\Script")
    for name in FILES:
        result = compose(name, (root / name).read_text(encoding="utf-8-sig"))
        output = HERE / "generated" / name
        output.parent.mkdir(parents=True, exist_ok=True)
        output.write_text(result, encoding="utf-8", newline="\n")
        print(name, len(result))
