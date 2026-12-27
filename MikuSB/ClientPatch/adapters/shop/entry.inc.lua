    if ShopLogic and ShopLogic.HasOfflineDlcShop and ShopLogic.HasOfflineDlcShop(conf) then
        add('活动商店', function() ShopLogic.OpenOfflineDlcShop(conf) end)
    end
