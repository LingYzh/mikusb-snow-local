-- Shared native pages for local selectors and SDK menus.
local function canDrawPages()
    return modHost.noCanvas ~= login and NewObject and UE4.UImage and UE4.UWidgetLayoutLibrary
end

local function sourcePage()
    local origin = modRuntime and modRuntime.origin
    return origin and origin.frame.page
end

function menu.ReturnToSource(group)
    if not atHome() or pending or menu.ScreenBusy() or UI.IsOpen("MessageBox") then return end
    if sourcePage() then
        -- A committed season change invalidates the old snapshot's current
        -- marker and conditions. The center must read fresh data in that case.
        local changed = modHost.originSeason and DLC_Logic
            and me:GetAttribute(DLC_Logic.nGID,DLC_Logic.ActId) ~= modHost.originSeason
        if not changed and modRuntime:resume(group) then return true end
    end
    return menu.Open()
end

local function asPage(source,nav)
    local title = source.title:gsub(" · 选择后点确定$","")
    local rows = {}
    for i, row in ipairs(source.rows or {}) do
        local detail = type(row.detail) == "string" and row.detail or ""
        local level = source.native and row.levelPicture or nil
        local action = source.native and row.actionText or nil
        rows[i] = {label=row.label,short=row.short,detail=detail,levelPicture=level,
            keywords=detail,action=action or (row.summary and "查看进度" or "确定")}
    end
    local fromPeriod = title:match("^第 %d+ 期 DLC$")
    return {title=title, brand=nav and nav.title or "单机中心", group=1,
        groups={{label=title,rows=rows}},nav=nav, list=true,article=source.text,
        index=source.index or 1, query=source.query or "",backLabel="返回上一级",
        hint=fromPeriod and "搜索本期内容" or "搜索名称或关键词"}
end

-- Keep reports, progress and long receipts on the same surface. Actual
-- spending, claiming and switching retain their explicit confirmation.
function menu.ShowReport(title, text, again, action)
    if not canDrawPages() then return false end
    local source = sourcePage()
    if not text:find("%S") then text = "暂无进度信息。可以刷新状态，或返回菜单稍后再看。" end
    local page = asPage({title=title,text=text},source and source.groups and source)
    page.backLabel,page.report = "返回菜单",action
    page.fallback = function() prompt(text,again,menu.ReturnToSource,action,"返回菜单") end
    return modHost.presentCatalog(page,function(result,exitAll,jump)
        if exitAll then
            if modRuntime then modRuntime.origin = nil end
        elseif result then
            again()
        else
            menu.ReturnToSource(jump)
        end
    end)
end

-- SDK list selection is still an original, one-based index. Only the host
-- remembers the filter, so callbacks never see renderer state or widgets.
function modHost.presentPage(source, finish)
    if not canDrawPages() then return false end
    local page = asPage(source)
    local function back() finish(nil) end
    page.fallback = function()
        if page.article then prompt(source.title .. "\n\n" .. source.text,back,back,"确定","返回")
        else chooseScreen(source.title,source.rows,function(index) finish(index) end,back) end
    end
    return modHost.presentCatalog(page,function(result,exitAll)
        if result then source.query = result.query end
        finish(result and result.index,exitAll)
    end)
end

-- DLC contents, stages, trials, offline play and the classic menu all share
-- this boundary. The actual game screens they open remain unchanged.
function menu.Choose(title, rows, onPick, onBack)
    if not rows or #rows == 0 then return chooseScreen(title,rows,onPick,onBack) end
    local source = sourcePage()
    if source and (onBack == menu.Open or (DLC_Logic and onBack == DLC_Logic.OpenOfflineHistory)) then
        onBack = menu.ReturnToSource
    end
    local function original() return chooseScreen(title,rows,onPick,onBack) end
    if not canDrawPages() then return original() end
    if source and not onBack then onBack = menu.ReturnToSource end
    local page = asPage({title=title,rows=rows,native=true},source and source.groups and source)
    page.fallback = original
    return modHost.presentCatalog(page,function(result,exitAll,jump)
        if exitAll then
            if modRuntime then modRuntime.origin = nil end
        elseif jump then
            menu.ReturnToSource(jump)
        elseif result then
            onPick(result.index,rows[result.index])
        elseif onBack then
            onBack()
        end
    end)
end
