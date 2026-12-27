-- Test doubles cover engine bindings only. Requests remain in memory.
local function noop() end
local callbacks, attrs, sent, opened, tip, busy, success = {}, {}, {}, {}, nil, false, 0
local function widget()
    return {SetText = function(self, value) self.text = value end, SetColorAndOpacity = noop}
end
function Class() return {} end
function BtnAddEvent(btn, f) btn.click = f end
function Copy(t)
    if t then return {table.unpack(t)} end
end
function Text(t) return t end
NumberToString = tostring
SetTexture = noop
local function show(w) w.visible = true end
WidgetUtils = {Visible = show, SelfHitTestInvisible = show, HitTestInvisible = show,
    Collapsed = function(w) w.visible = false end}
local function view(class, fields)
    local self = setmetatable({}, {__index = class})
    for key in fields:gmatch("%S+") do self[key] = widget() end
    self.DoClearListItems = function(_, list) if list then list:ClearListItems() end end
    self:Construct()
    return self
end
local function month(class)
    local self = view(class, "BtnBuy BtnHelp BtnGoTry PanelMoney PanelBtnTxt TextBlock_707 TxtLimitNum PanelNum TxtLimit Item1 Item2 Item3 Fashion MIcon TXTMoney TXTNote TxtDay TxtTime")
    for i = 1, 4 do
        self["Txt"..i], self["Num"..i], self["Icon"..i] = widget(), widget(), widget()
    end
    return self
end

SERVER_ONLY = true
now = 1800000000
function GetTime() return now end
function IsInTime(a,b) return (a < 0 or now >= a) and (b < 0 or now < b) end
function TimeDiff(a,b) return (a-b)//86400,0,0,0 end
function LoadCsv() return catalog end
function Eval(v) if type(v) == "table" then return v end end
Login = {IsOversea = function() return false end}
EventSystem = {On = noop, Trigger = noop}
Event = {}
Map = {GetCurrentID = function() return 2 end}
s2c = {Register = function(api, fn) callbacks[api] = fn end}
me = {Id = function() return 1 end,
      GetAttribute = function(_, group, id) assert(group == 26) return attrs[id] or 0 end,
      CallGS = function(_, api, cmd) sent = {api, cmd} end}
json = {encode = function(t) return t end}
UI = {GetUI = noop, Call2 = noop, ShowTip = function(t) tip = t end,
      ShowConnection = function() busy = true end, CloseConnection = function() busy = false end,
      Open = function(...) opened = {...} end}
Audio = {PlayVoices = function(v) if v == "PaySuccess" then success = success + 1 end end}
Cash = {MoneyType_RMB = 100, MoneyType_Money = 1, MoneyType_Gold = 2,
    GetMoneyCount = function() return 500 end, CheckCanDo = function() return true end,
    GetMoneyInfo = function(id) return id,nil,500 end}
Model = {Use = function() return {Create = function(_, row) return row end} end}
local promo = {nId = 51, sClass = "monthcard_reward", nEndTime = now + 86400, tbCustomData1 = 49,
               tbCustomData = {{7,10,1,3,1}}}
Activity = {GetMonthCardActivity = function() return promo end, GetDiyData = function() return 0 end,
    OpenActicity = function(id) opened = {"Activity", id} end,
    GetActivityConfig = function(id) if id == 51 then return promo end end,
    Quest_GetAward = function(cmd) sent = {"award",cmd.nId} end}
Item = {tbBox = {[99] = {{{{tbGDPLN={4,3,2,1,300}},{tbGDPLN={4,3,4,1,1}}}}}},
        GetOthersUseMode = function() return 1 end, Gain = noop}
UE4 = {UItem = {FindTemplate = function(g,d,p,l)
    if g==4 and d==3 and p==4 then return {Genre=g,LuaType="monthcard_box", Param1=30, Param2=90, Param3=1} end
    if g==5 and d==11 and l==4 then return {Genre=g,LuaType="itembox",Param1=99} end
    return {Genre=g,I18N="item",Icon=12}
end}, UUMGLibrary = {GetWidgetFromName = function(self) return self.dynamic end},
    ESlateVisibility = {Hidden=0}}

function setup()
    IBLogic.LoadIBGoods()
    local login = NativeSoloMenu.BeginLogin()
    NativeSoloMenu.Advertised({nLocalMenuLogin=login-1, sLocalMenu=string.rep("a",32)})
    assert(not IBLogic.bLocalMall)
    NativeSoloMenu.Advertised({nLocalMenuLogin=login, sLocalMenu=string.rep("a",32)})
    assert(IBLogic.bLocalMall and NativeSoloMenu.Ready())
    IBLogic.LoadIBGoods()
end
function check_quote(id, timestamp, slot, currency, price)
    local last = now
    now = timestamp
    sent = {}
    IBLogic.DoBuyProduct(1, id) -- legacy calls omit the slot or give a default type
    local row = IBLogic.GetIBGoods(id)
    local amount = IBLogic.GetDisplayCost(row)
    local cmd = sent[2]
    assert(cmd and sent[1]=="IBLogic_BuyGoods" and cmd.nType==row.nType and cmd.nGoodsId==id, id)
    assert(cmd.nIndex==slot and cmd.nLocalCurrency==currency and cmd.nLocalPrice==price, id)
    assert(amount[2]==price and (currency==0 or amount[1]==currency),id)
    if slot==2 then assert(not IBLogic.GetRealPrice(row),id) end
    now = last
end

function check_widgets(original)
    local data = {tbConfig={nShopId=5, sInfo="help"}}
    IBLogic.GetIBShowGoods = function(id) assert(id==5) return {IBLogic.GetIBGoods(201)} end
    local raw = month(original)
    local ok, err = pcall(raw.ShowMallInfo,raw,data)
    assert(not ok and err:find("ListItem",1,true), tostring(err))
    local card = month(uw_shop_monthcard)
    card:ShowMallInfo(data)
    card:Tick(nil,1.1)
    assert(not card.Fashion.visible and card.TXTMoney.text=="30" and card.BtnBuy.visible)
    assert(card.Num1.text=="90" and card.Num2.text=="300" and card.Num3.text=="1" and card.Num4.text=="1")
    card.BtnBuy.click()
    assert(sent[2].nGoodsId==201 and sent[2].nIndex==2 and sent[2].nLocalPrice==30)
    card.BtnHelp.click()
    assert(opened[1]=="MessageBox")
    local go, help = opened[3], opened[4]
    help()
    assert(opened[1]=="Info" and opened[2]=="help")
    go()
    assert(opened[1]=="Activity" and opened[2]==51)
    local list = {ClearListItems=function(self) self.rows={} end,
                  AddItem=function(self,r) table.insert(self.rows,r) end}
    card.dynamic=list
    card:ShowMallInfo(data)
    card.ListItem, card.dynamic = list, nil
    card:ShowMallInfo(data)
    assert(card.Fashion.visible and #list.rows==1 and list.rows[1].G==7)
    attrs[0] = now + 60*86400
    card:Tick(nil,1)
    assert(card.TxtLimitNum.visible and not card:CheckDay())
    card.BtnBuy.click()
    assert(tip=="tip.Mall_Limit_MonthCard")
    card:ShowMallInfo(nil)
    assert(not card.tbGoosInfo and not card.Fashion.visible and not card.BtnBuy.visible)
    local activity = view(umg_activitymonthcard,"BtnGet BtnGo BtnBuy PanelPoseName")
    activity.ListReward=list
    list.SetScrollbarVisibility=noop
    activity:OnOpen({nActivityId=51})
    assert(not activity.BtnGo.visible and activity.BtnGet.visible)
    activity.BtnGet.click()
    assert(sent[1]=="award" and sent[2]==51)
    attrs[0] = now
    activity:ShowAward()
    assert(not activity.BtnGet.visible and activity.BtnBuy.visible)
    local swap = view(uw_shop_item_item2, "ButtonTips TxtName TxtExchange Image_219 CustomTextBlock_75 Icon TxtPrice TxtSign")
    swap:OnListItemObjectSet({Data={bMall=true,tbConfig=IBLogic.GetIBGoods(306)}})
    assert(swap.TxtPrice.text=="68")
    attrs[306]=1
    swap.ButtonTips.click()
    assert(tip=="ui.TxtSellOut")
    swap.ShowShopItem=noop
    swap:OnListItemObjectSet({Data={nGoodsId=1}})
    assert(not swap.bMall)
    Condition={Check=function() return true end}
    UE4.UUMGLibrary.GetSlateColor=noop
    IBLogic.IsPCDMM=function() return false end
    local detail = setmetatable({tbGoodsInfo=IBLogic.GetIBGoods(302)}, {__index=uw_mall_tips})
    for key in ("BtnPurchase2 Symbol2 TxtNum2 Discount2 PreNum2 Line2"):gmatch("%S+") do detail[key]=widget() end
    detail:ShowMoney()
    assert(detail.BtnPurchase2.visible and detail.TxtNum2.text=="本地免扣" and detail.Symbol2.text=="")
    detail.tbGoodsInfo=IBLogic.GetIBGoods(306)
    detail:ShowMoney()
    assert(not detail.BtnPurchase2.visible)
    local reads = 0
    ShopLogic = {GetNextRefreshTime=function() return now + 86400 end,
        GetGoodsList=function(id) assert(id==12) reads=reads+1 end}
    local ordinary = {Data={shopId=12,shopInfo={nRefreshRule=1}},RefreshTime=now}
    uw_shop_ordinary.Tick(ordinary,nil,1)
    assert(reads==1 and ordinary.RefreshTime>now)
    local cell = view(uw_shop_item_diamond,"ButtonTips TxtName Icon TxtExchange CustomText_1 Image_174 CustomText txtnum Tip TxtPrice")
    for _,num in ipairs({0,1}) do
        attrs[211]=num
        cell:OnListItemObjectSet({Data={tbConfig=IBLogic.GetIBGoods(211)}})
        cell.ButtonTips.click()
        local info=opened[2]
        assert(cell.TxtPrice.text=="30" and opened[1]=="PurchaseExchange")
        assert(info.tbExchange.nCashID==1 and info.tbExchange.nCount==30)
        assert(info.nExtra==(num==0 and 300 or 30))
    end
end

function check_callbacks()
    local products = {}
    for _,row in pairs(IBLogic.tbIbGoods) do
        if row.localOriginalCost and row.tbCost2[1]==1 and row.nDiyItem==0 then
            table.insert(products,{row,1})
            if #products==2 then break end
        end
    end
    IBLogic.GetShoppingCartList = function() return products end
    assert(IBLogic.DoBuyProductList()==2 and sent[1]=="IBLogic_ShoppingCart")
    assert(#sent[2]==2 and sent[2][2].nLocalCurrency==1 and sent[2][1].nIndex==2)
    callbacks.IBLogic_ChangeLimit({sErr="local.MallPriceChanged"})
    assert(not busy and success==0 and tip:find("价格"))
    callbacks.IBLogic_BuyGoods({nGoodsId=201,tbGoods={{4,3,2,1,300}}})
    assert(success==1)
    local removed = 0
    IBLogic.RemoveGoodsFromShoppingCart=function() removed=removed+1 end
    callbacks.IBLogic_ShoppingCart({{nGoodsId=10,tbGoods={{4,3,2,1,300}}}})
    assert(removed==1 and success==2)
    local free = IBLogic.GetIBGoods(101)
    assert(IBLogic.GetMoneyFormat(free.tbCost[2])=="本地免扣")
    NativeSoloMenu.Invalidate()
    assert(not IBLogic.bLocalMall and free.tbCost[2]==6 and products[1][1].tbCost[1]==100)
end
