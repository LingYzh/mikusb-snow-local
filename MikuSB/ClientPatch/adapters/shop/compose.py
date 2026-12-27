"""Compose two plaintext scripts. The history menu insertion belongs in entry.inc.lua."""
from pathlib import Path
import sys
base=Path(__file__).resolve().parent
FILES=('Shop/Shop.lua','UMG/Dlc33/umg_dlc33_shop.lua')
ENTRY=(base/'entry.inc.lua').read_text('utf-8-sig').rstrip()
ANCHOR='    local function back() DLC_Logic.OpenOfflineContents(conf) end'
def once(text,a,b):
    assert text.count(a)==1, (a,text.count(a))
    return text.replace(a,b)
def compose(path,text):
    path=str(path).replace('\\','/')
    text=text.replace('\r\n','\n')
    if path==FILES[0]:
        anchor='function ShopLogic.GetShopInfo(nShopId)'
        text=once(text,anchor,(base/'shop.inc.lua').read_text('utf-8-sig')+'\n'+anchor)
        text=once(text,anchor+'\n    local shopInfo',anchor+'''
    local current, index = offlineDlcContext(nShopId)
    if current then return offlineDlcTab(ShopLogic.tbShopTabConf[nShopId], current, index) end
    local shopInfo''')
        text=once(text,'''    if goodsinfo then
        local nNow = GetTime()''','''    if goodsinfo then
        local current, index = offlineDlcContext(goodsinfo.nShopId)
        if current then return offlineDlcGoods(goodsinfo, current, index) end
        local nNow = GetTime()''')
        text=once(text,'''    --上架检查
    local _, discount = ShopLogic.GetOnLineGoodsInfo(nGoodsId)''','''    if goodsInfo.nOfflinePeriod and not offlineDlcConfirmed(goodsInfo) then
        return UI.ShowMessage("ui.TxtNotOpen")
    end
    --上架检查
    local _, discount = ShopLogic.GetOnLineGoodsInfo(nGoodsId)''')
        text=once(text,'''me:CallGS("ShopLogic_BuyGoods", json.encode({nGoodsId = nGoodsId, nBuyMode = nBuyMode, nCount = count}))''',
            '''me:CallGS("ShopLogic_BuyGoods", json.encode({nGoodsId = nGoodsId, nBuyMode = nBuyMode,
        nCount = count, nOfflinePeriod = goodsInfo.nOfflinePeriod}))''')
        text=once(text,'''    UI.ShowConnection()
    me:CallGS("ShopLogic_GetGoodsList", json.encode({nShopId = nShopId}))''','''    local current, index = offlineDlcContext(nShopId)
    if current and not index then return UI.ShowMessage("ui.TxtNotOpen") end
    if current then offlineDlcShelf[nShopId] = nil end
    UI.ShowConnection()
    me:CallGS("ShopLogic_GetGoodsList", json.encode({nShopId = nShopId, nOfflinePeriod = current and current.nId}))''')
        for signature,condition in [
                ("s2c.Register('ShopLogic_GetGoodsList', function(tbParam)",'if tbParam and tbParam.nOfflinePeriod then return offlineDlcResponse(tbParam, false) end'),
                ("s2c.Register('ShopLogic_BuyGoods',function(tbParam)",'if tbParam and tbParam.nOfflinePeriod and not offlineDlcResponse(tbParam, true) then return end')]:
            start=signature+'\n    UI.CloseConnection()'
            text=once(text,start,start+'\n    '+condition)
        text=once(text,'''    Audio.PlayVoices("PaySuccess")
    local sUI = UI.GetUI("Shop")''','''    Audio.PlayVoices("PaySuccess")
    if tbParam.nOfflinePeriod then
        local ui = UI.GetUI('Dlc33Shop')
        if ui and ui:IsOpen() and ui.nOfflinePeriod then
            if ui.nOfflinePeriod == tbParam.nOfflinePeriod then ui:OnShopRefresh() end
        else
            EventSystem.Trigger(Event.NotifyShopRefresh, tbParam)
        end
        return
    end
    local sUI = UI.GetUI("Shop")''')
    elif path==FILES[1]:
        text=once(text,'''function tbClass:OnOpen(nShopId)
    -- 拉取商品信息''','''function tbClass:OnOpen(nShopId, context)
    self.nOfflinePeriod = type(context) == "table" and context.nOfflinePeriod or nil
    if self.nOfflinePeriod then
        local tab = ShopLogic.GetShopInfo(nShopId)
        if not tab or tab.nOfflinePeriod ~= self.nOfflinePeriod then return UI.ShowTip(Text("ui.TxtNotOpen")) end
        self.nShopIdx, self.nShopId = nil, nil
        self:UpdateShopGroup()
        return
    end
    -- 拉取商品信息''')
        text=once(text,'''function tbClass:OnShopRefresh(tbGoods)
    if not self.nShopId then return end''','''function tbClass:OnShopRefresh(tbGoods)
    if not self.nShopId then return end
    if self.nOfflinePeriod then
        local tab = ShopLogic.GetShopInfo(self.nShopId)
        if not tab or tab.nOfflinePeriod ~= self.nOfflinePeriod then return end
        if tbGoods and (tbGoods.nOfflinePeriod ~= self.nOfflinePeriod or tbGoods.shopId ~= self.nShopId) then return end
    end''')
        text=once(text,'''    if not tbShop then return end
    self.nShopId = tbShop.nShopId''','''    if not tbShop then return end
    if self.nOfflinePeriod then
        local current = ShopLogic.GetShopInfo(tbShop.nShopId)
        if not current or current.nOfflinePeriod ~= self.nOfflinePeriod then return UI.ShowTip(Text("ui.TxtNotOpen")) end
        self:DoClearListItems(self.TileView)
        if self.ShopTips then self.ShopTips.goodsInfo = nil end
    end
    self.nShopId = tbShop.nShopId''')
    else:
        raise KeyError(path)
    return text
def tree(src,dst):
    for path in FILES:
        out=dst/path
        out.parent.mkdir(parents=True,exist_ok=True)
        out.write_text(compose(path,(src/path).read_text('utf-8-sig')),'utf-8',newline='\n')
if __name__=='__main__':
    tree(*map(Path,sys.argv[1:])) if len(sys.argv)>1 else tree(Path('D:/Snow/Tools/Current_PAK_Extract/Game/Content/Script'),base/'lua')
