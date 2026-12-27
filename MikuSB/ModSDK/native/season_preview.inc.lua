-- Like a game reward icon, preview a template, never an arbitrary owned
-- instance. The fifth element of a grant is a quantity, not an item handle.
-- Keep the current Screen alive and leave back/close to the game.
local function showSeasonTemplate(g)
    if not UE4.UItem.FindTemplate(g[1],g[2],g[3],g[4]) then return end
    local panel = UI.Open("ItemInfo",g[1],g[2],g[3],g[4],1)
    -- Top widgets ignore Esc by default. Opt only our preview into the
    -- game's own close order so the Screen underneath never eats that key.
    if panel and UE4.EUIType and panel.nRuntimeOpenType == UE4.EUIType.Top
        and panel.CanEsc and panel:CanEsc() == false then
        panel.CanEsc = function() return true end
    end
    return panel
end

local function inspectSeasonItem(item, sources)
    if UI and UI.IsOpen and UI.Open then
        if UI.IsOpen("ItemInfo") or (UI.tbLoadingQueue and UI.tbLoadingQueue.iteminfo) then return end
        local ok, widget = pcall(showSeasonTemplate,item.gdpl)
        -- A host callback can fail after the native child is already open.
        -- Do not change the page behind it or open a second dialog.
        if UI.IsOpen("ItemInfo") then
            modHost.log(ok and widget and "info" or "warn","center.preview",
                "window=ItemInfo kind="..item.kind.." piece="..(item.piece and 1 or 0))
            return
        end
    end
    modHost.log("warn","center.preview","window=sources kind="..item.kind)
    sources(item)
end
