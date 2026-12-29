-- Runs inside the existing solo menu. Only its local, negotiated session
-- can add an entry. The SDK gets plain data and callbacks, never the session.
local modHost = {keepOrigin=true}

function modHost.atSource(riki)
    if not riki then return atHome() end
    return riki == modHost.riki and menu.Ready() and Map.GetCurrentID() == 2
        and not (FunctionShield and FunctionShield.bEnable) and not GuideLogic.IsGuiding()
        and IsValid(riki) and riki:IsOpen() and UI.GetUI("RikiMain") == riki
        and (UI.GetTop() == riki or UI.IsTop("Main"))
end

function modHost.has(cap)
    if not modHost.atSource(modHost.riki) or pending then return false end
    if cap == "game.movies" or cap == "game.poolMovies" then
        return Gacha ~= nil and Gacha.LocalMovies ~= nil and modHost.presentMovie ~= nil
    end
    if cap == "ui.menu" then return true end
    if cap == "ui.catalog" then return modHost.presentCatalog ~= nil end
    if modHost.riki then return false end
    if cap == "game.navigation" then return modHost.navigate ~= nil end
    if cap == "game.catalog" then
        return modHost.catalog ~= nil and modHost.has("game.activities")
            and type(DLC_Logic.GetOfflineModCatalog) == "function"
    end
    return cap == "game.activities" and type(DLC_Logic) == "table"
        and type(DLC_Logic.GetOfflineModActivities) == "function"
        and type(DLC_Logic.GetOfflineSeasons) == "function"
        and type(DLC_Logic.tbActivityConf) == "table"
end

function modHost.movies()
    if modHost.has("game.movies") then return Gacha.LocalMovies.catalog(true) end
    return {}
end

function modHost.canManage()
    local settings = UE4 and UE4.UUserSetting
    return settings ~= nil and settings.GetBool ~= nil and settings.SetBool ~= nil
end

function modHost.isModEnabled(id)
    local settings = UE4 and UE4.UUserSetting
    return not settings or not settings.GetBool or settings.GetBool("SnowSDK.Mod." .. id .. ".enabled", true)
end

function modHost.setEnabled(id, active)
    if id == "snow.center" or not modHost.canManage() then return false end
    UE4.UUserSetting.SetBool("SnowSDK.Mod." .. id .. ".enabled", active)
    return modHost.isModEnabled(id) == active
end

function modHost.activities()
    if not modHost.has("game.activities") then return {} end
    return DLC_Logic.GetOfflineModActivities()
end

function modHost.present(page, reply, seasonAt)
    if not modHost.has("ui.menu") or menu.ScreenBusy() or UI.IsOpen("MessageBox") then
        return false
    end
    local epoch, handled, riki = login, false, modHost.riki
    local function finish(index, exitAll)
        if handled or epoch ~= login or riki ~= modHost.riki or not modHost.has("ui.menu") then return end
        handled = true
        reply(index, exitAll)
    end
    local function back() finish(nil) end
    if page.kind == "movie" then return modHost.presentMovie(page, finish) end
    if page.kind == "catalog" then return modHost.presentCatalog(page, finish, seasonAt) end
    if riki then return false end
    if modHost.presentPage and modHost.presentPage(page, finish) then return true end
    -- These two native helpers use synchronous UI.Open and discard its return.
    if page.kind == "list" then
        modHost.stockList(page.title, page.rows, function(index) finish(index) end, back)
        return UI.IsOpen("Screen") == true
    end
    prompt(page.title .. "\n\n" .. page.text, back, back, "确定", "返回")
    return UI.IsOpen("MessageBox") == true
end

function modHost.notify(text)
    if modHost.has("ui.menu") then UI.ShowTip(text) end
end

function modHost.log(level, modId, text)
    if type(print) == "function" then
        print(string.format("[ModSDK][%s][%s] %s", level, modId, tostring(text)))
    end
end

local function appendMods(rows)
    if not modRuntime then modRuntime = makeModFactory()(modHost) end
    if not modRuntime:available() then return end
    -- With the center installed, the classic page leads back to the center.
    -- Standalone SDK builds retain a flat launcher for their registered menus.
    if menu.OpenClassic and modRuntime:available("snow.center") then
        rows[#rows + 1] = {label = "单机中心", open = menu.Open}
        return
    end
    local epoch, opened = login, false
    local function back()
        if epoch ~= login or not modHost.has("ui.menu") then return end
        local ok, reason = pcall(menu.Open)
        if not ok then
            modHost.log("error", "native", reason)
            modHost.notify("单机玩法菜单暂时无法打开。")
        end
    end
    rows[#rows + 1] = {label = "扩展功能", open = function()
        if opened or epoch ~= login or not modHost.has("ui.menu") then return end
        opened = true
        modRuntime:open(back)
    end}
end
