-- Host-only lookups. Browsing uses local templates and never sends a packet.
local seasonKinds = {role="角色", weapon="武器", item="道具"}
local seasonGrades = {[3]="蓝色", [4]="紫色", [5]="橙色"}

local function seasonText(key)
    local value = Text(key)
    if type(value) == "string" and value ~= "" and value ~= key then
        return (value:gsub("\\n","\n"):gsub("<[^>]*>",""))
    end
end

local function seasonKey(g)
    if type(g) == "table" and g[1] and g[2] and g[3] and g[4] then
        return table.concat(g,"-",1,4)
    end
end

local function seasonItem(g, kind)
    local tmpl = UE4.UItem.FindTemplate(g[1],g[2],g[3],g[4])
    local nameKey = tmpl and tmpl.I18N
    if not nameKey or nameKey == "" then return end
    local name = seasonText(nameKey)
    if kind == "role" then
        local title = seasonText(nameKey.."_title")
        name = (name and title and (name.." · "..title)) or seasonText(nameKey.."_suits") or name
    end
    if name then
        -- The base painting is a shared, empty shard. Only these supplies
        -- have a second portrait layer. Other templates need no EXIcon.
        local piece = g[1] == 5 and g[2] == 4
        return {label=name, kind=kind, color=tmpl.Color or 0, icon=tmpl.Icon, key=nameKey,
            piece=piece, face=piece and tmpl.EXIcon or nil, sources={}, seen={}, extras={}}
    end
end

-- Shortcuts are local to this center instance. Looking up featured names
-- never expands a drop table and never reads the player's gacha state.
local function seasonSearch(id, query, aliases)
    if not seasonOrder[id] or query:gsub("^第",""):gsub("期$",""):match("^%d+$") then return false end
    local function terms(slot)
        local link = seasonOffers[slot]
        local gdpl, names = {}, {}
        for n in link[1]:gmatch("%d+") do gdpl[#gdpl+1] = tonumber(n) end
        local item = seasonItem(gdpl, gdpl[1] == 1 and "role" or "weapon")
        if item then names[1] = item.label end
        for i=2,#link do
            names[#names+1] = seasonText("gacha."..link[i][1].."_name")
        end
        return normalizeFilter(table.concat(names,"\n")):gsub("·","")
    end
    query = query:gsub("·","")
    if query == "" then return false end
    for _, slot in ipairs(seasonOrder[id]) do
        if aliases[slot] == nil then
            local ok, value = pcall(terms,slot)
            aliases[slot] = ok and value or ""
        end
        if aliases[slot]:find(query,1,true) then return true end
    end
    return false
end

local seasonPoolTypes = {"标准 · 角色","标准 · 武器","特选 · 角色","特选 · 武器"}

-- Keep distinct reruns even when their caption and pools are identical.
-- A direct pool must match the full ordered signature, not a title or date.
local function seasonDirect(cfg, id)
    return type(id) == "number" and id > 0 and type(cfg) == "table" and cfg.nId == id
        and (cfg.nType == 2 or cfg.nType == 5) and not cfg.tbPickUp and cfg.nUpSelectFlag ~= 1
        and type(cfg.tbPool) == "table" and tonumber(cfg.sDes) ~= nil
end

local function seasonPoolMatches(cfg, id, signature)
    if not seasonDirect(cfg,id) or tonumber(cfg.sDes) ~= signature[1]
        or cfg.nProtectTag ~= signature[2] or #cfg.tbPool ~= #signature-2 then return false end
    for i, name in ipairs(cfg.tbPool) do
        if name ~= signature[i+2] then return false end
    end
    return true
end

-- The only bridge to the paid-action UI is an explicit button on a verified
-- direct pool. Recheck the live config in case the catalogue changed.
local function openSeasonPool(pool, permitted)
    if not pool or not permitted or not permitted() or not modHost.has("game.navigation") then
        return false, "当前无法前往招募。"
    end
    if not Gacha or not Gacha.OpenOfflinePool or not Gacha.GetCfg
        or not seasonPoolMatches(Gacha.GetCfg(pool.id),pool.id,pool.signature) then
        return false, "该卡池暂不可用，请返回列表重新查看。"
    end
    return Gacha.OpenOfflinePool(pool.id)
end

-- Keep only membership by signature while browsing. Don't expand an
-- item's reruns, shared rewards or a full sorted list until it is requested.
local function seasonItemOffers(shelf,item)
    if not item then return shelf.offers end
    if item.links then return item.links end
    local function includes(row)
        if item.kind ~= "item" then return item.direct[row.signature] end
        if item.tags[row.signature[2]] then return true end
        for owner in pairs(item.owners) do
            if owner.direct[row.signature] then return true end
        end
    end
    local links, preferred = {}, 0
    for _, row in ipairs(shelf.offers) do
        if item == row.lead then
            preferred = preferred+1
            table.insert(links,preferred,row)
        elseif includes(row) then
            links[#links+1] = row
        end
    end
    item.links = links
    return links
end

local function seasonRarity(a,b)
    if a.color ~= b.color then return a.color > b.color end
    return a.key < b.key
end

local function seasonPoolMembers(shelf,row)
    if not row.members then
        local list = {}
        for _, group in ipairs({shelf.role,shelf.weapon}) do
            for _, item in ipairs(group) do
                if item ~= row.lead and item.direct[row.signature] then list[#list+1] = item end
            end
        end
        table.sort(list,seasonRarity)
        table.insert(list,1,row.lead)
        row.members = list
    end
    return row.members
end

local function seasonSource(item, name, featured)
    if not item.seen[name] then
        -- A featured character may already be in another banner's shared
        -- pool. Their own banner must be the first source on the card.
        if featured then
            item.upCount = (item.upCount or 0) + 1
            table.insert(item.sources,item.upCount,name)
        else
            item.sources[#item.sources+1] = name
        end
        item.seen[name] = true
    end
end

local function seasonItemCaption(entry, scope)
    if entry.bonus then return "附加奖励 · "..entry.bonus end
    local featured = scope and scope.lead == entry or not scope and entry.featured
    return (seasonGrades[entry.color] or "")..seasonKinds[entry.kind]..
        (featured and " · 推荐" or " · 普通掉落")
end

local function seasonItemText(entry, scope)
    local lines = {seasonItemCaption(entry,scope)}
    if scope then lines[#lines+1] = scope.label.."　编号 "..scope.id end
    local profile = seasonText(entry.key.."_des")
    if profile then lines[#lines+1] = profile end
    if #entry.extras > 0 then
        lines[#lines+1] = ""
        lines[#lines+1] = entry.kind == "role" and "重复获得时转化为" or "获得武器时附赠"
    end
    for _, extra in ipairs(entry.extras) do lines[#lines+1] = extra end
    if scope then return table.concat(lines,"\n") end
    lines[#lines+1] = ""
    local heading = entry.bonus and "获得方式" or "关联卡池"
    lines[#lines+1] = string.format("%s　共 %d 个来源",heading,#entry.sources)
    for i, name in ipairs(entry.sources) do
        if entry.upCount and #entry.sources > entry.upCount then
            name = (i <= entry.upCount and "推荐　" or "普通　")..name
        end
        lines[#lines+1] = name
    end
    return table.concat(lines,"\n")
end

local function seasonRewards(id)
    local shelf = {featured={}, role={}, weapon={}, item={}, offers={}, pools=0, skipped=0}
    local order = seasonOrder[id]
    if not order or not (Gacha and Gacha.GetPoolCfg and UE4.UItem and UE4.UItem.FindTemplate) then
        return shelf
    end
    local entries, parsed, tags = {}, {}, {}
    local livePools = Gacha.tbGacha or {}
    local function get(g,key,kind)
        if entries[key] == nil then
            local item = seasonItem(g,kind)
            entries[key] = item or false
            if item then
                item.gdpl = g
                if kind == "item" then item.tags, item.owners = {}, {}
                else item.direct = {} end
                local list = shelf[kind]
                list[#list+1] = item
            else
                shelf.skipped = shelf.skipped + 1
            end
        end
        return entries[key]
    end
    -- Common pools occur in dozens of banners. Resolve their GDPLs once.
    local function readPool(name)
        if parsed[name] then return parsed[name] end
        local cached = {rows={}, up={}}
        for _, row in pairs(Gacha.GetPoolCfg(name) or {}) do
            local key = seasonKey(row.tbGDPL)
            if key and (row.nWeight or 0) > 0 then
                cached.rows[#cached.rows+1] = {key, row.tbGDPL}
                if row.nUpTag == 1 then cached.up[key] = true end
            end
        end
        parsed[name] = cached
        return cached
    end
    local function addPool(offer, expected)
        -- Parent selectors are intentionally absent. An unrelated placeholder
        -- or a changed UP table must not be attributed to the current period.
        local matched = false
        for i=3,#offer do
            local pool = readPool(offer[i])
            if #pool.rows == 0 then return false end
            if pool.up[expected] then matched = true end
        end
        if not matched then return false end
        local source = seasonText("gacha."..offer[1].."_name")
        if not source then return false end
        shelf.pools = shelf.pools + 1
        local tag = offer[2]
        tags[tag] = true
        local lead
        for i=3,#offer do
            for _, drop in ipairs(parsed[offer[i]].rows) do
                local key, g = drop[1], drop[2]
                local kind = g[1] == 1 and "role" or g[1] == 2 and "weapon"
                local item = kind and get(g,key,kind)
                if item then
                    if key == expected and not item.featured then
                        item.featured = #shelf.featured + 1
                        shelf.featured[item.featured] = item
                    end
                    seasonSource(item,source,key == expected)
                    if key == expected then lead = item end
                    item.direct[offer] = true
                end
            end
        end
        if lead then
            -- Some client builds contain additional IDs for the same display
            -- and drops. Only expose IDs that also exist on the local server.
            for _, poolId in ipairs(offer.ids) do
                if seasonPoolMatches(livePools[poolId],poolId,offer) then
                    shelf.offers[#shelf.offers+1] = {id=poolId,label=source,signature=offer,
                        kind=seasonPoolTypes[tag],lead=lead}
                end
            end
        end
        return true
    end
    for _, index in ipairs(order) do
        local link = seasonOffers[index]
        for i=2,#link do
            if not addPool(link[i],link[1]) then shelf.skipped = shelf.skipped + 1 end
        end
    end

    -- Conditional grants are not direct drops. Count a duplicate conversion
    -- once per character and a cumulative award once per protection tag.
    local function grant(g, reason, detail, short, owner, tag)
        local key = seasonKey(g)
        if not key or (g[5] or 0) <= 0 then return end
        local extra = get(g,key,"item")
        if not extra then return end
        if extra.piece and owner and owner.kind == "role" then extra.ownerIcon = owner.icon end
        if not extra.quantity then
            extra.short, extra.quantity = short, g[5]
        end
        if extra.bonus and extra.bonus ~= reason then extra.bonus = "多种方式"
        else extra.bonus = reason end
        seasonSource(extra,detail.."　× "..g[5])
        if owner then
            extra.owners[owner] = true
            owner.extras[#owner.extras+1] = extra.label.." × "..g[5]
        elseif tag then extra.tags[tag] = true end
    end
    local function rank(a,b)
        if a.featured or b.featured then return (a.featured or math.huge) < (b.featured or math.huge) end
        return seasonRarity(a,b)
    end
    table.sort(shelf.role,rank)
    table.sort(shelf.weapon,rank)
    if Item and Item.Character2Piece then
        for _, role in ipairs(shelf.role) do
            local short = role.label:gsub(" ","")
            for _, reward in ipairs(Item.Character2Piece(table.unpack(role.gdpl,1,4)) or {}) do
                grant(reward,"重复角色转化","重复获得 "..role.label,short,role)
            end
        end
    end
    for _, weapon in ipairs(shelf.weapon) do
        for _, reward in ipairs(Gacha.tbWeaponExtra and Gacha.tbWeaponExtra[weapon.color] or {}) do
            local short = (seasonGrades[weapon.color] or "").."武器"
            grant(reward,"武器附赠","获得"..short.."时附赠",short,weapon)
        end
    end
    for tag=3,4 do
        local box = tags[tag] and Gacha.tbGachaAccumulateBox and Gacha.tbGachaAccumulateBox[tag]
        if box and (box.nAccumulate or 0) > 0 then
            local pool = tag == 3 and "特选角色" or "特选武器"
            local detail = pool.."每累计共鸣 "..box.nAccumulate.." 次"
            local short = pool.." "..box.nAccumulate.." 次"
            grant(box.tbExtraBox,"累计奖励",detail,short,nil,tag)
            for _, reward in ipairs(box.tbExtraTokens or {}) do grant(reward,"累计奖励",detail,short,nil,tag) end
        end
    end
    table.sort(shelf.item,rank)
    return shelf
end
