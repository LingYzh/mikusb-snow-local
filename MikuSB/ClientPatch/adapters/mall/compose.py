"""Adapt the client's existing mall widgets and callbacks for the local catalog."""
from pathlib import Path

HERE = Path(__file__).resolve().parent
IB = "Purchase/IBShop.lua"
MONTH = "UMG/Shop/Widgets/uw_shop_monthcard.lua"
EVENT = "UMG/ActivityMonthCard/umg_activitymonthcard.lua"
DIAMOND = "UMG/Shop/Widgets/uw_shop_item_diamond.lua"
CELL = "UMG/Shop/Widgets/uw_shop_item_item2.lua"
TIPS = "UMG/Shop/Widgets/uw_shop_tips.lua"
FASHION = "UMG/Fashion/umg_fashion.lua"
ORDINARY = "UMG/Shop/Widgets/uw_shop_ordinary.lua"
DETAIL = "UMG/Shop/Widgets/uw_mall_tips.lua"
FILES = (IB, MONTH, EVENT, DIAMOND, CELL, TIPS, FASHION, ORDINARY, DETAIL)


def compose(path, text):
    def replace(anchor, value, count=1):
        nonlocal text
        if text.count(anchor) != count:
            raise ValueError(f"{path}: expected {count} occurrence(s) of {anchor!r}")
        text = text.replace(anchor, value)

    def before(anchor, value):
        replace(anchor, value + "\n" + anchor)

    def after(anchor, value):
        replace(anchor, anchor + "\n" + value)

    if path == IB:
        before("function IBLogic.LoadIBGoods()", (HERE / "prices.inc.lua").read_text("utf-8"))
        replace("tonumber(tbLine.Addiction or 0)", "tonumber(tbLine.Addiction) or 0")
        # Some shared list cells still use the ordinary shop field name.
        before("            IBLogic.tbIbGoods[nGoodsId] = tbInfo",
               "            tbInfo.nLimitNum = tbInfo.nLimitTimes > 0 and tbInfo.nLimitTimes or -1")
        replace('if info.LuaType ~= "monthcard_box" then', 'if not info or info.LuaType ~= "monthcard_box" then', 2)
        before("            IBLogic.tbIbGoods[nGoodsId] = tbInfo",
               "            if IBLogic.bLocalMall then applyMallPrice(tbInfo, true) end")
        after("function IBLogic.GetMoneyFormat(nPrice, nType)", """    if IBLogic.bLocalMall and nPrice == 0 then
        if nType == 2 then return "", "免扣", 0 end
        return "本地免扣"
    end""")
        after("function IBLogic.DoBuyProduct(nType, nGoodsId, nIndex, tbSelectParts)",
              """    if IBLogic.bLocalMall then
        local goods = IBLogic.GetIBGoods(nGoodsId)
        if not goods then return UI.ShowTip("error.BadIBGoodId") end
        nType, nIndex = goods.nType, mallQuote(goods)
        if not nIndex then return UI.ShowTip("error.BadIBGoodId") end
    end""")
        replace("    if ibItem then \n        local productid = ibItem.sPcId",
                "    if ibItem and not IBLogic.bLocalMall then\n        local productid = ibItem.sPcId")
        after("    local tbCmd = {nType = nType, nGoodsId = nGoodsId, nCount = 1, nIndex = nIndex}",
              "    if not attachMallQuote(tbCmd, ibItem) then UI.CloseConnection() return end")
        after("            local tbCmd = {nType = tbProduct.nType, nGoodsId = tbProduct.nGoodsId, nCount = 1, nIndex = 2}",
              "            if not attachMallQuote(tbCmd, tbProduct) then return 1 end")
        replace("            if not productid then \n                productid = tbProduct.sPcId",
                "            if not IBLogic.bLocalMall and not productid then\n                productid = tbProduct.sPcId")
        # Preserve the rejection callback installed by build_replay_adapters.
        replace("if tbParam and tbParam.sErr then return UI.ShowTip(Text(tbParam.sErr)) end",
                "if tbParam and tbParam.sErr then return UI.ShowTip(mallMessages[tbParam.sErr] or Text(tbParam.sErr)) end")
        replace('if info.LuaType == "itembox" and info.Param1 and nUseMode == 1 then',
                'if info and info.LuaType == "itembox" and info.Param1 and nUseMode == 1 then')
        replace("    Adjust.MallRecord(tbParam and tbParam.sProductId, tbParam and tbParam.nGoodsId)",
                "    if not IBLogic.bLocalMall then Adjust.MallRecord(tbParam and tbParam.sProductId, tbParam and tbParam.nGoodsId) end")
        before("    local payInfo = UE4.FIbItemInfo()\n    if not IBLogic.MakePayInfo(tbParam, payInfo) then\n        return\n    end\n    if UE4.UGameLibrary.OnPayFinish then",
               "    if IBLogic.bLocalMall then return end")
        replace("         Adjust.MallRecord(v and v.sProductId, v and v.nGoodsId)",
                "         if not IBLogic.bLocalMall then Adjust.MallRecord(v and v.sProductId, v and v.nGoodsId) end")
    elif path == MONTH:
        before("function tbClass:Construct()", (HERE / "month.inc.lua").read_text("utf-8"))
        start = text.index("    BtnAddEvent(self.BtnHelp,")
        end = text.index("\nend\n", start)
        replace(text[start:end], """    BtnAddEvent(self.BtnHelp, function() monthHelp(self) end)
    if self.BtnGoTry then
        BtnAddEvent(self.BtnGoTry, function()
            local info = Activity.GetMonthCardActivity()
            if not info then return end
            if IBLogic.bLocalMall then return openMonthEvent(info.nId) end
            if info.CustomData1 then Activity.DoGotoUI(info.CustomData1[1]) end
        end)
    end""")
        after("function tbClass:ShowEmpty()", """    self.tbGoosInfo, self.tbConfig, self.hasMonthList = nil, nil, false
    if self.Fashion then WidgetUtils.Collapsed(self.Fashion) end""")
        start = text.index("    if not tbInfo then", text.index("function tbClass:ShowFashion()"))
        end = text.index("    if not self.Factory then", start)
        replace(text[start:end], """    local list = tbInfo and monthList(self)
    self.hasMonthList = list ~= nil
    if not list then
        if self.Fashion then WidgetUtils.Collapsed(self.Fashion) end
        return
    end
    if self.Fashion then WidgetUtils.Visible(self.Fashion) end
    self:DoClearListItems(list)
""")
        replace("self.ListItem:AddItem(pObj)", "list:AddItem(pObj)")
        after("function tbClass:UpdateFashionTime()",
              "    if not self.hasMonthList or not self.TxtDay or not self.TxtTime then return end")
        replace('if template.LuaType == "itembox" and template.Param1 then',
                'if template and template.LuaType == "itembox" and template.Param1 then')
        replace("if not IBLogic.CheckMonthItem(info) and UE4.UItem.FindTemplate(info[1], info[2], info[3], info[4]).Genre > 0 then",
                """local itemInfo = UE4.UItem.FindTemplate(info[1], info[2], info[3], info[4])
                        if itemInfo and itemInfo.Genre > 0 and not IBLogic.CheckMonthItem(info) then""")
    elif path == EVENT:
        # Some historical activities have a scalar link and no playable trial.
        before("            if self.tbConfig and self.tbConfig.CustomData1 then",
               "            if IBLogic.bLocalMall then return self.trialId and Activity.DoGotoUI(self.trialId) end")
        after("    self.tbConfig = tbConfig", """    if IBLogic.bLocalMall and self.BtnGo then
        local link = tbConfig.tbCustomData1
        local id = type(link) == "table" and link[1] or tonumber(link)
        local target = id and Activity.GetActivityConfig(id)
        local route = target and target.tbGotoUI
        self.trialId = route and (route[1] or 0) > 0 and id or nil
        if self.trialId then WidgetUtils.Visible(self.BtnGo) else WidgetUtils.Collapsed(self.BtnGo) end
    end""")
        replace("IBLogic.GetMonthCardTime() < GetTime()", "IBLogic.GetMonthCardTime() <= GetTime()", 2)
    elif path in (CELL, DIAMOND):
        replace("local priceInfo = self.tbParam.tbCost or {}",
                "local priceInfo = IBLogic.GetDisplayCost(self.tbParam) or {}")
        if path == DIAMOND:
            before("        local tbInfo = {\n            tbExchange = {",
                   "        local price = IBLogic.GetDisplayCost(self.tbParam) or {}")
            replace("self.tbParam.tbCost and self.tbParam.tbCost[1]", "price[1]")
            replace("self.tbParam.tbCost and self.tbParam.tbCost[2]", "price[2]")
        else:
            replace("        if pObj.Data.bMall then\n            self.bMall = pObj.Data.bMall",
                    "        self.bMall = pObj.Data.bMall\n        if self.bMall then")
            before('        self.TxtPrice:SetText(Text("ui.TxtFree"))', '        self.TxtSign:SetText("")')
    elif path == TIPS:
        replace("    if tbData.bMall then\n        self.bMall = tbData.bMall",
                "    self.bMall = tbData.bMall\n    if self.bMall then")
        replace("IBLogic.GetRealPrice(self.goodsInfo)", "IBLogic.GetDisplayCost(self.goodsInfo, true)", 2)
    elif path == FASHION:
        replace("IBLogic.GetRealPrice(self.tbMallConfig)", "IBLogic.GetDisplayCost(self.tbMallConfig, true)")
    elif path == DETAIL:
        replace("    self.Symbol2:SetText(icon1)\n    self.TxtNum2:SetText(NumberToString(disPrice1))",
                """    local free = IBLogic.bLocalMall and disPrice1 == 0
    self.Symbol2:SetText(free and "" or icon1)
    self.TxtNum2:SetText(free and "本地免扣" or NumberToString(disPrice1))""")
    elif path == ORDINARY:
        # A free period rollover must never invoke the paid UpdateShop action.
        after("    else\n        self.RefreshTime = ShopLogic.GetNextRefreshTime(self.Data.shopId)",
              """        local rule = self.Data.shopInfo and self.Data.shopInfo.nRefreshRule
        if IBLogic.bLocalMall and rule and rule >= 1 and rule <= 3 and self.RefreshTime > time then
            ShopLogic.GetGoodsList(self.Data.shopId)
        end""")
    else:
        raise ValueError(path)
    return text
