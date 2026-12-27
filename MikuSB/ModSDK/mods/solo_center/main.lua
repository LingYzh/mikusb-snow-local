---@type SnowSDK
local SDK = ...
local center = SDK.Mod.register()

---@class CenterRow : SnowCatalogRow
---@field key string
---@field season? integer
---@field menu? SnowRegisteredMenu

local notes = {
    meal = "查看可用时段和领取状态，选中补给后按原菜单提示操作。",
    house = "查看基地进度、入住情况和可领取内容。",
    pass = "查询通行证进度，查看已经达到的奖励档位。",
    resign = "查看当前的补签机会和条件。涉及消耗时请核对确认框。",
    wish = "查看星愿进度及当前可选项目。",
    board = "查看棋盘任务、进度与可用操作。",
    boss = "查看首领入口和个人挑战，原有编队与出战确认继续生效。",
    dark = "查看暗区进度与已开放的玩法。",
    records = "查看本机账号的战绩和里程进度。",
    survey = "查看本机问卷状态。",
    inbox = "查看本地保存的反馈记录。",
    ["survey-original"] = "返回游戏原有的问卷入口。",
    dream = "在历期列表选择纷愿绮梦活动。",
    rogue = "在历期列表选择本机可用的悖论迷宫。",
    gacha = "进入招募后点「往期招募」翻页，点「当期与常驻」返回。池内名单和招募记录可在招募页查看。",
}

local function limit(s, n)
    local nextChar = utf8.offset(s, n + 1)
    if not nextChar then return s end
    return s:sub(1, utf8.offset(s, n) - 1) .. "…"
end

local function seasons()
    ---@type CenterRow[]
    local list = {}
    for _, entry in ipairs(SDK.Game.getCatalog()) do
        local period = "第 " .. entry.id .. " 期"
        local named = entry.name ~= period
        local mode = entry.hasMain and "有主题首页" or "无主题首页"
        local intro = entry.condition or (entry.current and "直接打开当前期内容。"
            or "确认后会切换并保存选期。")
        if named and utf8.len(entry.name) > 88 then intro = entry.name .. "\n" .. intro end
        list[#list + 1] = {
            key="season", season=entry.id, label=period .. " · " .. (named and limit(entry.name, 88) or "未命名活动"),
            short=limit("第" .. entry.id .. "期", 7), current=entry.current, keywords=entry.name .. " " .. mode,
            subtitle=limit(entry.summary or mode, 128), detail=intro,
            action=entry.current and "进入本期" or "切换并进入",
        }
    end
    return list
end

---@param row CenterRow
local function selectRow(row)
    if row.menu then
        SDK.UI.openMenu(row.menu.modId, row.menu.id)
    elseif row.key == "manager" then
        SDK.Mod.openManager()
    elseif row.key == "about" then
        SDK.UI.showDetail("关于单机中心", row.detail)
    else
        SDK.Game.navigate(row.key, row.season)
    end
end

local function openCenter()
    ---@type CenterRow[]
    local pools = {}
    ---@type CenterRow[]
    local tools = {}
    for _, item in ipairs(SDK.Game.getDestinations()) do
        local isPool = item.id == "gacha"
        local list = isPool and pools or tools
        list[#list + 1] = {
            key=item.id, label=isPool and "当期、常驻与往期卡池" or item.label, short=isPool and "卡池目录" or nil,
            detail=notes[item.id] or "在原菜单中查看当前可用的操作。",
            subtitle=isPool and "可查看招募记录，打开目录不会抽取。" or "单机玩法",
            keywords=isPool and "卡池 记录 招募 往期 常驻" or item.label,
            action=isPool and "打开卡池目录" or "打开",
        }
    end
    tools[#tools + 1] = {
        key="default", label="恢复默认期", keywords="活动日历 重置 选期", action="恢复默认期",
        detail="取消固定选期，重新跟随本机活动日历。确认后才会保存。",
    }
    ---@type CenterRow[]
    local extensions = {}
    for _, menu in ipairs(SDK.Mod.getMenus()) do
        if menu.modId == "snow.cg_gallery" and menu.id == "main" then
            pools[#pools+1] = {
                key="movies", menu=menu, label=menu.title, subtitle="角色影片 · 武器影片 · 版本对照",
                detail="按角色、武器或卡池名查找影片。可直接切换版本，播放不会发起招募。",
                keywords="角色 武器 重播 影片 版本 CG 鉴赏", action="打开片库",
            }
        end
        extensions[#extensions + 1] = {
            key="extension", menu=menu, label=menu.title, short=menu.short, subtitle=menu.name,
            detail=menu.modId .. "  ·  v" .. menu.version, keywords=menu.modId, action="打开模组",
        }
    end
    local menuCount = #extensions
    if SDK.Mod.canManage() then
        extensions[#extensions+1] = {key="manager", label="模组管理", action="管理模组", subtitle="本机已安装的模组",
            detail="启用或停用已安装的扩展。单机中心始终保留。", keywords="设置 开关 启用 停用 CG"}
    end
    extensions[#extensions + 1] = {
        key="about", label=center.name, subtitle="v" .. center.version, action="查看说明",
        detail="Lua Mod SDK " .. SDK.version .. "  ·  API " .. SDK.apiVersion
            .. "\n已加载其他模组入口 " .. menuCount .. " 个。\n在历期 DLC 搜索期号、名称、推荐角色或武器。可从招募图鉴查看关联卡池。浏览不会更改选期，切换时会再次确认。",
    }
    extensions[#extensions + 1] = {
        key="legacy", label="经典菜单", subtitle="单机玩法", action="打开经典菜单",
        detail="按原来的顺序浏览单机玩法。返回时保留当前选择，右上角可直接退出。",
    }
    SDK.UI.showCatalog(center.name, {
        {label="历期 DLC", rows=seasons(), empty="暂无可见期次"},
        {label="历期招募", rows=pools, empty="当前未开放招募入口"},
        {label="其他玩法", rows=tools},
        {label="模组", rows=extensions},
    }, selectRow)
end

center:onReady(function()
    SDK.UI.addMenu({title=center.name, onClick=openCenter})
end)
