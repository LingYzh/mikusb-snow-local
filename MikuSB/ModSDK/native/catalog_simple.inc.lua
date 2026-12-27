-- Search is shared by the native catalog and the older single-row picker.
local chooseScreen = menu and menu.Choose
modHost.stockList = chooseScreen
local function normalizeFilter(value)
    return (value:lower():gsub("%s", ""):gsub("　", ""):gsub("\239\188[\144-\153]",
        function(ch) return string.char(ch:byte(3) - 96) end))
end

local function matchesFilter(row, query)
    if query == "" then return true end
    local number = query:gsub("^第", ""):gsub("期$", "")
    if number:match("^%d+$") then
        local period = normalizeFilter(row.label):match("^第(%d+)期")
            or normalizeFilter(row.short or ""):match("^第(%d+)期")
        if period then return tonumber(period) == tonumber(number) end
    end
    local haystack = row.label .. (row.short or "") .. (row.keywords or "")
    return normalizeFilter(haystack):find(query, 1, true) ~= nil
end

local function shorten(s, limit)
    if utf8.len(s) <= limit then return s end
    return s:sub(1, utf8.offset(s, limit) - 1) .. "…"
end

-- Keep whole feature names together. Full descriptions remain available.
local function catalogSummary(row)
    local note = row.subtitle or row.detail:match("^[^\r\n]+") or ""
    if utf8.len(note) <= 40 then return note end
    local last = 0
    while true do
        local sep = note:find(" · ", last + 1, true)
        if not sep or utf8.len(note:sub(1,sep-1)) > 40 then break end
        last = sep
    end
    return last > 1 and note:sub(1,last-1) or shorten(note,40)
end

local function showCatalogDetail(view, row)
    if not row then return end
    local text = row.label .. (row.current and "（当前期）" or "") .. "\n"
        .. (row.subtitle and row.subtitle .. "\n" or "") .. row.detail .. "\n\n确定后 · " .. row.action
    view.detail = UI.Open("MessageBox", text, nil, nil, false, true, nil, "知道了", "返回")
end

local function searchCatalog(initial, onResult)
    local epoch, handled = login, false
    local function done(value)
        if handled or epoch ~= login then return end
        handled = true
        later(function()
            if epoch == login and modHost.has("ui.menu") then onResult(value) end
        end)
    end
    local function cancel() done(initial) end
    local function submit(value, widget)
        if handled or epoch ~= login then return end
        if type(value) ~= "string" or not utf8.len(value) or utf8.len(value) > 64 then
            return UI.ShowTip("搜索词最多 64 个字。")
        end
        done(value)
        UI.Close(widget)
    end
    if UI.IsOpen("Edit") then return cancel() end
    local ok, edit
    if UI.OpenByType and UE4.EUIType and UE4.EUIType.Child then
        ok, edit = pcall(UI.OpenByType, "Edit", UE4.EUIType.Child, 3, cancel, submit)
    else
        ok, edit = pcall(UI.Open, "Edit", 3, cancel, submit)
    end
    if not ok or not edit then
        UI.ShowTip("当前不能打开输入框，可以从列表选择。")
        return cancel()
    end
    -- The borrowed search dialog already has its mode and callbacks.
    -- Re-activating the game stack supplies no arguments to Edit:OnOpen.
    function edit:OnOpen() end
    local previous = edit.OnClose
    edit.OnClose = function(self, ...)
        cancel()
        if previous then return previous(self, ...) end
    end
    local box = edit.EditNameTxt
    if edit.BG then setLiteral(edit.BG.TxtPopupTips or edit.BG, "单机中心") end
    if edit.TxtTitle then setLiteral(edit.TxtTitle, "搜索") end
    box:SetHintText("期号或名称，留空清除搜索")
    box:SetMaxInputNum(64)
    box.bCanInputSpace = true
    box:SetText(initial)
    return edit
end

local function nativeCatalog(page, reply)
    local epoch = login
    local function ready()
        return epoch == login and modHost.has("ui.menu") and not UI.IsOpen("Screen")
            and not UI.IsOpen("MessageBox") and not UI.IsOpen("Edit")
    end
    if not ready() then return false end
    page.simple = true
    local home, group
    local function choose(title, rows, pick, back)
        if not ready() then return false end
        local handled = false
        local function handle(fn, ...)
            if handled or not ready() then return end
            handled = true
            fn(...)
        end
        chooseScreen(title, rows, function(...) handle(pick, ...) end, function() handle(back) end)
        return UI.IsOpen("Screen") == true
    end
    home = function()
        return choose(page.title, page.groups, function(i) group(i, "") end, function() reply(nil) end)
    end
    group = function(i, query)
        local category = page.groups[i]
        local rows = {{label=query == "" and "搜索期号或名称" or "更改搜索 · " .. query, short="搜索"}}
        local key = normalizeFilter(query)
        if key ~= "" then rows[2] = {label="清空搜索", clear=true} end
        for j, item in ipairs(category.rows) do
            if matchesFilter(item, key) then
                rows[#rows+1] = {index=j, label=item.label, short=item.short}
            end
        end
        local function again() return group(i, query) end
        local title = category.label
        if not rows[#rows].index then
            title = key ~= "" and "没有匹配的结果" or category.empty or "暂无可用内容"
        end
        return choose(title, rows, function(pos, row)
            if pos == 1 then return searchCatalog(query, function(q) group(i, q) end) end
            if row.clear then return group(i, "") end
            local item = category.rows[row.index]
            local message = item.label .. "\n" .. (item.subtitle and item.subtitle .. "\n" or "") .. item.detail
            prompt(message, function()
                if ready() then
                    page.simpleGroup = i
                    reply({group=i, index=row.index, query=query})
                end
            end, again, item.action, "返回")
        end, home)
    end
    if page.simpleGroup then return group(page.simpleGroup, page.query) end
    return home()
end
