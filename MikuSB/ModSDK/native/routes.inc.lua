-- Keep the actual callbacks here in the native host. The Mod receives copies
-- of names and ids only. Rebuild this small list at the time of dispatch.
local function destinationRows()
    local rows = soloMenuRows()
    if DreamCard and DreamCard.OpenOfflinePeriods and FunctionRouter.IsOpenById(FunctionType.DreamCard) then
        rows[#rows + 1] = {id = "dream", label = "纷愿绮梦", open = DreamCard.OpenOfflinePeriods}
    end
    if Rogue3DLogic and Rogue3DLogic.OpenOfflinePeriods and FunctionRouter.IsOpenById(FunctionType.Rogue3d) then
        rows[#rows + 1] = {id = "rogue", label = "悖论迷宫", open = Rogue3DLogic.OpenOfflinePeriods}
    end
    return rows
end

function modHost.destinations()
    local result = {}
    if not modHost.has("game.navigation") then return result end
    for _, row in ipairs(destinationRows()) do
        if row.id then result[#result + 1] = {id = row.id, label = row.label} end
    end
    return result
end

function modHost.catalog()
    if not modHost.has("game.catalog") then return {} end
    return DLC_Logic.GetOfflineModCatalog()
end

local function routeReady()
    return atHome() and not pending and modHost.has("game.navigation")
        and not menu.ScreenBusy() and not UI.IsOpen("MessageBox")
end

local function canEnterSeason(id)
    if not DLC_Logic or not DLC_Logic.SelectOfflineSeason or not DLC_Logic.GetOfflineSeasons
        or not FunctionRouter.IsOpenById(FunctionType.DLC) or UI.bOpenNextDayMessage then return false end
    if id == 0 then return true end
    for _, row in ipairs(DLC_Logic.GetOfflineSeasons()) do
        if row.nId == id then return true end
    end
    return false
end

local function enterSeason(id)
    if not canEnterSeason(id) then return false, "本期暂不可进入，请检查 DLC 解锁条件。" end
    local current = me:GetAttribute(DLC_Logic.nGID, DLC_Logic.ActId)
    if id ~= 0 and id == current then
        -- Sending even the current id would persist a manual preference over
        -- the automatic calendar. Open the existing picker directly instead.
        local conf = DLC_Logic.GetCurConf()
        if not conf or conf.nId ~= id or not conf.tbOfflineGroups then
            return false, "当前期次已变化，请重新打开单机中心。"
        end
        DLC_Logic.OpenOfflineContents(conf)
        return true
    end
    local message = id == 0 and "恢复默认期并保存到本机账号？此后将跟随本机活动日历。"
        or string.format("切换到第 %d 期并保存到本机账号？此后将固定选择这一期。", id)
    local epoch = login
    local function cancel()
        if epoch == login and routeReady() then
            if menu.ReturnToSource then return menu.ReturnToSource() end
            menu.Open()
        end
    end
    prompt(message, function()
        if epoch ~= login or not routeReady() then return end
        if me:GetAttribute(DLC_Logic.nGID, DLC_Logic.ActId) ~= current or not canEnterSeason(id) then
            UI.ShowTip("期次或开放条件已变化，请重新选择。")
            return menu.Open()
        end
        DLC_Logic.SelectOfflineSeason(id)
    end, cancel, id == 0 and "恢复默认" or "切换并保存", "取消")
    if not UI.IsOpen("MessageBox") then return false, "暂时无法打开选期确认窗口。" end
    return true
end

function modHost.navigate(key, id)
    if not routeReady() then return false, "请返回大厅并关闭其他菜单后再试。" end
    if DLC_Logic and DLC_Logic.ActId then
        modHost.originSeason = me:GetAttribute(DLC_Logic.nGID,DLC_Logic.ActId)
    end
    if key == "season" then
        if type(id) ~= "number" or id <= 0 or id % 1 ~= 0 then return false, "期号无效。" end
        return enterSeason(id)
    end
    if id ~= nil then return false, "此入口不接受期号。" end
    if key == "default" then return enterSeason(0) end
    for _, row in ipairs(destinationRows()) do
        if row.id and row.id == key then
            openSoloRow(row)
            return true
        end
    end
    return false, "该入口当前不可用。"
end
