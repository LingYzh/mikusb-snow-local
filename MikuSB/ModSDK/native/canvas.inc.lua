-- Native kit for one local screen. Unit positions are relative to the centre
-- of the HUD, so the game still owns DPI scaling and the focus stack.
local function makeCanvas(screen, fontSource, headerRoot)
    local treeRoot = screen.WidgetTree and screen.WidgetTree.RootWidget
    local root = headerRoot or treeRoot
    if not (root and root.AddChildToCanvas) then
        local p = screen.ScrollContent
        while p and p.GetParent do
            p = p:GetParent()
            if p and p.AddChildToCanvas then root = p end
            if p == treeRoot then break end
        end
    end
    if not root or not root.AddChildToCanvas then return end
    local layout = UE4.UWidgetLayoutLibrary
    local viewport = layout.GetViewportSize(screen)
    local dpi = layout.GetViewportScale(screen)
    local scale = math.min(1, viewport.X / dpi / 1680, viewport.Y / dpi / 956)
    local anchors = UE4.FAnchors()
    local v = UE4.FVector2D
    local W, H = 1600, 896
    local anchorY = headerRoot and 0 or .5
    anchors.Minimum, anchors.Maximum = v(.5,anchorY), v(.5,anchorY)
    -- Snapshot the original branches *before* attaching the new surface.
    -- The decorative frame and blur animate independently of ScrollContent.
    local stock, branch, parent = {}, nil, root
    while parent and not headerRoot do
        if parent.GetChildrenCount and parent.GetChildAt then
            for i=0,parent:GetChildrenCount()-1 do
                local child = parent:GetChildAt(i)
                if child ~= branch then stock[#stock+1] = child end
            end
        end
        -- Some screens wrap the canvas and blur in an outer overlay.
        if not treeRoot or parent == treeRoot or not parent.GetParent then break end
        branch, parent = parent, parent:GetParent()
    end
    local kit = {nodes={},templates={},scale=scale,screen=screen}
    local panes, pane = {}, "list"
    local vis, colors = UE4.ESlateVisibility, {}
    local function linear(hex, offset)
        local c = tonumber(hex:sub(offset, offset+1), 16) / 255
        if c <= .04045 then return c / 12.92 end
        return ((c + .055) / 1.055) ^ 2.4
    end
    local function color(hex)
        if not colors[hex] then
            -- In the PC client GetSlateColorFromHex just divides by 255.
            -- Slate expects linear RGB. Preserve its explicit-color rule.
            local ink = UE4.UUMGLibrary.GetSlateColorFromHex(hex .. "FF")
            local r,g,b = linear(hex,1), linear(hex,3), linear(hex,5)
            local ok, changed = pcall(function()
                ink.SpecifiedColor = UE4.FLinearColor(r,g,b,1)
                return math.abs(ink.SpecifiedColor.R-r)<.0001
                    and math.abs(ink.SpecifiedColor.G-g)<.0001 and math.abs(ink.SpecifiedColor.B-b)<.0001
            end)
            if not ok or not changed then
                local function byte(x) return math.floor(x*255+.5) end
                ink = UE4.UUMGLibrary.GetSlateColorFromHex(string.format("%02X%02X%02XFF",byte(r),byte(g),byte(b)))
            end
            colors[hex] = ink
        end
        return colors[hex]
    end
    kit.color = color
    local function create(class, alternative)
        if class then
            local ok, item = pcall(NewObject, class, screen)
            if ok and item then return item end
        end
        -- Some clients export only part of the UMG constructors. Take an
        -- unused native child in that case, without opening a second window.
        local donor = LoadWidget("/Game/UI/UMG/Common/Widgets/uw_screen_item.uw_screen_item_C")
        kit.templates[#kit.templates+1] = donor
        local widget = donor[alternative]
        widget:RemoveFromParent()
        return widget
    end
    function kit.detach()
        for i = #kit.nodes, 1, -1 do kit.nodes[i]:RemoveFromParent() end
        kit.nodes = {}
    end
    function kit.commit()
        if headerRoot then return 0 end
        if screen.StopAllAnimations then screen:StopAllAnimations() end
        for _, w in ipairs({screen.ScrollContent,screen.BtnOk,screen.BtnSubmit}) do
            WidgetUtils.Collapsed(w,true)
        end
        -- Only this freshly opened instance belongs to us. Nothing in the
        -- game's shared Screen template or other open windows is changed.
        for _, child in ipairs(stock) do
            WidgetUtils.Collapsed(child,true)
            if child.SetRenderOpacity then child:SetRenderOpacity(0) end
            if child.RemoveFromParent then child:RemoveFromParent() end
        end
        return #stock
    end
    function kit.switch(name)
        if pane == name then return end
        pane = name
        for _,node in ipairs(panes) do node.show(node.requested) end
    end
    function kit.move(element, x, y, w, h)
        if element.x==x and element.y==y and element.w==w and element.h==h then return end
        element.x,element.y,element.w,element.h = x,y,w,h
        element.slot:SetPosition(v((x-W/2)*scale, (y-H*anchorY)*scale))
        element.slot:SetSize(v(w*scale, h*scale))
    end
    function kit.add(widget, x, y, w, h, z, interactive)
        local slot = root:AddChildToCanvas(widget)
        kit.nodes[#kit.nodes+1] = widget
        slot:SetAnchors(anchors)
        slot:SetZOrder(8000 + (kit.layer or 0) + z)
        local element = {widget=widget,slot=slot,pane=kit.pane}
        if element.pane then panes[#panes+1] = element end
        kit.move(element, x,y,w,h)
        function element.show(on)
            element.requested = on
            local shown = on and (not element.pane or element.pane == pane)
            if element.shown == shown then return end
            element.shown = shown
            widget:SetVisibility(element.shown and (interactive and vis.Visible or vis.HitTestInvisible) or vis.Collapsed)
        end
        element.show(true)
        return element
    end
    function kit.block(x,y,w,h,hex,z)
        local node = kit.add(NewObject(UE4.UImage,screen), x,y,w,h,z or 0)
        function node.tint(fill)
            if node.hex ~= fill then
                node.widget:SetColorAndOpacity(color(fill).SpecifiedColor)
                node.hex = fill
            end
        end
        node.tint(hex)
        return node
    end
    function kit.label(x,y,w,h,px,hex,center,z)
        local widget = create(UE4.UTextBlock, "untext")
        -- Riki's own text blocks are numeric counters. Use the same Chinese
        -- typeface as the library without replacing either counter.
        if headerRoot and not fontSource then
            local ok, donor = pcall(LoadWidget, "/Game/UI/UMG/Common/Widgets/uw_screen_item.uw_screen_item_C")
            if ok and donor then fontSource = donor.untext end
        end
        -- SetFont copies the game's typeface. Adjust our private instance,
        -- keeping the source's size and material unchanged.
        if fontSource and fontSource.Font then widget:SetFont(fontSource.Font) end
        local font = widget.Font
        font.Size = math.max(10, math.floor(px * .75 * scale + .5))
        widget:SetFont(font)
        if center then widget:SetJustification(UE4.ETextJustify.Center) end
        local node = kit.add(widget, x,y,w,h,z or 4)
        function node.set(text, tint)
            if text ~= node.text then
                setLiteral(widget, text)
                node.text = text
            end
            tint = tint or hex
            if tint ~= node.hex then
                widget:SetColorAndOpacity(color(tint))
                node.hex = tint
            end
        end
        node.set("")
        return node
    end
    function kit.button(x,y,w,h,px,text,click)
        local base = kit.block(x,y,w,h,"DFE5EE",2)
        local caption = kit.label(x+4,y+(h-px*1.4)/2,w-8,px*1.5,px,"20314A",true)
        local hit = create(UE4.UButton, "checked1")
        hit:SetBackgroundColor(UE4.FLinearColor(0,0,0,0))
        local button = kit.add(hit, x,y,w,h,6,true)
        button.enabled = true
        local function refresh()
            local tone = button.hover and button.enabled and button.highlight or button.fill
            base.tint(tone)
        end
        function button.style(fill, ink, highlight)
            button.fill, button.ink, button.highlight = fill, ink, highlight or fill
            refresh()
            caption.set(button.text, ink)
        end
        function button.name(value)
            button.text = value
            caption.set(value, button.ink)
        end
        function button.place(left,top,width,height,inset,trailing)
            kit.move(base,left,top,width,height)
            inset = inset or 0
            kit.move(caption,left+4+inset,top+(height-px*1.4)/2,width-8-inset-(trailing or 0),px*1.5)
            kit.move(button,left,top,width,height)
        end
        local show = button.show
        function button.show(visible)
            button.visible = visible
            if not visible then button.hover = false end
            base.show(visible)
            caption.show(visible)
            show(visible)
        end
        function button.enable(on)
            button.enabled = on
            hit:SetIsEnabled(on)
            refresh()
        end
        button.text, button.visible = text, true
        button.style("DFE5EE","20314A","CFD9E6")
        hit.OnClicked:Add(screen,function()
            if button.shown and button.enabled then click() end
        end)
        if hit.OnHovered and hit.OnUnhovered then
            hit.OnHovered:Add(screen,function() button.hover = true refresh() end)
            hit.OnUnhovered:Add(screen,function() button.hover = false refresh() end)
        end
        return button
    end
    function kit.bounds()
        -- Convert the current viewport to the same centered coordinates as kit.move.
        local size = layout.GetViewportSize(screen)
        local k = layout.GetViewportScale(screen) * scale
        if k <= 0 then return 0,0,W,H end
        local w,h = size.X/k, size.Y/k
        return (W-w)/2,(H-h)/2,w,h
    end
    function kit.cover(onClick)
        local hit = create(UE4.UButton, "checked1")
        hit:SetBackgroundColor(UE4.FLinearColor(0,0,0,0))
        local target = kit.add(hit,0,0,W,H,12,true)
        hit.OnClicked:Add(screen,function() if target.shown then onClick() end end)
        return target
    end
    function kit.backdrop()
        local _,_,w,h = kit.bounds()
        local mask = NewObject(UE4.UImage,screen)
        mask:SetColorAndOpacity(UE4.FLinearColor(.008,.016,.032,.48))
        kit.add(mask,(W-w)/2,(H-h)/2,w,h,-1,true)
    end
    return kit
end
