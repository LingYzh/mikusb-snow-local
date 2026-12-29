-- The stock Screen supplies the game's focus, back handling and lifetime.
-- Only this window gets our own canvas controls. Neither the widget blueprint
-- nor the shared filter, localization or navigation tables are modified.
local function mountCustomCatalog(view, page)
    local screen, active = view.screen, view.active
    if not NewObject then return false end
    local template = screen.tbList[1].UI.tbList[1]
    local kit = makeCanvas(screen, template and template.untext)
    if not kit then
        modHost.log("warn", "center.canvas", "missing canvas parent")
        return false
    end
    view.canvas = kit
    local group, query = page.group, page.query
    local matches, offset, selected, current
    local capacity = 24
    local section = function() return page.groups[group] end
    local function selectedRow() return section().rows[selected] end
    local filter, draw, drawTabs
    local function updateSearch(value)
        if active() and value ~= query then filter(value) end
    end
    local field = mountSearch(screen, query, updateSearch, updateSearch)
    if not field then error("inline field unavailable") end
    view.field = field
    local function button(x,y,w,h,px,text,click)
        return kit.button(x,y,w,h,px,text,function()
            if active() then click() end
        end)
    end
    local function close(exitAll, jump)
        view.dispatch(nil, exitAll == true, jump)
    end
    local function accept()
        if not page.report and not selectedRow() then return end
        view.dispatch({group=group, index=selected, query=query})
    end
    local function clear()
        if not active() then return end
        field.set("")
        filter("")
    end
    local reading, read, backKey
    local function leaveReader()
        reading = false
        read.reset()
        kit.switch("list")
        backKey.name(page.backLabel or "返回")
        screen:SetFocus()
    end
    local function back()
        if reading and read.stepBack() then return end
        if reading and not page.article then
            leaveReader()
        else
            close(false)
        end
    end
    local function changeGroup(index)
        if page.nav then return close(false,index) end
        if page.article then return end
        if page.groups[index].direct then
            return view.dispatch({direct=index,group=group,index=selected,query=query})
        end
        if reading then leaveReader() end
        if group ~= index then
            group = index
            drawTabs()
            clear()
        end
    end
    local function canNavigate(id)
        return active() and view.seasonAt and view.seasonAt(group,selected,true) == id
    end
    local function showText(title, body, art)
        if not read then read = makeReader(kit,button,accept,back,backKey,canNavigate) end
        reading = true
        local label = page.article and (page.backLabel or "返回上一级") or "返回列表"
        backKey.name(label)
        screen:SetFocus()
        field.focus(false)
        read.show(title, body, page.report, label, art)
    end
    local function detail(recruit)
        local row = selectedRow()
        if not row then return end
        local art = row.levelPicture and {picture=row.levelPicture}
        if view.seasonAt and DLC_Logic and DLC_Logic.GetOfflineModDetails then
            local id = view.seasonAt(group, selected)
            if id then
                local ok, result = pcall(DLC_Logic.GetOfflineModDetails, id)
                if ok and result then
                    art = result
                    art.period = id
                else
                    art = {period=id}
                    modHost.log("warn","center.detail","season data unavailable")
                end
                art.recruit = recruit == true
            end
        end
        local body = row.detail
        if art and art.text and art.text ~= "" then
            body = art.text .. (body ~= "" and "\n\n" .. body or "")
        elseif row.subtitle and row.subtitle ~= body then
            body = row.subtitle .. "\n\n" .. body
        end
        showText(row.label .. (row.current and "（当前期）" or ""),body,art)
    end

    kit.backdrop()
    kit.block(0,0,1600,896,"EEF2F7")
    kit.block(0,0,286,896,"1D2C41",1)
    for _, pos in ipairs({{38,51},{54,50},{38,67},{54,67}}) do
        kit.block(pos[1],pos[2],12,12,"FFFFFF",2)
    end
    local brand = kit.label(86,39,194,53,34,"FFFFFF")
    local categories, tabCount, tabStart
    local tabs = {}
    local stripe = kit.block(0,148,5,76,"7ADDF3",3)
    drawTabs = function()
        local selectedTab = (page.nav and page.nav.group or group) - tabStart
        for i=#tabs+1,tabCount do
            tabs[i] = button(0,148+(i-1)*86,286,76,28,"",function() changeGroup(tabStart+i) end)
        end
        for i, tab in ipairs(tabs) do
            local cat = i <= tabCount and categories[tabStart+i] or nil
            tab.show(cat ~= nil)
            if cat then
                tab.name(cat.short or shorten(cat.label,8))
                if selectedTab == i then tab.style("344A65","FFFFFF","344A65")
                else tab.style("1D2C41","CFD9E6") end
            end
        end
        stripe.show(selectedTab > 0 and selectedTab <= tabCount)
        if stripe.shown then kit.move(stripe,0,148+(selectedTab-1)*86,5,76) end
    end
    local function more(delta)
        tabStart = ((tabStart//6+delta)%math.ceil(#categories/6))*6
        drawTabs()
    end
    local older = button(26,672,110,60,22,"上一组",function() more(-1) end)
    local newer = button(150,672,110,60,22,"下一组",function() more(1) end)
    older.style("2C405A","FFFFFF","405979")
    newer.style("2C405A","FFFFFF","405979")
    backKey = button(36,790,214,62,25,page.backLabel or "返回",back)
    backKey.style("2C405A","FFFFFF","405979")
    local function dismiss()
        if active() then close(true)
        elseif view.dismiss then view.dismiss() end
    end
    kit.button(1498,32,56,56,40,"×",dismiss).style("EEF2F7","20314A","DFE5EE")
    kit.pane = "list"
    local title = kit.label(332,37,712,56,34,"182943")
    local prev = button(1100,35,116,50,22,"上一页",function() draw(offset-capacity+1) end)
    local pager = kit.label(1220,45,126,44,22,"53647B",true)
    local nextPage = button(1354,35,116,50,22,"下一页",function() draw(offset+capacity+1) end)
    local search = drawSearch(kit,field)
    local erase = button(1174,122,158,60,25,"清空",clear)
    local locate = button(1348,122,206,60,25,"当前期",clear)

    local card = kit.block(332,562,1222,286,"FFFFFF",1)
    local name = kit.label(364,588,1158,54,32,"182943")
    local about = kit.label(364,650,1158,44,25,"20314A")
    local hint = kit.label(364,706,1158,42,23,"53647B")
    local shortcut = button(890,758,196,64,25,"招募图鉴",function() detail(true) end)
    local info = button(1102,758,166,64,25,"详情",detail)
    local enter = button(1284,758,238,64,25,"确定",accept)
    local function moveCard(top)
        kit.move(card,332,top,1222,286)
        kit.move(name,364,top+26,1158,54)
        kit.move(about,364,top+88,1158,44)
        kit.move(hint,364,top+144,1158,42)
        shortcut.place(890,top+196,196,64)
        info.place(1102,top+196,166,64)
        enter.place(1284,top+196,238,64)
    end
    local function describe()
        local row = selectedRow()
        shortcut.show(row ~= nil and view.seasonAt and seasonOrder[view.seasonAt(group,selected)] ~= nil
            and DLC_Logic and DLC_Logic.GetOfflineModDetails ~= nil or false)
        info.show(row ~= nil and (not page.list or row.detail ~= "" or utf8.len(row.label)>32))
        enter.enable(row ~= nil)
        if not row then
            name.set(query ~= "" and "没有匹配的结果" or shorten(section().empty or "暂无可用内容",32))
            about.set(query ~= "" and "清空搜索，或换个关键词再试。" or "请切换分类，查看其他内容。")
            hint.set("")
            enter.name("确定")
            enter.style("DFE5EE","657188")
            return
        end
        local single = not page.list and #section().rows == 1 and row.short and row.short ~= row.label
            and not normalizeFilter(row.short):match("^第%d+期")
        local caption = single and "确定后" .. row.action or row.label .. (row.current and "（当前期）" or "")
        name.set(shorten(caption,32))
        about.set(catalogSummary(row))
        local condition = ""
        if not single and row.subtitle then
            for line in row.detail:gmatch("[^\r\n]+") do
                if not row.label:find(shorten(line,18):gsub("…$",""),1,true) and line ~= row.subtitle then
                    condition = line
                    break
                end
            end
        end
        hint.set(shorten(condition,46))
        enter.name(shorten(row.action,8))
        enter.style("5055D6","FFFFFF","4246C6")
    end
    local cells = {}
    local function highlight(cell, on)
        if on then cell.style("5055D6","FFFFFF","4246C6")
        else cell.style("DFE5EE","20314A","CFD9E6") end
        stampStyle(cell,on)
        if cell.status and cell.status.requested then
            cell.status.set(cell.stateText,on and "FFFFFF" or cell.stateText=="已启用" and "126452" or "475771")
        end
    end
    local function selectItem(pos)
        local i = matches[offset+pos]
        if not i then return end
        local old = view.focus
        if old and old ~= pos then highlight(cells[old],false) end
        view.focus, selected = pos, i
        highlight(cells[pos],true)
        describe()
    end
    local function getCell(pos)
        if not cells[pos] then
            cells[pos] = button(332,214,192,68,24,"",function() selectItem(pos) end)
        end
        return cells[pos]
    end
    -- At most 24 buttons. Reuse them when filtering so a keystroke never
    -- replaces the search field, steals focus or causes a new widget tree.
    draw = function(focus)
        local rows = section().rows
        offset = ((focus-1) // capacity) * capacity
        local count = math.min(capacity, #matches - offset)
        local library = rows[1] and rows[1].movie
        local cols = library and 3 or count == 1 and 1 or count <= 6 and 2 or 6
        local w, h = (1236 // cols) - 14, cols == 1 and 110 or cols == 2 and 92 or 68
        title.set(shorten(section().label,14) .. "    " .. #matches .. (library and " 部" or " 项"))
        prev.show(offset > 0)
        nextPage.show(offset + count < #matches)
        pager.set(#matches > capacity and ((offset // capacity + 1) .. " / " .. math.ceil(#matches / capacity)) or "")
        erase.enable(query ~= "")
        erase.style("DFE5EE",query == "" and "657188" or "20314A","CFD9E6")
        for pos = 1, count do
            local row = rows[matches[offset+pos]]
            local col, line = (pos-1)%cols, (pos-1)//cols
            local cell = getCell(pos)
            local x, y = 332+col*(w+14),214+line*(h+14)
            local inset = movieCard(kit,cell,row.movie,x,y)
            if row.status then
                cell.status = cell.status or kit.label(x,y,120,34,22,"475771",true,5)
                kit.move(cell.status,x+w-136,y+(h-34)/2,120,34)
                cell.stateText = row.status
            end
            if cell.status then cell.status.show(row.status ~= nil) end
            cell.place(x,y,w,h,inset or 0,row.status and 144 or 0)
            local label = row.short or row.label
            if row.current then
                label = shorten(label,5) .. " · 当前"
            elseif cols < 6 and row.short and row.label:find(row.short,1,true) then
                label = row.label
            elseif cols < 6 and row.short then
                label = row.short .. "    " .. row.label:gsub("^第%s*%d+%s*期%s*·%s*","")
            end
            local limit = row.status and (cols == 2 and 17 or 40)
                or library and 11 or cols == 6 and (row.current and 10 or 7) or cols == 2 and 22 or 44
            cell.name(shorten(label,limit))
            highlight(cell,false)
            cell.show(true)
        end
        for pos=count+1,#cells do
            cells[pos].show(false)
            if cells[pos].status then cells[pos].status.show(false) end
            if cells[pos].art or cells[pos].stamp then movieCard(kit,cells[pos]) end
        end
        local bottom = count == 0 and 214 or 214 + math.ceil(count/cols)*(h+14) - 14
        moveCard(library and 562 or math.min(562,bottom+34))
        view.focus, selected = nil, nil
        if count > 0 then selectItem(focus-offset) else describe() end
    end
    local aliases = {}
    filter = function(value, preferred)
        query, matches, current = value, {}, nil
        local first = section().rows[1]
        capacity = first and first.status and 6 or first and first.movie and 12 or 24
        local key, focus = normalizeFilter(value)
        for i, row in ipairs(section().rows) do
            if row.current then current = i end
            if matchesFilter(row,key) or view.seasonAt and seasonSearch(view.seasonAt(group,i),key,aliases) then
                matches[#matches+1] = i
                if i == preferred or (not preferred and key == "" and row.current) then focus = #matches end
            end
        end
        locate.show(current ~= nil)
        local width = current and 826 or 1048
        local seasons = view.seasonAt and view.seasonAt(group,1)
        search(width,query,page.hint or (first and first.status and "搜索模组名称或 ID"
            or first and first.movie and (Gacha.LocalMovies.scene(first.movie) and "搜索片名、期号或场景" or "搜索角色、武器或卡池名称") or seasons and "搜索期号、名称、推荐角色或武器"
            or current and "搜索期号或名称" or "搜索名称或关键词"))
        erase.place(348+width,122,158,60)
        draw(focus or 1)
    end
    -- Navigation changes the data bound to the existing sheet. The shell,
    -- keyboard editor, mask, visible rows and reader are created at most once.
    local waiting = false
    function view.busy(on)
        if waiting == on then return end
        waiting = on
        if field.widget.SetIsEnabled then field.widget:SetIsEnabled(not on) end
        if on then
            screen:SetFocus()
            if reading then
                read.busy()
            else
                enter.name("正在查询…")
                enter.enable(false)
            end
        end
    end
    local function logFrame(phase, hidden)
        local kind = page.article and "detail" or page.list and "list" or "catalog"
        modHost.log("info","center.canvas",string.format("%s rows=%d widgets=%d scale=%.2f kind=%s hidden=%d input=%s",
            phase, page.article and 0 or #matches, #kit.nodes, kit.scale, kind, hidden or 0,
            page.article and "none" or field.mode))
    end
    function view.playMovie(id)
        local list, index = {}, nil
        for _, i in ipairs(matches) do
            local key = section().rows[i].movie
            if key then
                list[#list+1] = key
                if key == id then index = #list end
            end
        end
        if not index then list, index = {id}, 1 end
        field.focus(false)
        screen:SetFocus()
        if not view.player then
            local pane, layer = kit.pane, kit.layer
            kit.pane, kit.layer = "movie", 20
            local ok, player = pcall(makeMoviePlayer, view, kit)
            kit.pane, kit.layer = pane, layer
            if not ok then error(player) end
            view.player = player
        end
        view.player.play(id,list,index)
        return true
    end
    function view.show(nextPage)
        if view.player then view.player.close() end
        if nextPage then
            if read then read.reset() end
            screen:SetFocus()
            field.focus(false)
            page = nextPage
            field.set(page.query)
        end
        group, query, reading = page.group, page.query, false
        brand.set(shorten(page.brand or page.title,5))
        backKey.name(page.backLabel or "返回")
        categories = page.nav and page.nav.groups or page.groups
        tabCount = #categories > 7 and 6 or #categories
        tabStart = ((page.nav and page.nav.group or group)-1)//tabCount * tabCount
        older.show(#categories > 7)
        newer.show(#categories > 7)
        kit.pane = nil
        drawTabs()
        kit.pane = "list"
        if page.article then
            showText(page.title,page.article)
        else
            filter(query, page.index)
            kit.switch("list")
        end
        if nextPage then logFrame("swap") end
    end
    screen.CanEsc = function()
        if waiting then return dismiss end
        if not active() then return false end
        if view.player and view.player.open then return view.player.back end
        if reading then return back end
        if query ~= "" then return clear end
        return back
    end
    view.show()
    logFrame("ready", kit.commit())
    return true
end
