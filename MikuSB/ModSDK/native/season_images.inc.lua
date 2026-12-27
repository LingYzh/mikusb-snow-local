-- Plain UImage has no PaintingType. Resolve the template's painting here,
-- then let the game's Resource.Get and GetTexture apply local substitutions.
-- The square inventory icons are already tightly cropped in the atlas.
-- Use the 400 portrait and the weapon illustration before those icons.
local seasonPaintings = {
    role={"p5","p4","p2","p3"}, weapon={"p7","p2","p3"},
    item={"p2","p3"}, piece={"p2","p3"}
}
local seasonPortraits = {"p4","p5","p2","p3"}
local movieIcons = {role={"p2","p3","p5","p4"}, weapon={"p2","p7","p3"}}

local function seasonImageId(id)
    return type(id) == "number" and id > 0 and id % 1 == 0
end

local function seasonAssetAllowed(asset, kind, painting)
    if kind == nil then return asset:match("^UI/Picture/") end
    if kind == "role" or kind == "piece" then
        if painting == "p4" or painting == "p5" then
            return asset:match("^UI/Pose/Girl/") or asset:match("^UI/Iterative/Pose/Girl/")
        end
        return asset:match("^UI/Icon/GirlIcon/")
    end
    if kind == "weapon" then return asset:match("^UI/Icon/Arms/") end
    if kind == "item" then return asset:match("^UI/Icon/Props/") or asset:match("^UI/Icon/Gift/") end
end

local function bindSeasonImage(widget, id, kind, painting)
    local path = Resource.Get(id)
    if type(path) ~= "string" then return end
    local asset, object = path:match("^/Game/(UI/[%w_/-]+/[%w_-]+)%.([%w_-]+)$")
    if not asset or asset:find("//",1,true) or not seasonAssetAllowed(asset,kind,painting)
        or asset:match("([^/]+)$"):lower() ~= object:lower()
        or not UE4.UUMGLibrary.IsFileExist(asset .. ".uasset") then return end
    local texture = GetTexture(widget, id)
    if not texture then return end
    if (UE4.UPaperSprite and texture:Cast(UE4.UPaperSprite))
        or (UE4.ULocalizedTexture and texture:Cast(UE4.ULocalizedTexture)) then
        widget:SetBrushFromAtlasInterface(texture,true)
    elseif UE4.UMaterialInterface and texture:Cast(UE4.UMaterialInterface) then
        widget:SetBrushFromMaterial(texture)
    else
        widget:SetBrushFromTexture(texture,true)
    end
    return true
end

local function loadSeasonImage(widget, id, kind, large)
    if not widget or not seasonImageId(id) or not Resource or not Resource.Get or not GetTexture
        or not UE4 or not UE4.UUMGLibrary or not UE4.UUMGLibrary.IsFileExist then return end
    if kind == nil then return bindSeasonImage(widget,id) end
    local choices = large == "thumbnail" and movieIcons[kind]
        or kind == "role" and large and seasonPortraits or seasonPaintings[kind]
    if not choices or not Resource.GetPaintingID then return end
    for _, painting in ipairs(choices) do
        local resourceId = Resource.GetPaintingID(id,painting)
        if seasonImageId(resourceId) and bindSeasonImage(widget,resourceId,kind,painting) then
            return true,painting
        end
    end
end
