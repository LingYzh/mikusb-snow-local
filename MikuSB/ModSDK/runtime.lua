-- Lua 5.3. One instance per host, one isolated set of callbacks per local login.
local Runtime = {}
Runtime.__index = Runtime

local function copy(t)
    local result = {}
    for k, v in pairs(t) do result[k] = v end
    return result
end

local function clip(s, limit)
    local last = utf8.offset(s, limit + 1)
    if last and last <= #s then return s:sub(1, utf8.offset(s, limit) - 1) .. "…" end
    return s
end

local function valid(s)
    return type(s) == "string" and utf8.len(s) and not s:find("\237[\160-\191]")
end

local function sanitizeLine(s)
    return (s:gsub("[%z\1-\31\127]", " "):gsub("\194[\128-\159]", " "):gsub("\226\128[\168\169]", " "))
end

local function whitespace(n)
    return n <= 32 or n == 160 or n == 5760 or (n >= 8192 and n <= 8202)
        or n == 8239 or n == 8287 or n == 12288
end

local function blank(s)
    for _, c in utf8.codes(s) do
        if not whitespace(c) then return false end
    end
    return true
end

local function text(s, field, limit, multiline)
    if not valid(s) or blank(s) or utf8.len(s) > limit then
        error(field .. " 需要 1 至 " .. limit .. " 个有效字符", 3)
    end
    local plain = multiline and s:gsub("[\r\n]", " ") or s
    if plain ~= sanitizeLine(plain) then error(field .. " 含控制字符或不支持的换行", 3) end
    return s
end

local function checkId(id)
    if type(id) ~= "string" or #id > 64 or not id:match("^[a-z][a-z0-9._%-]*$")
        or id:find("[._%-][._%-]") or id:find("[._%-]$") then error("无效的菜单 id", 3) end
end

-- Placement is data, never a route or a callback supplied to another Mod.
local reservedTabs = {["历期dlc"]=true, ["历期招募"]=true, ["其他玩法"]=true, ["模组"]=true, ["模组管理"]=true}
local function menuInfo(manifest, item, id)
    local placement = item.placement
    if placement == nil then placement = item.tab ~= nil and "tab" or "tools" end
    if placement == "tab" then
        local tab = text(item.tab, "tab", 7)
        local key = ""
        for _, c in utf8.codes(tab) do
            if not whitespace(c) and c ~= 8203 and c ~= 65279 then key = key .. utf8.char(c) end
        end
        if key == "" or reservedTabs[key:lower()] then error("tab 需要可见且不与内置分类重名的名称", 3) end
    elseif placement ~= "dlc" and placement ~= "recruit" and placement ~= "tools" then
        error("placement 需要 dlc、recruit、tools 或 tab", 3)
    elseif item.tab ~= nil then
        error("只有自定义分类可以指定 tab", 3)
    end
    if item.direct ~= nil and (type(item.direct) ~= "boolean" or placement ~= "tab") then
        error("direct 需要自定义分类和布尔值", 3)
    end
    local order = item.order
    if order == nil then order = 0 end
    if type(order) ~= "number" or not math.tointeger(order) or order < -999 or order > 999 then
        error("order 需要 -999 至 999 的整数", 3)
    end
    local info = {modId=manifest.id, name=manifest.name, version=manifest.version, id=id,
        title=text(item.title, "title", 128), placement=placement, tab=item.tab, order=order,
        direct=item.direct, shortcut=item.shortcut}
    for key, limit in pairs({short=7, subtitle=128, detail=2048, action=16, keywords=896}) do
        if item[key] ~= nil then info[key] = text(item[key], key, limit, key == "detail") end
    end
    return info
end

-- Never pass engine rows, host callbacks or a shared configuration table to a Mod.
local function snapshot(source, extended)
    local result = {}
    for _, row in ipairs(source) do
        local id = type(row.id) == "number" and math.tointeger(row.id)
        if id and id > 0 then
            local name = valid(row.name) and sanitizeLine(row.name) or ""
            if blank(name) then name = "第 " .. id .. " 期" end
            local item = {
                id = id, name = clip(name, 512),
                hasMain = row.hasMain == true, current = row.current == true,
            }
            if extended then
                for _, key in ipairs({"summary", "condition"}) do
                    if valid(row[key]) and not blank(row[key]) then
                        item[key] = clip(sanitizeLine(row[key]), 512)
                    end
                end
            end
            result[#result + 1] = item
        end
    end
    return result
end

local function cloneRows(items)
    local rows = {}
    for i, row in ipairs(items) do rows[i] = copy(row) end
    return rows
end

local function detail(title, body)
    return {page = {kind = "detail", title = title, text = text(body, "详情", 2048, true)}}
end

local function arraySize(rows)
    if type(rows) ~= "table" then error("列表需要数组", 3) end
    local count = 0
    for i in pairs(rows) do
        if type(i) ~= "number" or i < 1 or i % 1 ~= 0 then error("列表只能用正整数下标", 3) end
        count = count + 1
    end
    return count
end

local function list(title, rows, onPick)
    if onPick ~= nil and type(onPick) ~= "function" then error("onPick 应为函数", 3) end
    local count = arraySize(rows)
    if count == 0 then return detail(title, "暂无可显示的项目。") end
    local display, items = {}, {}
    for i = 1, count do
        local row = rows[i]
        if type(row) ~= "table" then error("第 " .. i .. " 项缺失或格式错误", 3) end
        local label = text(row.label, "label", 128)
        local short = row.short
        if short ~= nil then text(short, "short", 7) end
        if not onPick then text(row.detail, "detail", 2048, true) end
        display[i] = {label = label, short = short}
        items[i] = copy(row)
    end
    return {page = {kind = "list", title = title, rows = display}, items = items, pick = onPick}
end

-- A catalog is one snapshot. The renderer filters it locally and returns the
-- original group and row numbers. Never serialize author fields or callbacks.
local function catalog(title, groups, onPick, movies, managementGroup)
    if type(onPick) ~= "function" then error("目录需要 onPick 函数", 3) end
    local page = {kind="catalog", title=title, groups={}, group=1, index=1, query=""}
    local items = {}
    local function optional(value, key, limit)
        if value ~= nil then return text(value, key, limit) end
    end
    for i = 1, arraySize(groups) do
        local group = groups[i]
        if type(group) ~= "table" then error("目录分类缺失或格式错误", 3) end
        local view = {label=text(group.label, "分类", 24), short=optional(group.short, "short", 7),
            empty=optional(group.empty, "empty", 128), rows={}}
        -- A shared tab must always show its list, including after re-enabling a second Mod.
        local only = managementGroup and #group.rows == 1 and group.rows[1]
        if only and only.menu and only.menu.direct then view.direct = true end
        page.groups[i], items[i] = view, {}
        for j = 1, arraySize(group.rows) do
            local row = group.rows[j]
            if type(row) ~= "table" then error("目录行缺失或格式错误", 3) end
            view.rows[j] = {
                label=text(row.label, "label", 128), short=optional(row.short, "short", 7),
                subtitle=optional(row.subtitle, "subtitle", 128), keywords=optional(row.keywords, "keywords", 1024),
                detail=text(row.detail, "detail", 2048, true), action=text(row.action, "action", 16),
                current=row.current == true,
            }
            if i == managementGroup then view.rows[j].status = row.status end
            if row.movie ~= nil then
                if not movies or not movies[row.movie] then error("目录需要有效影片编号", 3) end
                view.rows[j].movie = row.movie
            end
            if i == 1 and row.current then page.index = j end
            items[i][j] = copy(row)
        end
    end
    if not page.groups[1] then error("目录至少需要一个分类", 3) end
    return {page=page, groups=items, pick=onPick, managementGroup=managementGroup}
end

local function traceback(err)
    local message = type(err) == "string" and err or "Lua 扩展抛出了非文本错误"
    if not valid(message) then message = "Lua 扩展错误信息不是有效的 UTF-8" end
    if type(debug) == "table" and debug.traceback then return debug.traceback(message, 2) end
    return message
end

local function run(state, stage, fn, ...)
    state.stage = stage
    local ok, err = xpcall(fn, traceback, ...)
    state.stage, state.activities, state.catalog, state.destinations = nil, nil, nil, nil
    state.movies, state.movieIndex = nil, nil
    local nextFrame = state.nextFrame
    state.nextFrame = nil
    if not ok then
        state.host.log("error", state.id, err)
        return false
    end
    return true, nextFrame
end

local function canManage(host)
    return host.canManage and host.canManage() == true and host.isModEnabled ~= nil and host.setEnabled ~= nil
end

local function authorApi(state, manifest)
    local host = state.host
    local sdk = {version = "0.6.0", apiVersion = 1, Mod = {}, UI = {}, Game = {}, Log = {}}
    local mod = {id = manifest.id, name = manifest.name, version = manifest.version}
    local function requireStage(stage, operation)
        if state.stage ~= stage then error(operation .. " 不能在当前阶段调用", 3) end
    end

    function sdk.Mod.register(metadata)
        requireStage("load", "register")
        if state.registered then error("每个入口只能调用一次 register", 2) end
        if metadata ~= nil then
            if type(metadata) ~= "table" then error("register 参数应为表", 2) end
            if metadata.id ~= manifest.id or metadata.name ~= manifest.name or metadata.version ~= manifest.version then
                error("register 需要与清单匹配的 id、name 和 version", 2)
            end
            for key in pairs(metadata) do
                if key ~= "id" and key ~= "name" and key ~= "version" then
                    error("register 的未知字段 " .. tostring(key), 2)
                end
            end
        end
        state.registered = true
        return mod
    end

    function mod:onReady(fn)
        requireStage("load", "onReady")
        if self ~= mod or state.ready or type(fn) ~= "function" then error("用 mod:onReady(fn) 注册一次", 2) end
        state.ready = fn
    end

    function mod:onUnload(fn)
        requireStage("load", "onUnload")
        if self ~= mod or state.unload or type(fn) ~= "function" then error("用 mod:onUnload(fn) 最多注册一次", 2) end
        state.unload = fn
    end

    function sdk.UI.addMenu(item)
        requireStage("ready", "addMenu")
        if type(item) ~= "table" or type(item.onClick) ~= "function" then error("菜单需要 onClick 函数", 2) end
        local id = item.id
        if id == nil then id = "main" end
        checkId(id)
        if state.ids[id] then error("同一 Mod 内的菜单 id 重复 " .. id, 2) end
        if item.shortcut ~= nil then
            if item.shortcut ~= "riki" or not state.caps["ui.catalog"] or not state.caps["game.movies"] then
                error("图鉴入口 shortcut 需要 riki、ui.catalog 和 game.movies", 2)
            end
            if state.shortcut then error("一个模组只能声明一次图鉴入口", 2) end
            state.shortcut = id
        end
        local info = menuInfo(manifest, item, id)
        state.ids[id] = true
        state.menus[#state.menus + 1] = {public=info, click=item.onClick}
    end

    local function beginPage(title)
        requireStage("action", "打开页面")
        if state.nextFrame then error("一次回调只能打开一个页面", 3) end
        return text(title, "title", 128)
    end

    function sdk.UI.showList(title, rows, onPick)
        state.nextFrame = list(beginPage(title), rows, onPick)
    end

    function sdk.UI.showDetail(title, body)
        state.nextFrame = detail(beginPage(title), body)
    end

    local function need(capability)
        requireStage("action", capability)
        if not state.caps[capability] then error("清单需要声明 " .. capability, 3) end
    end

    function sdk.UI.showCatalog(title, groups, onPick)
        need("ui.catalog")
        title = beginPage(title)
        local managementGroup
        if state.id == "snow.center" and groups[#groups] and groups[#groups].manageMods then
            managementGroup = #groups
            groups = copy(groups)
            groups[managementGroup] = state.runtime:managementGroup(groups)
        end
        state.nextFrame = catalog(title, groups, onPick, state.movieIndex, managementGroup)
    end

    function sdk.UI.notify(message)
        requireStage("action", "notify")
        host.notify(text(message, "notify", 256))
    end

    function sdk.Game.getActivities()
        need("game.activities")
        if not state.activities then state.activities = snapshot(host.activities()) end
        return cloneRows(state.activities)
    end

    function sdk.Game.getCatalog()
        need("game.catalog")
        if not state.catalog then state.catalog = snapshot(host.catalog(), true) end
        return cloneRows(state.catalog)
    end

    function sdk.Game.getMovies(scope)
        need("game.movies")
        scope = scope or "pool"
        if scope ~= "pool" and scope ~= "scene" and scope ~= "all" then error("未知影片分类", 2) end
        if not state.movies then
            state.movies, state.movieIndex = {}, {}
            for _, row in ipairs(host.movies()) do
                local key = row.id
                if type(key) == "string" and #key <= 64 and key:match("^[a-z0-9_ ]+$")
                    and not state.movieIndex[key] then
                    local item = {id=key, name=text(row.name, "影片名称", 128), kind=row.kind,
                        version=row.version, pair=row.pair, source=row.source}
                    if row.kind == "scene" then
                        item.collection, item.seconds, item.sound = row.collection, row.seconds, row.sound
                        item.caption, item.keywords = row.caption, row.keywords
                    else
                        item.pool, item.poolId = text(row.pool, "招募名称", 128), row.poolId
                    end
                    state.movies[#state.movies+1], state.movieIndex[key] = item, item
                end
            end
        end
        if scope == "all" then return cloneRows(state.movies) end
        local rows = {}
        for _, m in ipairs(state.movies) do
            if (scope == "scene") == (m.kind == "scene") then rows[#rows+1] = copy(m) end
        end
        return rows
    end

    function sdk.Game.playMovie(id)
        need("game.movies")
        if not state.picking then error("请先选择影片", 2) end
        local title = beginPage("CG 鉴赏")
        if not state.movieIndex then sdk.Game.getMovies() end
        local item = state.movieIndex[id]
        if not item then error("影片编号不在本机目录中", 2) end
        state.nextFrame = {page={kind="movie", title=title, movie=id, text=item.name}}
    end

    function sdk.Game.getDestinations()
        need("game.navigation")
        if not state.destinations then
            state.destinations = {}
            for _, row in ipairs(host.destinations()) do
                checkId(row.id)
                state.destinations[#state.destinations + 1] = {id=row.id, label=text(row.label, "入口", 128)}
            end
        end
        return cloneRows(state.destinations)
    end

    function sdk.Game.navigate(key, id)
        need("game.navigation")
        if not state.picking then error("仅在用户确认选择后可导航", 2) end
        if state.nextFrame then error("一次回调只能打开一个页面", 2) end
        checkId(key)
        if key == "season" then
            if type(id) ~= "number" or not math.tointeger(id) or id < 1 then error("需要有效期号", 2) end
        elseif id ~= nil then
            error("只有 season 接受期号", 2)
        end
        state.nextFrame = {route=key, id=id}
    end

    function sdk.Mod.canManage()
        need("ui.catalog")
        return state.id == "snow.center" and canManage(host) == true
    end

    function sdk.Mod.openManager()
        if not sdk.Mod.canManage() or not state.picking then error("模组管理不可用", 2) end
        beginPage("模组管理")
        state.nextFrame = {management=true}
    end

    function sdk.Mod.getMenus()
        need("ui.catalog")
        local result = {}
        for _, item in ipairs(state.runtime.menus) do
            if item.owner ~= state then
                result[#result + 1] = copy(item.public)
            end
        end
        return result
    end

    function sdk.UI.openMenu(modId, menuId)
        need("ui.catalog")
        if not state.picking then error("请先选择入口", 2) end
        if state.nextFrame then error("一次回调只能打开一个页面", 2) end
        for _, item in ipairs(state.runtime.menus) do
            if item.owner ~= state and item.public.modId == modId and item.public.id == menuId then
                state.nextFrame = {link=item}
                return
            end
        end
        error("菜单入口不可用", 2)
    end

    for _, level in ipairs({"info", "warn", "error"}) do
        sdk.Log[level] = function(message)
            if not valid(message) then error("日志需要 UTF-8 字符串", 2) end
            host.log(level, state.id, clip(message, 2048))
        end
    end
    return sdk
end

-- This is a convenience boundary for trusted local scripts, not a security sandbox.
local function environment(sdk)
    local env = {
        assert=assert, error=error, ipairs=ipairs, next=next, pairs=pairs, pcall=pcall, select=select,
        tonumber=tonumber, tostring=tostring, type=type, xpcall=xpcall,
        math=copy(math), string=copy(string), table=copy(table), utf8=copy(utf8),
    }
    env.math.randomseed, env.string.dump = nil, nil
    env.print = function(...)
        local parts = {}
        for i = 1, select("#", ...) do parts[i] = tostring(select(i, ...)) end
        sdk.Log.info(table.concat(parts, "\t"))
    end
    return env
end

local function enabled(host, id)
    return id == "snow.center" or not host.isModEnabled or host.isModEnabled(id) ~= false
end

local function supported(host, entry)
    if not enabled(host, entry.manifest.id) then return false end
    for _, cap in ipairs(entry.manifest.capabilities) do
        if not host.has(cap) then return false end
    end
    return true
end

local function mount(runtime, entry)
    local manifest = entry.manifest
    local host = runtime.host
    local state = {runtime=runtime, host=host, id=manifest.id, caps={}, ids={}, menus={}}
    for _, cap in ipairs(manifest.capabilities) do state.caps[cap] = true end
    local sdk = authorApi(state, manifest)
    local ok = run(state, "load", entry.loader, environment(sdk), sdk)
    if ok and not state.ready then
        host.log("error", state.id, "入口需要 SDK.Mod.register() 和 mod:onReady(fn)")
        ok = false
    end
    if ok then ok = run(state, "ready", state.ready) end
    if ok and #state.menus == 0 then
        host.log("error", state.id, "onReady 没有注册任何菜单")
        ok = false
    end
    if ok then return state end
    if state.unload then run(state, "unload", state.unload) end
    return false
end

function Runtime.new(host)
    return setmetatable({host = host, entries = {}, ids = {}}, Runtime)
end

function Runtime:add(manifest, loader)
    assert(manifest.api == 1, "不兼容的 SDK 接口版本")
    assert(not self.ids[manifest.id], "重复的 Mod ID " .. manifest.id)
    self.ids[manifest.id] = true
    self.entries[#self.entries + 1] = {manifest = manifest, loader = loader}
end

function Runtime:available(modId)
    for _, entry in ipairs(self.entries) do
        if (not modId or modId == entry.manifest.id) and entry.state ~= false and supported(self.host, entry) then return true end
    end
    return false
end

function Runtime:reset()
    self.ticket, self.menus, self.origin = nil, nil, nil
    for i = #self.entries, 1, -1 do
        local entry = self.entries[i]
        local state = entry.state
        entry.state = nil
        if state and state.unload then run(state, "unload", state.unload) end
    end
end

local function choose(frame, index, group)
    local state, fn = frame.owner, frame.pick
    local row = group and frame.groups[group][index] or frame.items[index]
    if frame.root then
        state, fn = row.owner, row.click
    elseif not fn then
        return detail(row.label, row.detail)
    end
    local ok, child
    if frame.root then
        ok, child = run(state, "action", fn)
    else
        state.picking = true
        if group then
            ok, child = run(state, "action", fn, copy(row), index, group)
        else
            ok, child = run(state, "action", fn, row, index)
        end
        state.picking = nil
    end
    if not ok then
        state.host.notify("扩展「" .. state.id .. "」发生错误，请查看日志。")
    elseif child then
        if child.link then
            local cursor = frame
            while cursor do
                if cursor.owner == child.link.owner then
                    state.host.notify("此扩展已打开，请返回上一级。")
                    return
                end
                cursor = cursor.parent
            end
            return choose({root=true, items={child.link}}, 1)
        end
        child.owner = state
        return child
    end
end

local function resolve(frame, result)
    if frame.items and frame.items[result] then
        frame.page.index = result
        return result
    end
    if not frame.groups or type(result) ~= "table" then return end
    local group, index, query = result.group, result.index, result.query or ""
    if not frame.groups[group] or not valid(query) or utf8.len(query) > 64 or sanitizeLine(query) ~= query then return end
    if result.direct then
        local target = frame.page.groups[result.direct]
        if not target or not target.direct then return end
        -- Keep the source tab and search, including a search with no matching rows.
        frame.page.group, frame.page.index, frame.page.query = group, frame.groups[group][index] and index or 1, query
        return 1, result.direct
    end
    if not frame.groups[group][index] then return end
    frame.page.group, frame.page.index, frame.page.query = group, index, query
    return index, group
end

-- Only the host creates these rows. The management action never calls onClick.
function Runtime:managementGroup(groups)
    local rows, locations = {}, {}
    local writable = canManage(self.host)
    for _, group in ipairs(groups or {}) do
        for _, item in ipairs(group.rows) do
            if item.menu then
                local id = item.menu.modId
                locations[id] = locations[id] or {}
                local direct = item.menu.direct and #group.rows == 1
                table.insert(locations[id], direct and "单机中心 › " .. group.label or group.label .. " › " .. item.label)
                if item.menu.shortcut == "riki" then
                    table.insert(locations[id], "图鉴首页 › " .. item.label)
                end
            end
        end
    end
    for _, entry in ipairs(self.entries) do
        local m = entry.manifest
        if m.id ~= "snow.center" then
            local active = enabled(self.host, m.id)
            local status, note = "已停用", "启用后恢复此模组的功能入口。"
            if active then
                if entry.state == false then
                    status, note = "加载失败", "请检查模组日志，修复后可停用再启用。"
                elseif not entry.state or (groups and not locations[m.id]) then
                    status, note = "暂不可用", "当前环境缺少此模组所需的能力。"
                else
                    status = "已启用"
                    note = locations[m.id] and table.concat(locations[m.id], "\n") or "功能入口已按模组设置加载。"
                end
            end
            for _, cap in ipairs(m.capabilities) do
                if cap == "game.poolMovies" then note = note .. "\n卡池播放设置在下次进入招募时生效。" end
            end
            if not writable then note = note .. "\n当前环境只支持查看模组信息。" end
            rows[#rows+1] = {entry=entry, active=active, writable=writable,
                label=m.name, status=status, subtitle=status .. " · v" .. clip(m.version, 64),
                keywords=m.id .. " " .. status, detail=clip(note, 1900) .. "\n" .. m.id,
                action=not writable and "查看信息" or active and "停用模组" or "启用模组"}
        end
    end
    return {label="模组", rows=rows, empty="没有可管理的模组"}
end

-- API 1 centers built against earlier SDKs can still request a separate page.
local function manager(self, parent, selected, query)
    local group = self:managementGroup()
    group.label = "模组管理"
    local frame = catalog("模组", {group}, function() end, nil, 1)
    frame.management, frame.parent, frame.owner = true, parent, parent.owner
    frame.page.index, frame.page.query = selected or 1, query or ""
    return frame
end

local function toggle(self, frame, index)
    local row = frame.groups[frame.managementGroup][index]
    if not row.writable or not canManage(self.host) then
        local info = detail(row.label, row.subtitle .. "\n\n" .. row.detail)
        info.parent = frame
        return info
    end
    local entry = row.entry
    local id = entry.manifest.id
    -- Honor the action shown on this page even if preferences changed in the meantime.
    local nextValue = not row.active
    local ok, changed = pcall(self.host.setEnabled, id, nextValue)
    if not ok or not changed or enabled(self.host, id) ~= nextValue then
        self.host.notify("模组状态保存失败，请重试。")
        return frame
    end
    if not nextValue and entry.state and entry.state.unload then
        run(entry.state, "unload", entry.state.unload)
    end
    entry.state = nil
    self.host.log("info", id, nextValue and "enabled" or "disabled")
    -- A Mod can own several categories. Rebuild both snapshots, then locate
    -- management by its new index instead of reusing a stale tab number.
    local root, target = self:collect("snow.center")
    local fresh = target and choose(root, target)
    if not fresh or not fresh.groups then return end
    local previous = frame.management and frame.parent or frame
    fresh.parent = previous.parent and root or nil
    root.page.index = target
    if fresh.managementGroup then
        fresh.page.group, fresh.page.index, fresh.page.query = fresh.managementGroup, index, frame.page.query
        if frame.page.simpleGroup then fresh.page.simple, fresh.page.simpleGroup = true, fresh.managementGroup end
        return fresh
    end
    fresh.page.group, fresh.page.index, fresh.page.query = previous.page.group, previous.page.index, previous.page.query
    return manager(self, fresh, index, frame.page.query)
end

-- Each presented page has exactly one valid reply. Going back restores the
-- previous view without rerunning the callback or requerying the game.
local function show(self, frame, back, direct)
    local ticket = {}
    self.ticket = ticket
    local function reply(result, exitAll)
        if self.ticket ~= ticket then return false end
        self.ticket = nil
        if exitAll == true then
            self.origin = nil
            return true
        end
        if result == nil then
            if frame.parent then show(self, frame.parent, back) else back() end
            return true
        end
        local index, group = resolve(frame, result)
        if not index then
            self.host.notify("请选择有效项目。")
            show(self, frame, back)
            return true
        end
        if group and frame.managementGroup == group then
            local refreshed = toggle(self, frame, index)
            if refreshed then show(self, refreshed, back) else back() end
            return true
        end
        local child = choose(frame, index, group)
        if child and child.management then child = manager(self, frame) end
        if child and child.route then
            -- A native destination can open a list immediately. Capture the
            -- accepted page before dispatch, then consume it at most once.
            if self.host.keepOrigin then self.origin = {frame=frame, back=back} end
            local ok, accepted, reason = pcall(self.host.navigate, child.route, child.id)
            if ok and accepted == true then return true end
            self.origin = nil
            if not ok then self.host.log("error", child.owner.id, tostring(accepted)) end
            self.host.notify(ok and reason or "当前入口暂不可用，请重新打开。")
            child = nil
        end
        if child then child.parent = frame end
        show(self, child or frame, back)
        return true
    end
    if direct then
        local page = frame.page
        return reply({group=page.group, index=page.index, query=page.query, direct=direct})
    end
    -- Only the bundled center can identify a season. Keep the lookup out of
    -- the page, its serialized preview and all callbacks exposed to authors.
    local seasonAt
    if self.host.keepOrigin and frame.groups and frame.owner and frame.owner.id == "snow.center" then
        seasonAt = function(group, index, navigate)
            if navigate and not frame.owner.caps["game.navigation"] then return end
            local row = frame.groups[group] and frame.groups[group][index]
            if row and row.key == "season" then return row.season end
        end
    end
    local ok, result
    if seasonAt then ok, result = pcall(self.host.present, frame.page, reply, seasonAt)
    else ok, result = pcall(self.host.present, frame.page, reply) end
    if (not ok or result == false) and self.ticket == ticket then
        self.ticket = nil
        self.host.log("error", "sdk", ok and "宿主未能打开页面" or tostring(result))
        if frame.page.kind == "movie" and frame.parent then
            self.host.notify("当前无法播放，已返回片库。")
            return show(self, frame.parent, back)
        end
        back()
        return false
    end
    return true
end

function Runtime:resume(group)
    local origin = self.origin
    if not origin or self.ticket then return false end
    self.origin = nil
    local page = origin.frame.page
    if page.groups and group and page.groups[group] and group ~= page.group then
        if page.groups[group].direct then return show(self, origin.frame, origin.back, group) end
        page.group, page.index, page.query = group, nil, ""
    end
    return show(self, origin.frame, origin.back)
end

-- Only movie catalogs are eligible on the game's archive screen. Never
-- initialize the center or an unrelated gameplay Mod just to draw a shortcut.
local function movieCatalog(entry)
    local movies, catalogUI = false, false
    for _, cap in ipairs(entry.manifest.capabilities) do
        if cap == "game.movies" then movies = true end
        if cap == "ui.catalog" then catalogUI = true end
    end
    return movies and catalogUI
end

function Runtime:collect(modId, menuId, shortcut)
    local items, rows, target = {}, {}
    self.menus = items
    local bound = {}
    for _, entry in ipairs(self.entries) do
        if (not shortcut or movieCatalog(entry)) and supported(self.host, entry) then
            if entry.state == nil then entry.state = mount(self, entry) end
            if entry.state then
                for _, menu in ipairs(entry.state.menus) do
                    local public = menu.public
                    if public.shortcut then
                        if bound[public.shortcut] then
                            public = copy(public)
                            public.shortcut = nil
                        else
                            bound[public.shortcut] = true
                        end
                    end
                    if not shortcut or public.shortcut == shortcut then
                        items[#items + 1] = {owner=entry.state, click=menu.click, public=public}
                        rows[#rows + 1] = {label=public.title, short=public.short}
                        if modId == public.modId and public.id == (menuId or "main") then target = #items end
                    end
                end
            end
        end
    end
    local root = {root=true, items=items, page={kind="list", title="扩展功能", rows=rows}}
    return root, target
end

function Runtime:open(onBack, modId, menuId, shortcut)
    self.ticket, self.origin = nil, nil
    local back = onBack or function() end
    local root, target = self:collect(modId, menuId, shortcut)
    if modId then
        if not target then return false end
        local page = choose(root, target)
        if not page then return false end
        return show(self, page, back)
    end
    if #root.items == 0 then
        self.host.notify("当前没有可用的模组。")
        back()
        return false
    end
    return show(self, root, back)
end

return Runtime
