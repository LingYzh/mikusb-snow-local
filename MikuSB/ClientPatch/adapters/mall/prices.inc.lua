-- Apply the local policy to the existing price slots only while the server
-- advertises this session. Rows are shared by the search, detail and cart views.
local function applyMallPrice(goods, enabled)
    if not enabled then
        if goods.localOriginalCost then
            goods.tbCost = goods.localOriginalCost
            goods.localOriginalCost = nil
        end
        return
    end
    if goods.localOriginalCost or goods.nType == IBLogic.Type_IBBP then return end
    local cash = goods.tbCost
    if not cash or cash[1] ~= 100 then return end
    local alternate = goods.tbCost2
    goods.localOriginalCost = cash
    if alternate and (alternate[1] == 1 or alternate[1] == 2) then
        goods.tbCost = {}
    else
        -- Keep a selectable first slot for cash-only items, including bitgold.
        goods.tbCost = {100, 0}
    end
end

function IBLogic.SetLocalMall(enabled)
    IBLogic.bLocalMall = enabled == true
    for _, goods in pairs(IBLogic.tbIbGoods or {}) do
        applyMallPrice(goods, IBLogic.bLocalMall)
    end
end

-- Older single-price widgets read the raw primary cost, even on items whose
-- only supported price is in the second slot.
function IBLogic.GetDisplayCost(goods, discounted)
    if IBLogic.bLocalMall then
        return IBLogic.GetRealPrice2(goods) or IBLogic.GetRealPrice(goods)
    end
    if discounted then return IBLogic.GetRealPrice(goods) end
    return goods.tbCost
end

local function mallQuote(goods)
    if not goods then return end
    local alternate = IBLogic.GetRealPrice2(goods)
    if alternate and (alternate[1] == 1 or alternate[1] == 2) then
        return 2, alternate[1], alternate[2]
    end
    local primary = IBLogic.GetRealPrice(goods)
    if primary and primary[1] == 100 then return 1, 0, 0 end
    if primary then return 1, primary[1], primary[2] end
end

local function attachMallQuote(request, goods)
    if not IBLogic.bLocalMall then return true end
    local index, currency, amount = mallQuote(goods)
    if not index or not amount then
        UI.ShowTip("error.BadIBGoodId")
        return false
    end
    request.nIndex = index
    request.nLocalCurrency = currency
    request.nLocalPrice = amount
    return true
end

local mallMessages = {
    ["local.MallPriceChanged"] = "商品价格有变，请重新打开商城核对价格。",
    ["local.MallItemUnavailable"] = "无法完整发放，请检查背包容量和已拥有的外观。"
}
