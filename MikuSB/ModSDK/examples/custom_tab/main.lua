---@type SnowSDK
local SDK = ...
local mod = SDK.Mod.register()

-- 两个入口归到同一个自定义分类。修改 tab 就能改名，或改用 placement = "tools"。
local tab = "活动工具"

local function current()
    for _, item in ipairs(SDK.Game.getActivities()) do
        if item.current then
            SDK.UI.showDetail(mod.name, "第 " .. item.id .. " 期 · " .. item.name)
            return
        end
    end
    SDK.UI.showDetail(mod.name, "当前没有选中的可见期次。")
end

local function count()
    local all = SDK.Game.getActivities()
    local themed = 0
    for _, item in ipairs(all) do
        if item.hasMain then themed = themed + 1 end
    end
    SDK.UI.showDetail("活动统计", "可见期次　" .. #all .. "\n有主题首页　" .. themed)
end

mod:onReady(function()
    SDK.UI.addMenu({
        title = mod.name, tab = tab, order = 10, action = "查看当期",
        subtitle = "本机当前期次", detail = "只读查看本机当前选择，不会切期。",
        keywords = "当前 DLC", onClick = current,
    })
    SDK.UI.addMenu({
        id = "count", title = "活动统计", tab = tab, order = 20, action = "查看统计",
        subtitle = "本机可见活动", detail = "统计可见期次与主题首页的数量。",
        keywords = "总数 主题", onClick = count,
    })
end)
