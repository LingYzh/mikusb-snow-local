-- Paged, read-only details on the same native surface.
local function wrapText(text, illustrated)
    local lines, line, width = {}, {}, 0
    local function flush()
        lines[#lines+1] = table.concat(line)
        line, width = {}, 0
    end
    for _, n in utf8.codes((text:gsub("\r\n?", "\n"))) do
        if n == 10 then
            flush()
        else
            local units = n <= 127 and (n >= 65 and n <= 90 and 1.65 or 1.25) or 2
            local limit = illustrated and #lines < 4 and 52 or 84
            if width + units > limit then flush() end
            line[#line+1], width = utf8.char(n), width + units
        end
    end
    if width > 0 or #lines == 0 then flush() end
    return lines
end

-- Reuse the same picture (including any shard mask) when zooming.
local function readerPhoto(kit,button,zoom)
    local hit = button(1106,154,416,234,20,"",zoom)
    hit.style("EEF2F7","20314A","DCE6FA")
    local image = makeSeasonArt(kit,1106,154,416,234,3)
    local tag = kit.block(1406,350,116,38,"1D2C41",5)
    local caption = kit.label(1406,355,116,32,20,"FFFFFF",true,5)
    caption.set("查看大图")
    local function show(on,large)
        hit.show(on and not large)
        image.show(on)
        tag.show(on and not large)
        caption.show(on and not large)
        if on then
            if large then image.place(351,152,1184,666)
            else image.place(1106,154,416,234) end
        end
    end
    local function load(id, entry)
        if not id then return false end
        return image.load(id,entry,true)
    end
    return {show=show,load=load}
end

local function makeReader(kit, button, confirm, back, sideBack, canNavigate)
    local rows, tabs = {}, {}
    local cover, portrait, gallery, season, overview, story, doc, entry, zoomed, tab
    local picker, picking, origin, originPage, pool, buildOverview
    local selectTab, draw, openSources, openPicker
    local function notify(text)
        if modHost.notify then modHost.notify(text) end
    end
    local function openNative(row)
        if not row or not season then return end
        if UI.bOpenConnection or (UI.IsOpen and UI.IsOpen("Connection")) then return end
        local ok, sent, reason = pcall(openSeasonPool,row,function()
            return canNavigate and canNavigate(season.period)
        end)
        modHost.log(ok and sent and "info" or "warn","center.pool",
            "id="..row.id.." requested="..(ok and sent and 1 or 0))
        if not ok or not sent then notify(reason or "该招募暂不可用。") end
    end
    local function inspect(item)
        if item then
            inspectSeasonItem(item,function() notify("物品详情暂不可用，可在当前页查看来源。") end)
        end
    end
    local function turn(step)
        if zoomed then return end
        if picking and not pool then return picker.turn(step) end
        if not doc then return gallery.turn(step) end
        local at = doc.page + step
        if at >= 1 and at <= doc.pages then
            doc.page = at
            draw()
        end
    end
    kit.pane = "read"
    local goBack = button(332,32,190,56,24,"",back)
    local section = kit.label(546,37,510,56,34,"182943")
    local linked = button(732,32,174,56,23,"关联卡池",function() openPicker(entry) end)
    local inspectItem = button(922,32,162,56,23,"物品详情",function() inspect(entry) end)
    local prev = button(1100,35,116,50,22,"上一页",function() turn(-1) end)
    local pager = kit.label(1220,45,126,44,22,"53647B",true)
    local nextPage = button(1354,35,116,50,22,"下一页",function() turn(1) end)
    kit.block(332,122,1222,726,"FFFFFF",1)
    local title = kit.label(364,148,1158,56,32,"182943")
    for i=1,12 do rows[i] = kit.label(364,214+(i-1)*48,1158,46,25,"20314A") end
    local primary = button(1284,758,238,64,25,"",confirm)
    primary.style("5055D6","FFFFFF","4246C6")
    kit.pane = "list"

    local function setPager(index,count,always)
        prev.show(index > 1)
        nextPage.show(index < count)
        pager.set((always or count > 1) and (index.." / "..count) or "")
    end
    local function header(label, sectionName, showTabs)
        goBack.name("‹ "..label)
        sideBack.name(label)
        kit.move(section,546,37,showTabs and 90 or (entry and not zoomed) and 170 or 510,56)
        section.set(sectionName)
        for i, control in ipairs(tabs) do
            control.show(showTabs)
            if showTabs then seasonSwitch(control,tab == i) end
        end
    end
    local function zoom()
        if not doc or not doc.illustrated or doc.page ~= 1 then return end
        zoomed = true
        draw()
        modHost.log("info","center.detail","zoom="..(entry and entry.kind or "season"))
    end
    local function document(heading, body, command, label, art)
        local illustrated = false
        if art and (art.picture or art.icon) then
            local photo = art.kind and portrait or (not art.kind and cover)
            if not photo then
                kit.pane = "read"
                photo = readerPhoto(kit,button,zoom)
                if art.kind then portrait = photo else cover = photo end
                kit.pane = "list"
            end
            local source
            if art.kind then
                source = photo.load(art.icon,art) and art.kind or "none"
            else
                source = photo.load(art.picture) and "level" or photo.load(art.icon) and "activity" or "none"
            end
            modHost.log("info","center.detail","picture="..source)
            illustrated = source ~= "none"
        end
        local caption = shorten(heading,illustrated and 19 or 32)
        if caption ~= heading then body = heading.."\n\n"..body end
        local lines, size = wrapText(body,illustrated), command and 10 or 12
        return {title=caption,lines=lines,illustrated=illustrated,action=command,
            back=label,page=1,size=size,pages=math.ceil(#lines/size)}
    end
    draw = function()
        local reading = doc ~= nil and not zoomed
        local image = doc and doc.illustrated and doc.page == 1 or false
        if cover then cover.show(image and not entry,zoomed) end
        if portrait then portrait.show(image and entry ~= nil,zoomed) end
        local tools = reading and entry ~= nil
        linked.show(tools and not pool)
        inspectItem.show(tools)
        if tools and not pool then
            local available = #gallery.offers(entry) > 0
            linked.enable(available)
            linked.style("DFE5EE",available and "20314A" or "657188","CFD9E6")
        end
        local command = reading and doc.action
        primary.show(not not command)
        if command then
            primary.name(command)
            primary.enable(true)
        end
        title.show(not zoomed)
        local start = reading and (doc.page-1)*doc.size or 0
        for i,row in ipairs(rows) do
            local on = reading and i <= doc.size
            row.show(on)
            if on then
                row.set(doc.lines[start+i] or "")
                kit.move(row,364,214+(i-1)*48,image and i <= 4 and 700 or 1158,46)
            end
        end
        if zoomed then
            header("返回详情","图片预览",false)
            setPager(1,1)
        elseif reading then
            local label = command and "进度与回执" or entry and (seasonKinds[entry.kind].."详情") or "详情"
            header(doc.back,label,season ~= nil and not entry)
            kit.move(title,364,148,image and 700 or 1158,56)
            title.set(doc.title)
            setPager(doc.page,doc.pages,command)
        elseif picking and not pool then
            header(origin and "返回来源" or "返回招募",origin and "关联卡池" or "本期卡池",false)
            kit.move(title,364,148,800,52)
            title.set(shorten(origin and origin.label or season.title,24))
            picker.draw()
        else
            if pool then
                header("返回卡池","卡池成员",false)
                kit.move(title,364,148,900,52)
                title.set(shorten(pool.label,26))
            else
                header(overview.back,"详情",true)
                kit.move(title,364,148,374,46)
                title.set("当期招募")
            end
            if not gallery then
                kit.pane = "read"
                gallery = makeSeasonGallery(kit,button,openSources,setPager,openPicker,openNative)
                kit.pane = "list"
            end
            gallery.open(season.period,season.title)
        end
    end
    local function members(row)
        pool = row
        picker.hide()
        gallery.scope(pool)
        draw()
    end
    openPicker = function(item)
        local list = gallery.offers(item)
        if #list == 0 then return end
        if not picker then
            kit.pane = "read"
            picker = makeSeasonPicker(kit,button,setPager,members,openNative)
            kit.pane = "list"
        end
        picking, origin, originPage = true,item,doc and doc.page
        doc, entry = nil,nil
        gallery.hide()
        picker.start(list)
        draw()
        modHost.log("info","center.pool","season="..season.period.." count="..#list..
            " filter="..(item and item.kind or "all"))
    end
    openSources = function(item, page)
        gallery.hide()
        entry = item
        doc = document(item.label,seasonItemText(item,pool),nil,pool and "返回池内" or "返回招募",item)
        doc.page = math.min(page or 1,doc.pages)
        draw()
    end
    selectTab = function(i)
        if tab == i then return end
        if gallery then gallery.hide() end
        tab = i
        if i < 3 and buildOverview then
            overview = buildOverview()
            buildOverview = nil
        end
        if i == 1 then doc = overview
        elseif i == 2 then
            if not story then
                local text = seasonStory(season.period) or "暂无剧情梗概。"
                if season.chapters and season.chapters ~= "" then
                    text = text.."\n\n关联章节\n"..season.chapters
                end
                story = {title=overview.title,illustrated=overview.illustrated,back=overview.back,page=1,size=12}
                story.lines = wrapText(text,story.illustrated)
                story.pages = math.ceil(#story.lines/story.size)
            end
            doc = story
            modHost.log("info","center.detail","story="..season.period)
        else doc = nil end
        draw()
    end
    function rows.stepBack()
        if zoomed then zoomed = false
        elseif entry then
            entry, doc = nil,nil
        elseif pool then
            gallery.hide()
            gallery.scope(nil)
            pool = nil
        elseif picking then
            picker.reset()
            local previous, page = origin,originPage
            picking, origin, originPage = false,nil,nil
            if previous then
                openSources(previous,page)
                return true
            end
        else return false end
        draw()
        return true
    end
    function rows.busy()
        primary.name("正在查询…")
        primary.enable(false)
    end
    function rows.reset()
        if picker and picking then picker.reset() end
        if gallery and season then gallery.reset() end
        picking, origin, originPage, pool, buildOverview = false,nil,nil,nil,nil
        season, overview, story, doc, entry, zoomed, tab = nil,nil,nil,nil,nil,false,nil
    end
    function rows.show(heading, text, command, backLabel, art)
        rows.reset()
        local recruit = art and art.period and art.recruit and not command
        if recruit then
            overview = {back=backLabel}
            buildOverview = function() return document(heading,text,command,backLabel,art) end
        else
            overview = document(heading,text,command,backLabel,art)
        end
        if art and art.period and not command then
            season = {period=art.period,title=heading,chapters=art.chapters}
            if #tabs == 0 then
                kit.pane = "read"
                for i, name in ipairs({"概览","剧情","当期招募"}) do
                    tabs[i] = button(642+(i-1)*124,32,i==3 and 160 or 116,56,23,name,function() selectTab(i) end)
                end
                kit.pane = "list"
            end
        end
        if recruit then tab, doc = 3, nil else tab, doc = 1, overview end
        draw()
        kit.switch("read")
    end
    return rows
end
