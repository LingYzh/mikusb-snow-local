---@type SnowSDK
local SDK = ...
local mod = SDK.Mod.register()

-- 按 Unicode 码点缩短按钮和列表标题，详情保留快照中的完整名称。
local function clip(text, limit)
    if utf8.len(text) <= limit then return text end
    return text:sub(1, utf8.offset(text, limit) - 1) .. "…"
end

---@param activity SnowActivity
---@return SnowDetailRow
local function seasonRow(activity)
    local number = "第 " .. activity.id .. " 期"
    local title = number .. (activity.current and "（当前）" or "")
    if activity.name ~= number then title = title .. " · " .. activity.name end
    return {
        label = clip(title, 128),
        short = clip((activity.current and "当前" or "第") .. activity.id .. "期", 7),
        detail = "名称：" .. activity.name
            .. "\n主题首页：" .. (activity.hasMain and "有" or "无")
            .. "\n当前选中：" .. (activity.current and "是" or "否"),
    }
end

local function browse()
    -- 每次打开入口重新取快照。按宿主顺序遍历，期号可以跳号。
    local activities = SDK.Game.getActivities()
    SDK.Log.info("可浏览期次：" .. #activities)
    if #activities == 0 then
        SDK.UI.showDetail(mod.name, "当前没有可浏览的期次。")
        return
    end

    local withMain, withoutMain = {}, {}
    for _, activity in ipairs(activities) do
        local rows = activity.hasMain and withMain or withoutMain
        rows[#rows + 1] = seasonRow(activity)
    end

    ---@type {label: string, short: string, items: SnowDetailRow[]}[]
    local groups = {}
    local function addGroup(label, rows)
        if #rows > 0 then
            groups[#groups + 1] = {
                label = label .. "（" .. #rows .. " 期）",
                short = label,
                items = rows,
            }
        end
    end
    addGroup("有主题首页", withMain)
    addGroup("无主题首页", withoutMain)
    SDK.UI.showList(mod.name, groups, function(group)
        -- 第二层每行都提供了 detail，宿主会自动展示详情并处理返回。
        SDK.UI.showList(group.label, group.items)
    end)
end

mod:onReady(function()
    SDK.UI.addMenu({
        id = "browse", title = mod.name, placement = "tools", action = "浏览期次",
        subtitle = "按主题首页分组", detail = "查看本机可用期次和当前选期。",
        keywords = "活动 DLC 历史", onClick = browse,
    })
end)
