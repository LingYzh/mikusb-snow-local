-- Only explicitly building snow.center promotes it to the two lobby shortcuts.
-- Keep the classic menu available even if loading an extension fails.
local navigate = modHost.navigate
if navigate then
    function modHost.navigate(key, id)
        if key ~= "legacy" then return navigate(key, id) end
        if id ~= nil or not modHost.has("game.navigation") or menu.ScreenBusy()
            or UI.IsOpen("MessageBox") then return false end
        local opened = menu.OpenClassic()
        return opened == true or UI.IsOpen("Screen") == true
    end
end

function menu.Open()
    if not atHome() or pending then return menu.OpenClassic() end
    if menu.ScreenBusy() or UI.IsOpen("MessageBox")
        or UI.IsOpen("Edit") or UI.IsOpen("Survey") then return end
    local ok, shown = pcall(function()
        if not modRuntime then modRuntime = makeModFactory()(modHost) end
        return modRuntime:open(nil, "snow.center")
    end)
    if ok and shown then return end
    modHost.log("warn", "snow.center", ok and "经典菜单" or tostring(shown))
    return menu.OpenClassic()
end
