"""Stage the six local adapters from user-supplied, readable client scripts.

--review writes the modified Lua for local replay outside the PAK tree.
By default write_script uses the same build path as the existing activity package.
"""
import argparse
import hashlib
import json
from pathlib import Path

here = Path(__file__).resolve().parent


def once(body, old, new):
    if body.count(old) != 1:
        raise ValueError(f"Expected one source anchor: {old!r}")
    return body.replace(old, new)

def insert(body, name):
    return (here / "adapters" / name).read_text(encoding="utf-8-sig").strip() + "\n\n" + body

def online(s):
    s = once(s, "s2c.Register('OnlineActivity_Request', function(...)  end)",
             insert("", "online.inc.lua").rstrip())
    s = once(s, "    Online.DoLoginClean()\n", "    Online.DoLoginClean()\n    Online.RequestLocalPractice()\n")
    s = once(s, "    local nOldId = Online.GetOnlineId()\n    UE4.UAccount.ClearOthers(1);",
             "    local oldRoom = Online.GetRoomUnique()\n    local nOldId = Online.GetOnlineId()\n    UE4.UAccount.ClearOthers(1);")
    s = once(s, "\nend\n\nfunction Online.DoEevent6(", "\n    afterLocalExit(oldRoom)\nend\n\nfunction Online.DoEevent6(")
    s = once(s, "    if nErrCode > 0 then\n        local bShowError = true",
             "    if nErrCode > 0 then\n        if nState == 4 then localExit = nil end\n        local bShowError = true")
    return s

def boss(s):
    s = once(s, "function WorldBossLogic.GetOpenCfg()", insert("function WorldBossLogic.GetOpenCfg()", "boss.inc.lua"))
    s = once(s, "    if tb then\n        return tb[var.nActID]",
             """    if tb then
        local offer, cfg = var.localBoss, tb[var.nActID]
        if offer and cfg and offer.nID == var.nID and offer.nActID == var.nActID
            and offer.nLevelID == var.nLevelID and Launch.GetType() == LaunchType.WORLD_BOSS then
            return setmetatable({nEndTime = offer.nEndTime}, {__index = cfg})
        end
        return tb[var.nActID]""")
    s = once(s, "s2c.Register('WorldBossLogic_CheckOpen', function(tbParam)\n",
             """s2c.Register('WorldBossLogic_CheckOpen', function(tbParam)
    if tbParam and tbParam.tbLocalBoss then return localBossPrompt(tbParam.tbLocalBoss) end
    var.localBoss = nil
""")
    s = once(s, '    CallGSWithDependParam("WorldBossLogic_EnterLevel", cmd, {gloname})',
             '    if var.localBoss then cmd.bLocalPersonal = true end\n    CallGSWithDependParam("WorldBossLogic_EnterLevel", cmd, {gloname})')
    s = once(s, "        --主动退出\n        Launch.End()", "        --主动退出\n        var.localBoss = nil\n        Launch.End()")
    s = once(s, 's2c.Register("WorldBossLogic_EnterLevel", function(tbParam)\n    UI.CloseConnection()',
             """s2c.Register("WorldBossLogic_EnterLevel", function(tbParam)
    UI.CloseConnection()
    if var.localBoss and (not tbParam or tbParam.sErr or not tbParam.nSeed
        or tbParam.levelId ~= var.localBoss.nLevelID) then
        Launch.Class(LaunchType.WORLD_BOSS):UnRegister("WorldBossLogic_EnterLevel")
        UI.ShowTip(tbParam and tbParam.sErr or "ui.TxtNotOpen")
        return
    end""")
    s = once(s, 's2c.Register("WorldBossLogic_LevelSettlement", function(tbParam)\n    UI.CloseConnection()',
             """s2c.Register("WorldBossLogic_LevelSettlement", function(tbParam)
    UI.CloseConnection()
    if var.localBoss and tbParam and tbParam.sErr then
        var.localBoss = nil
        UI.Open("MessageBox", Text(tbParam.sErr), function() Launch.End() end, "Hide")
        return
    end""")
    s = once(s, 's2c.Register("WorldBossLogic_LevelFail", function()\n    UI.CloseConnection()',
             """s2c.Register("WorldBossLogic_LevelFail", function(tbParam)
    UI.CloseConnection()
    if var.localBoss and tbParam and tbParam.sErr and WorldBossLogic.FunLevelFailBack then
        WorldBossLogic.FunLevelFailBack = nil
        var.localBoss = nil
        UI.Open("MessageBox", Text(tbParam.sErr), function() Launch.End() end, "Hide")
        return
    end""")
    s = once(s, 's2c.Register("WorldBossLogic_Record", function(tbParam)\n    UI.CloseConnection()',
             """s2c.Register("WorldBossLogic_Record", function(tbParam)
    UI.CloseConnection()
    if var.localBoss then
        var.localBoss = nil
        if tbParam and tbParam.sErr then UI.ShowTip(tbParam.sErr) end
    end""")
    return s

def training(s):
    hook = 's2c.Register(OnlineTraining.REQ_ENTER_LEVEL, function(tbParam)'
    s = once(s, hook, """local function isTowerTraining()
    local mode = var.nOnlineId
    return var.nLevelID == 9502 and (mode == 78 or mode == 79 or mode == 95 or mode == 96)
end

local function isLocalEntry()
    return Online.IsLocalTraining(var.nOnlineId, var.nLevelID)
        or (isTowerTraining() and Online.IsLocalTraining(106, 60208))
end

""" + hook + """
    if not OnlineTraining.bReqEnter and isLocalEntry() then return end""")
    s = once(s, "    OnlineTraining.bReqEnter = false\n    if tbParam.sErr then",
             """    OnlineTraining.bReqEnter = false
    if tbParam.sErr then
        if isLocalEntry() or tbParam.bLocalTrainingError then
            Launch.Class(LaunchType.ONLINE_CHAPTER):UnRegister(OnlineTraining.REQ_ENTER_LEVEL)
        end
        if tbParam.bLocalTrainingError then
            UI.ShowTip("训练入场记录未能保存，请检查本地存档后重试。")
            return
        end""")
    return once(s, "    Launch.Response(OnlineTraining.REQ_LEVEL_SETTLEMENT, tbParam)",
             """    local mode, level = var.nOnlineId, var.nLevelID
    local assault = mode == 106 and level == 60208
    if tbParam and tbParam.sErr and (assault or isTowerTraining()) then
        -- Launch.Response would unconditionally show Success for any training settlement.
        local logic = Launch.Class(LaunchType.ONLINE_CHAPTER)
        if not logic.tbResponse[OnlineTraining.REQ_LEVEL_SETTLEMENT] then return end
        logic:UnRegister(OnlineTraining.REQ_LEVEL_SETTLEMENT)
        local message = tbParam.bLocalTrainingError and "本次训练未能结算，进度和奖励未改变。请检查余额空间或本地存档后重试。"
            or Text(tbParam.sErr)
        UI.Open("MessageBox", message, function() Launch.End() end, "Hide")
        return
    end
    Launch.Response(OnlineTraining.REQ_LEVEL_SETTLEMENT, tbParam)""")


def wall_panel(s):
    return once(s, "HouseCustomWall:SaveWallLayout(self.pFurniture.WallId, tbLayout)",
                "HouseCustomWall:SaveWallLayout(self.pFurniture.WallId, tbLayout, self.pFurniture.GridSize)")


def wall(s):
    s = once(s, "function HouseCustomWall:SaveWallLayout(nWallId, tbLayout)",
             "function HouseCustomWall:SaveWallLayout(nWallId, tbLayout, grid)")
    return once(s, """    UI.ShowConnection()
    local cmd = {
        FuncName = 'CustomWallSave',""", """    local x, y = grid and tonumber(grid.X), grid and tonumber(grid.Y)
    if not x or not y or x < 1 or y < 1 or x * y > 65535 or x % 1 ~= 0 or y % 1 ~= 0 then
        return UI.ShowTip("无法读取墙面尺寸，请重新打开布置界面。")
    end
    UI.ShowConnection()
    local cmd = {
        FuncName = 'CustomWallSave',
        nColumns = math.floor(x), nRows = math.floor(y),""")


def spring(s):
    # A card GUID of five is not a character detail. The server validates both and
    # publishes the guide flag on a successful story settlement.
    return once(s, """    if GirlItemId == 5 and ModeType == HouseRoulette.PlayMode.plot then
        HouseStorage:SetHotSpringAttr(HouseStorage.HouseHotSpringInfoOffset.HasCompleteGameGuide,1)
    end""", """    -- The local settlement owns the guide flag.
    -- Send the roster ID even when the fifth card has a different detail.
""")


ADAPTERS = {
    "UMG/House/CustomWall/umg_dorm_customwall.lua": wall_panel,
    "House/CustomWall/HouseCustomWall.lua": wall,
    "House/HouseHotSpring.lua": spring,
    "Launch/Online/Online.lua": online,
    "Launch/Online/OnlineTraining.lua": training,
    "Challenge/WorldBoss/WorldBoss.lua": boss,
}


def compose(source, destination, review):
    if destination.resolve().is_relative_to(source.resolve()):
        raise ValueError("Choose a separate staging directory")
    if not review:
        from build_offline_sign_scripts import write_script
    results = []
    for relative, transform in ADAPTERS.items():
        raw = (source / relative).read_bytes()
        text = raw.decode("utf-8-sig").replace("\r\n", "\n")
        body = transform(text)
        out = destination / relative
        out.parent.mkdir(parents=True, exist_ok=True)
        if review:
            if b"\r\n" in raw:
                body = body.replace("\n", "\r\n")
            out.write_bytes(body.encode("utf-8-sig" if raw.startswith(b"\xef\xbb\xbf") else "utf-8"))
        else:
            write_script(body, out)
        results.append({"file": relative, "source": hashlib.sha256(raw).hexdigest(),
                        "staged": hashlib.sha256(out.read_bytes()).hexdigest()})
    return results


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--review", action="store_true")
    args = parser.parse_args()
    print(json.dumps(compose(args.source, args.output, args.review), indent=2))
