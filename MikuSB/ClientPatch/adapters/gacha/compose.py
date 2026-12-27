"""Compose native text-only Gacha Lua using local, readable source. No assets or package operations."""
from pathlib import Path
from hashlib import sha256
import argparse

HERE = Path(__file__).resolve().parent
CATALOG = "Gacha/Gacha.lua"
SCREEN = "UMG/Gacha/umg_gacha.lua"
GROUP = "UMG/Gacha/Widgets/uw_gacha_list.lua"
TIP = "UMG/GachaTip/umg_gacha_tip.lua"
RESULT = "UMG/GachaTap/Widgets/uw_gacha_tap_result.lua"
CHOICE = "UMG/Gacha/umg_gacha_choosetip3.lua"
FILES = (CATALOG, SCREEN, GROUP, TIP, RESULT, CHOICE)

def snippet(name):
    return (HERE / "lua" / (name + ".lua")).read_text(encoding="utf-8").rstrip() + "\n\n"

def compose(path, text):
    """Apply to one original client file. Caller retains ownership of the output directory."""
    def swap(old, new):
        nonlocal text
        hits = text.count(old)
        if hits != 1:
            raise ValueError(f"{path}: expected 1 anchor, found {hits}: {old[:75]!r}")
        text = text.replace(old, new, 1)
    def prepend(anchor, extra):
        swap(anchor, extra + anchor)
    if path == CATALOG:
        prepend("function Gacha.PullOpenTime()", snippet("local_catalog"))
        swap("    local bCan, _ = cfg:CheckCost(nTime)", "    local bCan = Gacha.LocalFree(nId) or cfg:CheckCost(nTime)")
        prepend("    UI.ShowConnection()\n    Gacha.bDisableInput = true", """    if Gacha.LocalFree(nId) then
        tbCmd.nLocalGacha = 1
        tbCmd.nExpectedPool = cfg.nId
        local state = Gacha.localView.draw
        tbCmd.nExpectedTotal = state and state.nTotal or me:GetAttribute(Gacha.GID, Gacha.SID_TOTAL_TIME) or 0
    end
""")
        swap("s2c.Register('Gacha_Launch', function(tbRsp)\n", """s2c.Register('Gacha_Launch', function(tbRsp)
    if Gacha.localView and nReq_LaunchIdx <= 3 then return end
    -- A delayed success must not close the next draw's connection or consume its response.
    local previous = Gacha.localView and Gacha.localView.draw
    if previous and tbRsp.tbAwards and not tbRsp.sErr then
        local counts = drawCounts(tbRsp.tbLocalDraw)
        if counts and (counts.nTotal <= previous.nTotal or counts.nReset < previous.nReset) then return end
    end
""")
        swap("    if tbRsp.sErr then  UI.ShowTip(tbRsp.sErr) return end", """    acceptDrawCounts(tbRsp)
    if tbRsp.sErr then
        if Gacha.localView then AchievementExtend.DoDelayPop(false) end
        local owner = Gacha.localView and Gacha.localView.owner
        if tbRsp.bLocalLimit and owner then
            UI.ShowTip(Text(owner.nSendTime == 10 and "tip.GachaLeftTimeLess10" or "tip.GachaLeftTime"))
        else
            UI.ShowTip(tbRsp.sErr)
        end
        return
    end""")
        for command in ("{ nId = nId,  nPickUp = nPickUp }", "{ nId = nId}"):
            line = "    local cmd = " + command
            swap(line, line + "\n    Gacha.ExpectLocalPick(cmd)")
        swap("    local tbOpenTime = tbRsp.tbOpenTime", """    if tbRsp.nLocalRequest then return Gacha.FinishLocalPools(tbRsp) end
    local tbOpenTime = tbRsp.tbOpenTime""")
        swap("            info.tbPoolTime = tbOpenTime[id]\n        end\n    end\nend)",
             "            info.tbPoolTime = tbOpenTime[id]\n        end\n    end\n    Gacha.FinishLocalPools()\nend)")
    elif path == SCREEN:
        prepend("function tbClass:OnInit()", snippet("local_replay"))
        swap("        self:HideReplayBtn(not self.pCurrentRes:IsShowReplayBtn())\n        self.pCurrentRes:OnShow(cfg, realCfg)",
             "        showPoolMedia(self, cfg, realCfg)")
        swap("    if self.pCurrentRes and not self.pCurrentRes:IsShowReplayBtn() then", """    local manual = self.localView and self.localView.manualReplayId == self.nId
    if self.pCurrentRes and not manual and not self.pCurrentRes:IsShowReplayBtn() then""")
        prepend("            self.pCurrentRes:OnClickReplay()", """            if self.localView then
                if not WidgetUtils.IsVisible(self.BtnReplay) then return end
                print("[LocalGacha] replay", self.nId, self.localView.manualReplayId == self.nId)
            end
""")
        swap("            self.pCurrentRes:OnShow(cfg, self:GetRealCfg())", """            if not self.localView then
                self.pCurrentRes:OnShow(cfg, self:GetRealCfg())
            elseif cfg == self:GetLinkCfg() then
                showPoolMedia(self, cfg, self:GetRealCfg())
            end""")
        swap("function tbClass:OnInit()\n", "function tbClass:OnInit(nId, options)\n    if options then Gacha.BindOfflinePool(self, nId, options) end\n")
        swap("function tbClass:OnClose()\n", "function tbClass:OnClose()\n    Gacha.CloseLocalPools(self)\n    self.localCenterPool = nil\n")
        swap("function tbClass:OnOpen(nId)\n", "function tbClass:OnOpen(nId, options)\n    local requested = nId\n")
        swap("    self:OnRspOpenTime()\n", "    Gacha.RequestLocalPools(self, requested, options)\n")
        prepend("function tbClass:OnRspOpenTime()", snippet("local_page"))
        swap("    for _, info in ipairs(Gacha.tbDisplayGroup or {}) do\n        local cfg = Gacha.GetCfg(info.nGachaId)",
             "    for _, info in ipairs(self.localRows or Gacha.tbDisplayGroup or {}) do\n        local cfg = Gacha.GetCfg(info.nGachaId)")
        swap("    local nChildIdx = 0", "    local nChildIdx = self:AddLocalNavigation(0)")
        swap("    self.nId = nId or self.nId\n    self.nId = self.nId or nBestUp", """    self.nId = nId or self.nId
    if self.nId then
        local available = false
        for _, entry in ipairs(tbOpenPool) do
            if entry.id == self.nId then available = true break end
        end
        if not available then
            self.nId = nil
            if self.localCenterPool then return end
        end
    end
    self.nId = self.nId or nBestUp""")
        swap("    if type(pWidget) == 'number' then", """    if type(pWidget) == 'number' and self.localView then
        local target = self.localView.pageOf[pWidget]
        if target and self:CanInput() then self:ShowLocalPage(target, pWidget) end
        return
    end
    if type(pWidget) == 'number' then""")
        swap("    self.ListTab:SetScrollOffset(0)", """    if self.localView then
        self.ListTab:ScrollWidgetIntoView(pWidget, false, UE4.EDescendantScrollDestination.TopOrLeft, 380)
    else
        self.ListTab:SetScrollOffset(0)
    end""")
        swap("    local fDo = function()  Gacha.Req_Launch(self.nId, nTime) end", """    local selected, linked = self.nId, cfg.nId
    local fDo = function()
        if selected ~= self.nId or not self:IsOpen() then return end
        local current = self:GetLinkCfg()
        if not current or current.nId ~= linked then return end
        Gacha.Req_Launch(selected, nTime)
    end""")
        swap("    local bCan, _ = cfg:CheckCost(nTime)", "    local bCan = Gacha.LocalFree(self.nId) or cfg:CheckCost(nTime)")
        swap("    self.NumOne:SetText(tostring(cfg.tbCastOne[1][5]))",
             "    self.NumOne:SetText(Gacha.LocalFree(self.nId) and '免扣' or tostring(cfg.tbCastOne[1][5]))")
        swap("    self.NumTen:SetText(tostring(cfg.tbCastTen[1][5]))",
             "    self.NumTen:SetText(Gacha.LocalFree(self.nId) and '免扣' or tostring(cfg.tbCastTen[1][5]))")
        swap("    local realCfg = self:GetRealCfg()\n    local pickUpInfo = Gacha.GetCurrentPickUpInfo(realCfg)",
             "    local realCfg = self:GetRealCfg()\n    if not realCfg then return end\n    local pickUpInfo = Gacha.GetCurrentPickUpInfo(realCfg)")
        swap("    if Gacha.Check_GetDailyLeftTime() < nTime then", """    local left = Gacha.RemainingDraws(self.nId)
    if Gacha.LocalFree(self.nId) then print("[LocalGacha] check", self.nId, nTime, left) end
    if left < nTime then""")
        swap("    self.TxtName:SetText(Text(\"ui.TxtGachaAllLeftTime\", Gacha.Check_GetDailyLeftTime()))", """    local left, reset = Gacha.RemainingDraws(self.nId)
    self.localDailyReset = reset
    local remaining = Text("ui.TxtGachaAllLeftTime", left)
    if Gacha.LocalFree(self.nId) then remaining = "本机免扣券  ·  " .. remaining end
    self.TxtName:SetText(remaining)""")
        swap("function tbClass:Tick(_, delta)\n", """function tbClass:Tick(_, delta)
    if self.localDailyReset and GetTime() >= self.localDailyReset then self:UpdateDailyTime() end
""")
        swap("            if nTotalTime >= cfg.nFreshmanTime then", "            if nTotalTime >= cfg.nFreshmanTime or (Gacha.LocalFree(self.nId) and nTotalTime + nTime > cfg.nFreshmanTime) then")
        swap("    if self.currentWidget == pWidget then", "    if not self.localView and type(pWidget) == 'number' then return end\n    if self.currentWidget == pWidget then")
        swap("        if pItemWidget then\n            pItemWidget:UpdateWidget()", "        if pItemWidget and pItemWidget:IsVisible() then\n            pItemWidget:UpdateWidget()")
        swap("        if pItemWidget then\n            pItemWidget:ManualTick(delta)", "        if pItemWidget and pItemWidget:IsVisible() then\n            pItemWidget:ManualTick(delta)")
    elif path == GROUP:
        prepend("function tbClass:Display(tbParam)", snippet("local_navigation"))
        swap("    self.tbData = tbParam\n", """    self.tbData = tbParam
    if tbParam.sLocalNav then return self:DisplayLocalNavigation() end
""")
        swap("    local showName = Text(self.tbData.sGroupName)", "    local showName = self.tbData.tbGroupInfo.rawInfo.sLocalName or Text(self.tbData.sGroupName)")
        swap("function tbClass:UpdateWidget()\n", """function tbClass:UpdateWidget()
    if not self.tbData.sGroupName then return end
""")
        swap("        if pItemWidget then\n            pItemWidget:Display(pItemWidget.tbData)", "        if pItemWidget and pItemWidget:IsVisible() then\n            pItemWidget:Display(pItemWidget.tbData)")
        swap("        if pChild and pChild.tbData and pChild.tbData.nId == nId then", "        if pChild and pChild:IsVisible() and pChild.tbData and pChild.tbData.nId == nId then")
        swap("    WidgetUtils.Collapsed(self.Icon)\n        self:NormalItem()", """    WidgetUtils.Collapsed(self.Icon)
        WidgetUtils.Collapsed(self.Role)
        WidgetUtils.Collapsed(self.TagSP1)
        WidgetUtils.Collapsed(self.TagSP2)
        self:NormalItem()""")
    elif path == TIP:
        prepend("    if tbCfg then\n        local bCan, tbGDPL", """    if Gacha.LocalFree(nId) then
        for _, widget in ipairs(tbItems) do WidgetUtils.Collapsed(widget) end
        local name = Text(string.format("gacha.%s_name", tbCfg.sDes))
        self.TxtCost:SetText(string.format("在「%s」招募 %d 次？本机不消耗招募券或货币。", name, nTime))
        return
    end
""")
    elif path == RESULT:
        swap("                self.TxtCurrencyNum:SetText(tostring(tbCost[5] or 0))",
             "                self.TxtCurrencyNum:SetText(Gacha.LocalFree(pUI.nId) and '免扣' or tostring(tbCost[5] or 0))")
    elif path == CHOICE:
        swap("    self.TextTip:SetText(Text('gacha.' .. cfg.tbLockedPoolDes[1] or ''))", """    local locked = cfg.tbLockedPoolDes and cfg.tbLockedPoolDes[1]
    local firstTip = self:GetChangeUpTip(cfg)
    self.TextTip:SetText(Text(locked and ('gacha.' .. locked) or firstTip))""")
        swap("    local selectPool = cfg:GetCurrentPickUp()", """    if Gacha.LocalFree(self.nId) then self.tbSelectParam = {} end
    local selectPool = cfg:GetCurrentPickUp()""")
    else:
        raise ValueError(path)
    return text

def generate(source, output):
    source, output = Path(source).resolve(), Path(output).resolve()
    if output == source or source in output.parents or output in source.parents:
        raise ValueError("Use a separate output tree.")
    manifest = {}
    for path in FILES:
        raw = (source/path).read_bytes()
        original = raw.decode("utf-8-sig").replace("\r\n", "\n")
        value = compose(path, original).encode("utf-8")
        dest = output / path
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(value)
        manifest[path] = {"source":sha256(raw).hexdigest(), "lua":sha256(value).hexdigest(), "bytes":len(value)}
    return manifest

if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--source", type=Path, required=True, help="readable Game/Content/Script")
    ap.add_argument("--out", type=Path, required=True, help="destination Game/Content/Script")
    args = ap.parse_args()
    info = generate(args.source, args.out)
    print("Lua scripts:",len(info),args.out)
