-- Keep the original survey button as the sole hit target. Its brushes, child
-- images and label cannot peek through when its pressed state moves them.
function menu.ClearShortcut(main)
    local art = main.soloArt
    if not art then return end
    main.soloArt = nil
    if IsValid(art.button) then
        for _, binding in ipairs(art.bindings) do
            binding.event:Remove(main, binding.fn)
        end
    end
    for _, child in ipairs(art.added) do
        if IsValid(child) then child:RemoveFromParent() end
    end
    for w, opacity in pairs(art.old) do
        if IsValid(w) then w:SetRenderOpacity(opacity) end
    end
end

local function surveyLayers(main, art)
    local survey, caption = Text("ui.TxtSurvey"), main.TxtSurvey
    -- Capture only this panel's original tree, before adding any new children.
    -- Leave structural parents of the button and red dot alone.
    local function visit(w)
        if not w then return false end
        if w == main.Red then return true end
        if w.GetText then
            local text = tostring(w:GetText())
            if text == survey or text == "问卷调查" or text == "ui.TxtSurvey" then caption = w end
        end
        local keep = false
        if w.GetChildrenCount then
            for i = 0, w:GetChildrenCount() - 1 do
                if visit(w:GetChildAt(i)) then keep = true end
            end
        end
        if w == art.button then return true end
        if w ~= main.CanvasPanel_416 and not keep and w.GetRenderOpacity and w.SetRenderOpacity then
            art.old[w] = w:GetRenderOpacity()
        end
        return keep
    end
    visit(main.CanvasPanel_416)
    art.old[art.button] = art.button:GetRenderOpacity()
    return caption
end

local function shortcutBox(panel, button)
    local slate = UE4.USlateBlueprintLibrary
    local geo = panel:GetCachedGeometry()
    local size = slate.GetLocalSize(geo)
    if size.X <= 0 or size.Y <= 0 then return end
    -- A 250 x 70 hit area occupies 200 x 56 in the reference capture.
    -- The strip begins 23 px inside it. Crop its trailing space at the edge.
    local tall = size.X / size.Y < 4.5
    local unit = tall and math.min(size.X / 200, size.Y / 56) or math.min(size.X / 177, size.Y / 34)
    if unit < 0.5 then return end
    local x = tall and (size.X - 200 * unit) / 2 + 23 * unit or 0
    local y, right = (size.Y - 34 * unit) / 2, size.X
    -- The button can report zero or a partial extent during its entrance.
    -- Only a usable hit rectangle may trim the bar. Never scale to a transient.
    local hitGeo = button:GetCachedGeometry()
    local hit = slate.GetLocalSize(hitGeo)
    if hit.X >= 156 * unit and hit.Y >= 34 * unit then
        local pos = slate.AbsoluteToLocal(geo, UE4.UGameCoreLibrary.GetAbsolutePosition(hitGeo))
        local l, r = math.max(0, pos.X), math.min(size.X, pos.X + hit.X)
        local t, b = math.max(0, pos.Y), math.min(size.Y, pos.Y + hit.Y)
        if r - l >= 156 * unit and b - t >= 34 * unit then
            x = math.max(l, math.min(x, r - 156 * unit))
            y = math.max(t, math.min(y, b - 34 * unit))
            right = r
        end
    end
    return size, unit, x, y, math.min(177, (right - x) / unit)
end

-- UImage expects linear channels. The design tokens are 8-bit sRGB.
local function shortcutChannel(c)
    c = c / 255
    if c <= 0.04045 then return c / 12.92 end
    return ((c + 0.055) / 1.055) ^ 2.4
end

local function bindShortcut(main, art, bands)
    -- Sample each band at its midpoint. Build the three palettes only once.
    local function palette(r,g,b)
        r,g,b = shortcutChannel(r),shortcutChannel(g),shortcutChannel(b)
        local colors = {UE4.FLinearColor(r,g,b,1)}
        for i = 2, #bands do
            colors[i] = UE4.FLinearColor(r,g,b,1 - (i - 1.5) / (#bands - 1))
        end
        return colors
    end
    local normal = palette(0x31, 0x6C, 0xCF)
    local hover = palette(0x37, 0x7D, 0xE4)
    local pressed = palette(0x26, 0x4E, 0xAC)
    local button, over, down = art.button, false, false
    local last
    local function paint()
        local colors = down and pressed or over and hover or normal
        if colors == last then return end
        for i, band in ipairs(bands) do band:SetColorAndOpacity(colors[i]) end
        last = colors
    end
    paint()
    local function bind(event, change)
        if not event or not event.Add or not event.Remove then return end
        local function update()
            if main.soloArt ~= art or not menu.Ready() or not IsValid(bands[1]) then return end
            change()
            paint()
        end
        event:Add(main, update)
        art.bindings[#art.bindings + 1] = {event=event, fn=update}
    end
    bind(button.OnHovered, function() over = true end)
    bind(button.OnUnhovered, function() over, down = false, false end)
    bind(button.OnPressed, function() down = true end)
    bind(button.OnReleased, function() down = false end)
end

local function shortcutLabel(main, source, unit)
    local label
    if UE4.UTextBlock then
        local ok, widget = pcall(NewObject, UE4.UTextBlock, main)
        if ok then label = widget end
    end
    if not label then
        local holder = LoadWidget("/Game/UI/UMG/Fight/Widgets/uw_fight_npc_title_item.uw_fight_npc_title_item_C")
        label = holder.Name
        label:RemoveFromParent()
    end
    if source and source.Font then label:SetFont(source.Font) end
    local font = label.Font
    font.Size = math.max(10, math.floor(23 * 0.75 * unit + 0.5))
    label:SetFont(font)
    label:SetJustification(UE4.ETextJustify.Left)
    label:SetColorAndOpacity(UE4.UUMGLibrary.GetSlateColorFromHex("FFFFFFFF"))
    setLiteral(label, "单机中心")
    return label
end

local function drawArt(main, art)
    local panel, vector = main.CanvasPanel_416, UE4.FVector2D
    local size, unit, x, y, width = shortcutBox(panel, art.button)
    if not size then return false end
    local source = surveyLayers(main, art)
    local function place(w, dx, dy, widthPx, heightPx, z)
        WidgetUtils.HitTestInvisible(w)
        local slot = panel:AddChildToCanvas(w)
        art.added[#art.added + 1] = w
        local left = x + dx * unit
        slot:SetPosition(vector(left, y + dy * unit))
        slot:SetSize(vector(x + (dx + widthPx) * unit - left, heightPx * unit))
        slot:SetZOrder(z)
    end
    local bands, steps = {}, 28
    -- Share rounded reference-pixel boundaries at 0.8 DPI. Only the final
    -- endpoint can be fractional if the original hit rectangle is clipped.
    local left = 0
    for i = 0, steps do
        local right = i == steps and width or 64 + math.floor((width - 64) * i / steps + 0.5)
        local band = NewObject(UE4.UImage, main)
        place(band, left, 0, right - left, 34, 4)
        bands[#bands + 1] = band
        left = right
    end
    local glint = NewObject(UE4.UImage, main)
    glint:SetColorAndOpacity(UE4.FLinearColor(shortcutChannel(0x80), shortcutChannel(0xE8), 1, 1))
    place(glint, 0, 0, 3, 34, 5)
    local white = UE4.FLinearColor(1,1,1,1)
    for _, pt in ipairs({{13,3}, {29,2}, {13,19}, {29,19}, {44,6,10}, {44,11,6}}) do
        local tile = NewObject(UE4.UImage, main)
        tile:SetColorAndOpacity(white)
        place(tile, pt[1], pt[2], pt[3] or 12, pt[3] and 2 or 12, 5)
    end
    local label = shortcutLabel(main, source, unit)
    place(label, 60, 0.9, width - 60, 32.2, 5)
    bindShortcut(main, art, bands)
    for w in pairs(art.old) do w:SetRenderOpacity(0) end
    modHost.log("info", "center.lobby", string.format("grid=full label=new/%s panel=%.0fx%.0f bar=%.1f,%.1f,%.1fx%.1f fade=%d",
        tostring(label:GetText()) == "单机中心" and "ok" or "check", size.X, size.Y, x, y, width * unit, 34 * unit, steps))
    return true
end

function menu.DrawShortcut(main)
    if main.soloArt or not main.CanvasPanel_416.AddChildToCanvas or not UE4.USlateBlueprintLibrary then return end
    local art = {added={}, old={}, bindings={}, button=main.BtnSurvey}
    local epoch, tries = login, 0
    main.soloArt = art
    local function paint()
        if epoch ~= login or not menu.Ready() or not IsValid(main) or main.soloArt ~= art then return end
        tries = tries + 1
        local ok, drawn = pcall(drawArt, main, art)
        if ok and drawn then return end
        if ok and tries < 3 then return UE4.Timer.NextFrame(paint) end
        menu.ClearShortcut(main)
        modHost.log("warn", "center.lobby", ok and "geometry unavailable" or tostring(drawn))
    end
    UE4.Timer.NextFrame(paint)
end
