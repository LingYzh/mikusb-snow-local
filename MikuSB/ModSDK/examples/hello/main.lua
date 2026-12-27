---@type SnowSDK
local SDK = ...
local mod = SDK.Mod.register()

mod:onReady(function()
    SDK.UI.addMenu({
        title = mod.name,
        onClick = function()
            SDK.UI.showDetail(mod.name, "这是我的第一个菜单扩展。")
        end,
    })
end)
