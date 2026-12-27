local function seasonSwitch(tab, active)
    if active then tab.style("5055D6","FFFFFF","4246C6")
    else tab.style("DFE5EE","20314A","CFD9E6") end
end

-- Built on the first visit to the pool tab. Six slots reuse their artwork
-- and any native shard masks. The current shelf and per-filter page numbers belong to one DLC.
local function makeSeasonGallery(kit, button, openSources, setPager, openPicker, openNative)
    local filters, cards, gallery = {}, {}, {}
    local keys = {"featured","role","weapon","item"}
    local shelf, pages, selected, heading
    local scope, savedPages
    local all = button(758,145,164,48,22,"本期卡池",function() openPicker(nil) end)
    local enter = button(1284,145,238,48,23,"打开招募",function() openNative(scope) end)
    enter.style("5055D6","FFFFFF","4246C6")
    local intro = kit.label(364,202,1158,36,22,"53647B")
    local empty = kit.label(364,425,1158,52,26,"53647B",true)
    local function filter(i)
        if selected ~= i then
            selected = i
            gallery.draw()
        end
    end
    for i, name in ipairs({"推荐","角色","武器","道具"}) do
        filters[i] = button(940+(i-1)*148,145,138,48,22,name,function() filter(i) end)
    end

    local function createCard(i)
        local x,y = 364+(i-1)%3*392,250+(i-1)//3*280
        local card = {}
        local hit = button(x,y,374,216,22,"",function()
            if card.entry then inspectSeasonItem(card.entry,openSources) end
        end)
        hit.style("EEF2F7","20314A","DCE6FA")
        local sources = button(x,y+216,374,48,20,"",function()
            if card.entry then openSources(card.entry) end
        end)
        sources.style("E6ECF5","20314A","CFD9E6")
        local well = kit.block(x,y,374,132,"DFE5EE",3)
        local photo = makeSeasonArt(kit,x,y,374,132,4)
        local blank = kit.label(x,y+49,374,38,22,"53647B",true)
        local name = kit.label(x+16,y+140,342,36,25,"182943")
        local source = kit.label(x+16,y+178,342,32,21,"20314A")
        local more = kit.label(x+224,y+178,138,32,21,"3849B9",true)
        local kind = kit.label(x+16,y+224,246,32,20,"53647B")
        local link = kit.label(x+272,y+224,94,32,21,"3849B9",true)
        link.set("来源 ›")
        blank.set("暂无图片")
        function card.show(show)
            hit.show(show)
            sources.show(show)
            well.show(show)
            name.show(show)
            source.show(show)
            kind.show(show)
            link.show(show)
            more.show(show and not scope and #card.entry.sources > 1)
            photo.show(show and card.loaded or false)
            blank.show(show and not card.loaded)
        end
        function card.bind(item)
            if not item then card.show(false) return end
            if card.entry ~= item or card.scope ~= scope then
                local reload = card.entry ~= item
                card.entry,card.scope = item,scope
                if reload then card.loaded = photo.load(item.icon,item,false) end
                if card.loaded then
                    if item.kind == "weapon" then photo.place(x+12,y+8,350,116)
                    elseif item.kind == "role" then photo.place(x+127,y+6,120,120)
                    else photo.place(x+129,y+8,116,116) end
                end
                name.set(shorten(item.label,12))
                local n = scope and 1 or #item.sources
                kit.move(source,x+16,y+178,n > 1 and 206 or 342,32)
                if scope then
                    source.set(shorten(scope.label,15))
                elseif item.quantity then
                    source.set(shorten(item.short,n > 1 and 6 or 12).." × "..item.quantity)
                else
                    source.set(shorten(item.sources[1],n > 1 and 9 or 15))
                end
                more.set(n > 1 and ("等"..n.."个来源") or "")
                kind.set(seasonItemCaption(item,scope))
            end
            card.show(true)
            return card.loaded,photo.masked
        end
        function card.reset() card.entry, card.scope = nil, nil end
        return card
    end
    for i=1,6 do cards[i] = createCard(i) end

    function gallery.hide()
        all.show(false)
        enter.show(false)
        intro.show(false)
        empty.show(false)
        for _, tab in ipairs(filters) do tab.show(false) end
        for _, card in ipairs(cards) do card.show(false) end
    end
    function gallery.reset()
        gallery.hide()
        shelf, pages, selected, scope, savedPages = nil, nil, nil, nil, nil
        for _, card in ipairs(cards) do card.reset() end
    end
    function gallery.offers(item)
        return seasonItemOffers(shelf,item)
    end
    function gallery.scope(pool)
        scope = pool
        if scope and not savedPages[scope.id] then savedPages[scope.id] = 1 end
    end
    local function contents()
        if scope then return seasonPoolMembers(shelf,scope),savedPages,scope.id end
        return shelf[keys[selected]],pages,selected
    end
    function gallery.turn(step)
        local items, positions, index = contents()
        local count, at = #items, positions[index]+step
        if at >= 1 and (at-1)*6 < count then
            positions[index] = at
            gallery.draw()
        end
    end
    function gallery.draw()
        local items, positions, index = contents()
        local page = positions[index]
        local count, first = #items, (page-1)*6
        setPager(page,math.max(1,math.ceil(count/6)))
        all.show(not scope and #shelf.offers > 0)
        enter.show(scope ~= nil)
        for i, tab in ipairs(filters) do
            tab.show(not scope and shelf.pools > 0 and (i < 4 or #shelf.item > 0))
            seasonSwitch(tab,i == selected)
        end
        local label = heading.."　共 "..count.." 项　按本期试用匹配本地卡池，含复刻。"
        if scope then
            label = "本地编号 #"..scope.id.."　"..scope.kind.."　共 "..count.." 项"
        elseif shelf.skipped > 0 then label = label.."部分资料缺失。"
        elseif #shelf.item > 0 then label = label.."道具为附加奖励。" end
        intro.set(count > 0 and label or heading)
        intro.show(true)
        empty.show(count == 0)
        if count == 0 then
            empty.set(shelf.pools == 0 and "本期暂无可用的卡池资料。" or
                selected == 1 and "暂无可确认的推荐项。请切换分类查看全部角色或武器。" or "本期暂无这类物品。")
        end
        local loaded, pieces, layered = 0, 0, 0
        for i, card in ipairs(cards) do
            local item = items[first+i]
            local ready, masked = card.bind(item)
            if ready then loaded = loaded + 1 end
            if item and item.piece then pieces = pieces + 1 end
            if masked then layered = layered + 1 end
        end
        modHost.log("info","center.gallery",string.format("group=%s page=%d items=%d pictures=%d/%d masks=%d/%d",
            scope and ("pool"..scope.id) or keys[selected],page,count,loaded,math.min(6,count-first),layered,pieces))
    end
    function gallery.open(id,title)
        if not shelf then
            local ok, data = pcall(seasonRewards,id)
            shelf = ok and data or {featured={},role={},weapon={},item={},offers={},pools=0,skipped=1}
            if not ok then modHost.log("warn","center.gallery","lookup failed") end
            modHost.log("info","center.gallery",string.format("season=%d pools=%d skipped=%d roles=%d weapons=%d extras=%d",
                id,shelf.pools,shelf.skipped,#shelf.role,#shelf.weapon,#shelf.item))
            local base = title:gsub("（当前期）$","")
            heading = base == title and shorten(title,20) or shorten(base,15).."（当前期）"
            selected, pages, savedPages = 1, {1,1,1,1}, {}
        end
        gallery.draw()
    end
    return gallery
end
