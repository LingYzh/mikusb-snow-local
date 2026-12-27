-- One reusable picture per card. Only a shard needs the second layer.
-- Use the game's item-list mask without constructing a bag or binding events.
local function makeSeasonMask(kit, base, order)
    local donor = LoadWidget("/Game/UI/UMG/Widgets/uw_widgets_item_list.uw_widgets_item_list_C")
    local panel, portrait = donor and donor.PanelPiece, donor and donor.ImgPiece
    if not panel or not portrait then return end
    local parent = portrait
    while parent and parent ~= panel do parent = parent:GetParent() end
    if parent ~= panel then return end
    panel:RemoveFromParent()
    kit.templates[#kit.templates+1] = donor
    local layer = kit.add(panel,base.x,base.y,base.w,base.h,order)
    layer.show(false)
    return {element=layer,portrait=portrait,quality=donor.ImgPieceQuality}
end

local seasonSizes = {}
local function noteSeasonSize(widget, entry, painting, large)
    local variant = entry.kind == "weapon" and entry.gdpl[2] or 0
    local key = entry.kind.."/"..variant.."/"..painting..(large and "/large" or "/card")
    if seasonSizes[key] then return end
    local size = widget.Brush and widget.Brush.ImageSize
    if not size then return end
    seasonSizes[key] = true
    modHost.log("info","center.art",string.format("source=%s size=%.0fx%.0f",key,size.X,size.Y))
end

local function makeSeasonArt(kit,x,y,w,h,order)
    local base = kit.add(NewObject(UE4.UImage,kit.screen),x,y,w,h,order)
    local mask, art = nil, {}
    local function compose(entry)
        -- Creating the layer can happen after the first draw. Give it the
        -- same lifetime and pane as the base regardless of the current tab.
        if mask == nil then
            local pane = kit.pane
            kit.pane = base.pane
            local ok, layer = pcall(makeSeasonMask,kit,base,order+1)
            kit.pane = pane
            mask = ok and layer or false
        end
        if not mask or not loadSeasonImage(base.widget,entry.icon,"item") then return end
        if not loadSeasonImage(mask.portrait,entry.face,"piece")
            and not loadSeasonImage(mask.portrait,entry.ownerIcon,"piece") then return end
        local shade = Color and Color.tbShadowHex and Color.tbShadowHex[entry.color]
        if shade and mask.quality then
            mask.quality:SetColorAndOpacity(UE4.FLinearColor(shade.R,shade.G,shade.B,shade.A))
        end
        return true
    end
    local function bind(id, entry, large)
        if not entry then return loadSeasonImage(base.widget,id) end
        if entry.piece then
            local ok, ready = pcall(compose,entry)
            if ok and ready then
                art.masked = true
                return true
            end
            -- Never count an empty hexagon as a picture. Without a usable
            -- mask, draw the correct character on its own or display text.
            return loadSeasonImage(base.widget,entry.face,"piece")
                or loadSeasonImage(base.widget,entry.ownerIcon,"role",large)
        end
        local ready, painting = loadSeasonImage(base.widget,id,entry.kind,large)
        if ready then noteSeasonSize(base.widget,entry,painting,large) end
        return ready
    end
    function art.load(id, entry, large)
        art.masked = false
        local ok, ready = pcall(bind,id,entry,large)
        return ok and ready or false
    end
    function art.show(on)
        base.show(on)
        if mask then mask.element.show(on and art.masked) end
    end
    function art.place(left,top,width,height)
        local size = base.widget.Brush and base.widget.Brush.ImageSize
        local sw, sh = width, height
        if size and size.X > 0 and size.Y > 0 then
            local scale = math.min(width/size.X,height/size.Y)
            sw, sh = size.X*scale, size.Y*scale
        end
        kit.move(base,left+(width-sw)/2,top+(height-sh)/2,sw,sh)
        if art.masked then kit.move(mask.element,base.x,base.y,sw,sh) end
    end
    return art
end
