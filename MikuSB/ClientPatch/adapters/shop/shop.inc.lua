-- Historical views are scoped to the selected period. The native calendar and
-- all other shops keep their original definitions, costs and eligibility.
local function offlineDlcContext(shopId)
    if type(shopId) ~= 'number' or shopId < 101 or shopId > 148 then return end
    local tab = ShopLogic.tbShopTabConf[shopId]
    if not tab or not tab.bDLCShop then return end
    local current = DLC_Logic and DLC_Logic.GetCurConf and DLC_Logic.GetCurConf()
    if not current or not current.tbOfflineGroups then return end
    if tab.nOnOff > 0 then
        for index, id in ipairs(current.tbShopId or {}) do
            if id == shopId then return current, index end
        end
    end
    return current
end

local function offlineDlcView(row, current)
    local view = {}
    for k,v in pairs(row) do view[k] = v end
    view.nBegin = current.nEnterStartTime
    view.nEnd = current.nCloseEndTime
    view.nOfflinePeriod = current.nId
    return view
end

local function offlineDlcTab(tab, current, index)
    if not index then return end
    local view = offlineDlcView(tab, current)
    if tab.nShopId == 103 or tab.nShopId == 104 then
        view.tbShopMoneyType = {10, 11}
    end
    -- Period 36 has two native categories plus the two shared with period 35.
    if current.nId == 36 then
        view.nSort = index
        local owner = (tab.nShopId == 145 or tab.nShopId == 146) and 35 or 36
        view.sName = string.format("%d · %s", owner, Text(tab.sName))
    end
    return view
end

local function offlineDlcPickup(limits)
    if not limits then return true end
    for _, rule in ipairs(limits) do
        local cfg = Gacha and Gacha.GetCfg and Gacha.GetCfg(rule[1])
        if cfg and cfg.GetPickUp then
            local a,b = cfg:GetPickUp()
            if cfg.nType ~= 6 then a,b = Gacha.DecodePickUp(a) end
            for i=2,#rule do
                if a == rule[i] or b == rule[i] then return rule end
            end
        end
    end
    return false
end

local function offlineDlcGoods(goods, current, index)
    if not index then return end
    local match = offlineDlcPickup(goods.tbGachaUpLimit)
    if not match then return end
    local view = offlineDlcView(goods, current)
    -- The archive window is not a sale deadline. The native Dlc33 tile
    -- also has no TxtCompany binding on this client.
    view.bHideLimit = true
    -- The native tile checks each pool again. Give it the matching row only,
    -- since a regional build can omit the alternative pool entirely.
    if goods.tbGachaUpLimit then view.tbGachaUpLimit = {match} end
    local price = goods.tbPrice1
    if (goods.nShopId == 103 or goods.nShopId == 104) and price and #price == 5
        and price[1] == 4 and price[2] == 1 and price[3] == 6 and (price[4] == 2 or price[4] == 3) then
        -- cash/cash maps these two historical GDPLs to balances 10 and 11.
        view.tbPrice1 = {price[4] == 2 and 10 or 11, price[5]}
    end
    return view
end

function ShopLogic.HasOfflineDlcShop(conf)
    local current = DLC_Logic.GetCurConf()
    if not conf or not current or current.nId ~= conf.nId or not current.tbOfflineGroups
        or not DLC_Logic.HasOfflineUI or not DLC_Logic.HasOfflineUI('Dlc33Shop') then return false end
    if not UE4.UUMGLibrary.IsFileExist('UI/UMG/DLC33/Widgets/uw_dlc33_shop_item.uasset')
        or not UE4.UUMGLibrary.IsFileExist('UI/UMG/Shop/Widgets/uw_shop_tips.uasset') then return false end
    local tabs = ShopLogic.GetDlcOpenTab()
    return tabs[1] ~= nil and tabs[1].nOfflinePeriod == current.nId
end

function ShopLogic.OpenOfflineDlcShop(conf)
    if not ShopLogic.HasOfflineDlcShop(conf) then return UI.ShowTip(Text('ui.TxtNotOpen')) end
    local first = ShopLogic.GetDlcOpenTab()[1]
    UI.Open('Dlc33Shop', first.nShopId, {nOfflinePeriod = conf.nId})
end

-- The native detail button passes a goods ID only. Bind it to a confirmed
-- shelf so an old popup cannot spend after another tab/period was selected.
local offlineDlcShelf = {}
local function offlineDlcConfirmed(goods)
    local shelf = offlineDlcShelf[goods.nShopId]
    if shelf ~= goods.nOfflinePeriod then return false end
    local page = UI.GetUI('Dlc33Shop')
    if page and page.nOfflinePeriod and page:IsOpen() then
        return page.nOfflinePeriod == goods.nOfflinePeriod and page.nShopId == goods.nShopId
    end
    return true
end

local function offlineDlcResponse(ret, purchase)
    local shopId = ret.nShopId or ret.shopId
    local current,index = offlineDlcContext(shopId)
    if not index or ret.nOfflinePeriod ~= current.nId then return false end
    if ret.sErr then
        UI.ShowTip(Text(ret.sErr))
        return false
    end
    if purchase then
        local row = ShopLogic.tbGoodsConf[ret.nGoodsId]
        return row and row.nShopId == shopId and ret.tbGoods ~= nil
    end
    if ret.shopId ~= shopId or not ret.goodsList then return false end
    local ui = UI.GetUI('Dlc33Shop')
    if not (ui and ui:IsOpen() and ui.nOfflinePeriod) then ui = UI.GetUI('Dlc'..current.nId..'Shop') end
    if not ui or not ui:IsOpen() or (ui.nOfflinePeriod and ui.nOfflinePeriod ~= current.nId)
        or (ui.nShopId or ui.ShopId) ~= shopId then return false end
    for _,item in pairs(ret.goodsList) do
        local row = ShopLogic.tbGoodsConf[item.goodsid]
        if not row or row.nShopId ~= shopId then return false end
    end
    offlineDlcShelf[shopId] = current.nId
    if ui.nOfflinePeriod and ui.OnShopRefresh then
        ui:OnShopRefresh(ret)
    else
        if ui.OnReceiveUpdate then ui:OnReceiveUpdate(ret) end
        EventSystem.Trigger(Event.NotifyShopData, ret)
    end
    return true
end
