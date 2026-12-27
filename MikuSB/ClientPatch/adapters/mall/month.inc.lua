-- Some versions show the promotion only on the dedicated activity page.
-- Never mix its one-time skin with the four regular month card rewards.
local function monthList(self)
    if self.ListItem then return self.ListItem end
    local library = UE4 and UE4.UUMGLibrary
    if library and library.GetWidgetFromName then
        local list = library.GetWidgetFromName(self, "ListItem")
        if list and list.AddItem and list.ClearListItems then return list end
    end
end

local function openMonthEvent(id)
    local current = Activity.GetMonthCardActivity()
    if IBLogic.bLocalMall and current and current.nId == id then
        Activity.OpenActicity(id)
    end
end

local function monthHelp(self)
    local help = self.tbConfig and self.tbConfig.sInfo
    local info = IBLogic.bLocalMall and Activity.GetMonthCardActivity()
    if info and info.nId and not self.hasMonthList then
        local reward = info.tbCustomData and info.tbCustomData[1]
        local item = reward and UE4.UItem.FindTemplate(reward[1], reward[2], reward[3], reward[4])
        local name = item and item.I18N and Text(item.I18N)
        local state = Activity.GetDiyData(info.nId, 1) > 0 and "已领取" or "月卡生效后可在活动页领取一次"
        UI.Open("MessageBox", "月卡活动加赠 · " .. (name or "活动奖励") .. "\n" .. state,
            function() openMonthEvent(info.nId) end, function()
                if help then UI.Open("Info", help) end
            end, false, true, nil, "查看活动", help and "月卡说明" or "返回")
    elseif help then
        UI.Open("Info", help)
    end
end
