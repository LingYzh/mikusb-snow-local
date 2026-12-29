-- One native Screen per visit. Local pages share its canvas and controls.
-- The stock fallback keeps its original one-shot Screen callbacks.
local catalogInstance
local pageSize = 12

local function closeOwn(name, widget)
    -- GetUI returns the newest instance by name. A game-owned filter may
    -- temporarily cover this window while a request is in flight.
    if not widget or not IsValid(widget) then return end
    if (UI.tbWidget and UI.tbWidget[widget.pIndex] == widget) or UI.GetUI(name) == widget then
        UI.Close(widget)
    end
end

local function forget(view)
    if catalogInstance == view then catalogInstance = nil end
    view.reply, view.seasonAt = nil, nil
    if view.player then view.player.close() end
    local field = view.field
    if field then
        -- One summary per editor, never the query or individual key events.
        if field.mode and not field.reported then
            field.reported = true
            modHost.log("info","center.input",string.format("focusSeen=%d edited=%d enter=%d",
                field.observedFocus and 1 or 0,field.edited and 1 or 0,field.committed and 1 or 0))
        end
        field.dispose()
    end
end

function menu.CloseModCatalog()
    local view = catalogInstance
    if not view then return end
    forget(view)
    closeOwn("Edit", view.edit)
    closeOwn("MessageBox", view.detail)
    closeOwn("Screen", view.screen)
end

function menu.CanSwap()
    local view = catalogInstance
    return view and view.swapping and UI.GetUI("Screen") == view.screen
end

-- Defer out of the button delegate just as the game does. Keep the old
-- frame visible until its successor is drawn. Only a response to this
-- particular request can resume the hand-off after an asynchronous query.
local function bindCanvas(view, reply)
    local screen = view.screen
    view.reply = reply
    local function closed() forget(view) end
    screen.FunCancel, screen.FunClose = closed, closed
    -- Stack reactivation calls OnOpen with no filter parameters. This
    -- instance already has its complete canvas and never needs a new grid.
    function screen:OnOpen()
        if catalogInstance ~= view then return end
        if self.StopAllAnimations then self:StopAllAnimations() end
        if view.field.resume then view.field.resume() end
    end
    local function transition(fn, ...)
        if catalogInstance ~= view then return end
        if not modHost.atSource(view.riki) or UI.GetUI("Screen") ~= screen or UI.IsOpen("MessageBox") or UI.IsOpen("Edit") then
            return menu.CloseModCatalog()
        end
        view.swapping = true
        local ok, reason = pcall(fn, ...)
        view.swapping = false
        if not ok then modHost.log("error","center.page",tostring(reason)) end
        if catalogInstance ~= view then return end
        if not ok then
            menu.CloseModCatalog()
            modHost.notify("页面暂时无法打开，请重新进入单机中心。")
        elseif pending then
            pending.resume = transition
            view.busy(true)
        elseif not view.reply then
            -- Root exit, gameplay, or a destination outside the local menu.
            menu.CloseModCatalog()
        end
    end
    function view.dispatch(result, exitAll, jump)
        if not view.active() or not view.reply then return end
        local respond = view.reply
        view.reply, view.locked = nil, true
        UE4.Timer.NextFrame(function() transition(respond, result, exitAll, jump) end)
    end
    function view.dismiss()
        if catalogInstance == view and pending and pending.resume == transition
            and UI.GetUI("Screen") == screen and not UI.IsOpen("MessageBox") then
            if modRuntime then modRuntime.origin = nil end
            menu.CloseModCatalog()
        end
    end
end

function modHost.presentMovie(page, reply)
    if not menu.CanSwap() then return false end
    local view = catalogInstance
    if not view.playMovie or not view.playMovie(page.movie) then return false end
    view.reply, view.locked = reply, false
    return true
end

local function mountCatalog(view, page)
    local screen = view.screen
    local groups = screen.tbList[1].UI
    local function extra()
        return screen:AddTab({rule=1, tbRule={}}, 0).UI
    end
    local tools, results, summary = extra(), extra(), extra()
    local group, query = page.group, page.query
    local current, selected, offset
    local matches = {}
    local active = view.active
    local function onSelect(list, action)
        list.ParentUI = {OnTabClick = function(_, _, _, data)
            local item = list.tbList[data.idx]
            -- A queued click may belong to an old child of this same WrapBox.
            if item and item.Data == data and active() then action(data.idx) end
        end}
    end
    local function populate(list, title, buttons, focus, action)
        list:ManualSet({nPage=0, rule=1, tbRule=buttons, tbCurSort={focus or 0,false}})
        setLiteral(list.TxtLevelSelect, title)
        onSelect(list, action)
    end
    local function mark(list, before, after)
        if before == after then return end
        if before then list.tbList[before]:SetState(0) end
        if after then list.tbList[after]:SetState(2) end
    end
    local function item()
        return page.groups[group].rows[view.index]
    end
    local function showSummary()
        local row = item()
        if screen.BtnOk.SetIsEnabled then screen.BtnOk:SetIsEnabled(row ~= nil) end
        if not row then
            setLiteral(summary.TxtLevelSelect, query ~= "" and "没有匹配的结果 · 请清空搜索或换个关键词"
                or page.groups[group].empty or "暂无可用内容")
            return
        end
        local title = shorten(row.label, 23) .. (row.current and "（当前期）" or "")
        setLiteral(summary.TxtLevelSelect, title .. "   ·   确定后 " .. row.action .. "\n" .. catalogSummary(row))
    end
    local function detail()
        showCatalogDetail(view, item())
    end
    local draw
    local function filter(value, preferred)
        query, current, matches = value, nil, {}
        local key = normalizeFilter(value)
        local focus
        for i, row in ipairs(page.groups[group].rows) do
            if row.current then current = i end
            if matchesFilter(row, key) then
                matches[#matches + 1] = i
                if i == preferred or (not preferred and key == "" and row.current) then focus = #matches end
            end
        end
        draw(focus or 1)
    end
    local function search()
        view.edit = searchCatalog(query, function(value)
            if active() and value ~= query then filter(value) end
        end)
    end
    local function clear() filter("") end
    local function choose(pos)
        mark(results, selected, pos)
        selected, view.index = pos, matches[offset+pos]
        showSummary()
    end
    draw = function(focus)
        local section = page.groups[group]
        offset = ((focus - 1) // pageSize) * pageSize
        view.index = matches[focus]
        selected = view.index and focus - offset or nil
        local options, callbacks = {}, {}
        local function tool(name, fn)
            local i = #options + 1
            options[i], callbacks[i] = {name, i}, fn
        end
        tool("搜索", search)
        if query ~= "" then tool("清空", clear) end
        if current then tool("当前期", function() filter("", current) end) end
        if offset > 0 then tool("上一页", function() draw(offset - pageSize + 1) end) end
        if offset + pageSize < #matches then tool("下一页", function() draw(offset + pageSize + 1) end) end
        if view.index then tool("详情", detail) end
        populate(tools, "查找与浏览", options, 0, function(i) callbacks[i]() end)
        local buttons = {}
        for i = offset + 1, math.min(offset + pageSize, #matches) do
            local row = section.rows[matches[i]]
            buttons[#buttons + 1] = {row.short or shorten(row.label, 7), matches[i]}
        end
        local heading = query == "" and section.label or "搜索结果 · " .. shorten(query, 18)
        if #matches > pageSize then
            heading = heading .. string.format("    第 %d / %d 页", offset // pageSize + 1, math.ceil(#matches / pageSize))
        end
        populate(results, heading .. "    " .. #matches .. " 项", buttons, selected, choose)
        showSummary()
    end
    mark(groups, nil, group)
    onSelect(groups, function(i)
        if group == i then return end
        mark(groups, group, i)
        group = i
        filter("")
    end)
    filter(query, page.index)
    screen.CanEsc = function()
        if query ~= "" then return clear end
        return true
    end
    BtnAddEvent(screen.BtnOk, function()
        if not active() or not item() then return end
        view.result = {group=group, index=view.index, query=query}
        screen.tbOld.tbSort = {group, false}
        screen.bConfirm = true
        UI.Close(screen)
    end, true)
    local title = groups.TxtLevelSelect
    local mode = title.ManualSetText and "manual" or "plain"
    if title.GetText and tostring(title:GetText()) == "ui." .. page.title then mode = "key" end
    modHost.log("info", "center.native", "open title=" .. mode .. " rows=" .. #matches)
end

function modHost.presentCatalog(page, reply, seasonAt)
    if menu.CanSwap() then
        local view = catalogInstance
        view.seasonAt = seasonAt
        view.busy(false)
        view.show(page)
        view.reply, view.locked = reply, false
        return view.screen
    end
    if page.simple then return nativeCatalog(page, reply) end
    local view = {seasonAt=seasonAt, riki=modHost.riki}
    local function picked(group)
        if catalogInstance == view then catalogInstance = nil end
        if view.result then return reply(view.result) end
        page.simple, page.simpleGroup = true, group
        nativeCatalog(page, reply)
    end
    local function back()
        if catalogInstance == view then catalogInstance = nil end
        reply(nil,view.exitAll,view.jump)
    end
    local screen
    if view.riki then
        -- This is a gallery-only child of the archive. Don't relax the lobby
        -- guard on the regular game and local server menus.
        if modHost.noCanvas == login then return false end
        page.backLabel = "返回图鉴"
        screen = UI.Open("Screen", {tbSort={rule=1,sDesc=page.title,tbRule={{page.title,1}}}},
            {tbSort={0,false}}, back, back)
    else
        screen = chooseScreen(page.title, page.groups, picked, back)
    end
    if not screen then return false end
    view.screen, catalogInstance = screen, view
    if not page.list and (not screen.AddTab or not screen.tbList or not screen.tbList[1].UI.ManualSet) then
        if view.riki then
            screen.FunCancel, screen.FunClose = nil, nil
            menu.CloseModCatalog()
            return false
        end
        page.simple = true
        return true
    end
    view.active = function()
        return not view.locked and catalogInstance == view and menu.Ready() and UI.GetUI("Screen") == screen
            and (not view.riki or modHost.atSource(view.riki))
            and not UI.IsOpen("Edit") and not UI.IsOpen("MessageBox") and not UI.IsOpen("ItemInfo")
            and not UI.IsOpen("Gacha") and not (UI.tbLoadingQueue and UI.tbLoadingQueue.gacha)
    end
    if modHost.noCanvas ~= login then
        local built, custom = pcall(mountCustomCatalog, view, page)
        if built and custom then
            bindCanvas(view, reply)
            return screen
        end
        if view.field then
            view.field.dispose()
            view.field = nil
        end
        if view.canvas then
            view.canvas.detach()
            view.canvas = nil
        end
        if not built then modHost.log("warn", "center.canvas", tostring(custom)) end
        if view.riki then
            screen.FunCancel, screen.FunClose = nil, nil
            menu.CloseModCatalog()
            return false
        end
        modHost.noCanvas = login
    end
    if page.list then
        screen.FunCancel, screen.FunClose = nil, nil
        menu.CloseModCatalog()
        later(page.fallback)
        return true
    end
    local ok, message = pcall(mountCatalog, view, page)
    if not ok then
        modHost.log("warn", "center.native", tostring(message))
        -- If a client has a different Screen class, discard only the window
        -- we just opened. Never dispatch an incomplete selection.
        screen.FunCancel, screen.FunClose = nil, nil
        menu.CloseModCatalog()
        later(function() nativeCatalog(page, reply) end)
    end
    return true
end
