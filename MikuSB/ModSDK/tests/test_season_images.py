"""Replay the native brush loader with no client assets or resource dumps."""
import unittest

import modsdk_core as core
import modsdk_native as native


FIXTURE = r"""
local paths, paint, types, missing = {}, {}, {}, {}
local lookups, probes, loads, writes = {}, {}, {}, 0
local widget = {}
local function applied(self, texture, method)
    assert(self == widget)
    writes = writes + 1
    self.id, self.method = texture.id, method
end
function widget:SetBrushFromTexture(t, fit) assert(fit) applied(self,t,"texture") end
function widget:SetBrushFromAtlasInterface(t, fit) assert(fit) applied(self,t,"atlas") end
function widget:SetBrushFromMaterial(t) applied(self,t,"material") end
UE4 = {UPaperSprite="sprite", ULocalizedTexture="localized", UMaterialInterface="material",
    UUMGLibrary={IsFileExist=function(path)
        probes[#probes+1] = path
        return not missing[path]
    end}}
Resource = {
    Get=function(id)
        assert(type(id) == "number" and id%1 == 0 and id>0)
        return paths[id]
    end,
    GetPaintingID=function(icon,style)
        assert(icon == 1210056)
        lookups[#lookups+1] = style
        return paint[style]
    end,
}
function GetTexture(w,id)
    assert(w == widget)
    loads[#loads+1] = id
    if types[id] == "missing" then return end
    return {id=id, Cast=function(self,class) return types[self.id] == class end}
end
local function image(kind, large) return loadSeasonImage(widget,1210056,kind,large) end
"""


class SeasonImages(unittest.TestCase):
    def replay(self, case):
        program = "\n".join((native._fragment("season_images"), FIXTURE, case))
        core.make_lua().execute(program, name="@" + self._testMethodName)

    def test_scene_uses_direct_id_and_native_brush_types(self):
        self.replay("""
            Resource.GetPaintingID = nil
            paths[1] = "/Game/UI/Picture/DLC10/shot.shot"
            paths[2] = "/Game/UI/Picture/Localization/DLC8/a_mul.a_Mul"
            paths[3] = "/Game/UI/Picture/DLC36/mat.mat"
            types[2], types[3] = "localized", "material"
            for id, expected in ipairs({"texture","atlas","material"}) do
                assert(loadSeasonImage(widget,id) == true)
                assert(widget.id == id and widget.method == expected)
            end
            assert(probes[1] == "UI/Picture/DLC10/shot.uasset" and #loads == 3 and writes == 3)
        """)

    def test_native_role_icons_and_large_portrait_on_the_same_widget(self):
        self.replay("""
            paint.p2, paint.p4, paint.p5 = 130540002, 130540005, 130540006
            paths[paint.p2] = "/Game/UI/Icon/GirlIcon/GirlIcon200/Frames/icon_girl024_200_png.icon_girl024_200_png"
            paths[paint.p4] = "/Game/UI/Pose/Girl/icon_girl024_800.icon_girl024_800"
            paths[paint.p5] = "/Game/UI/Pose/Girl/icon_girl024_400.icon_girl024_400"
            types[paint.p2] = "sprite"
            assert(image("role") and widget.method == "texture" and widget.id == paint.p5)
            assert(image("role",true) and widget.method == "texture" and widget.id == paint.p4)
            paths[paint.p4] = "/Game/UI/Iterative/Pose/Girl/icon_girl024_800_a.icon_girl024_800_a"
            assert(image("role",true) and probes[3] == "UI/Iterative/Pose/Girl/icon_girl024_800_a.uasset")
            assert(image("piece") and widget.method == "atlas" and widget.id == paint.p2)
            assert(table.concat(lookups,",") == "p5,p4,p4,p2" and writes == 4)
            paths[paint.p5], paths[paint.p4] = nil, nil
            assert(image("role") and widget.id == paint.p2)
        """)

    def test_portrait_fallback_skips_missing_assets_and_empty_textures(self):
        self.replay("""
            paint = {p4=4,p5=5,p2=2,p3=3}
            paths[4], paths[5] = "/Game/UI/Pose/Girl/r.r", "/Game/UI/Pose/Girl/s.s"
            paths[2], paths[3] = "/Game/UI/Icon/GirlIcon/x.x", "/Game/UI/Icon/GirlIcon/y.y"
            missing["UI/Pose/Girl/r.uasset"] = true
            assert(image("role",true) and widget.id == 5 and #loads == 1)
            types[5], types[2], types[3] = "missing", "missing", "sprite"
            assert(image("role",true) and widget.id == 3 and widget.method == "atlas")
            assert(table.concat(lookups,",") == "p4,p5,p4,p5,p2,p3")
            types[3] = "missing"
            assert(not image("role",true) and writes == 2)
        """)

    def test_weapon_and_bonus_icons_have_independent_fallbacks(self):
        self.replay("""
            paint = {p2=2,p7=7,p3=3}
            paths[7] = "/Game/UI/Icon/Arms/Wp07Icon148/Frames/w.w"
            paths[2] = "/Game/UI/Icon/Arms/Wp07Icon200/Frames/crop.crop"
            paths[3] = "/Game/UI/Icon/Arms/Wp07Icon130/Frames/u.u"
            assert(image("weapon",true) and widget.id == 7)
            assert(image("weapon") and widget.id == 7)
            paths[7] = nil
            assert(image("weapon") and widget.id == 2)
            paths[2] = nil
            assert(image("weapon") and widget.id == 3)
            paths[2] = "/Game/UI/Icon/Gift/Gift200/Frames/box.box"
            assert(image("item",true) and widget.id == 2)
            paths[2], paths[3] = nil, "/Game/UI/Icon/Props/Props130/Frames/id.id"
            assert(image("item") and widget.id == 3)
            assert(table.concat(lookups,",") == "p7,p7,p7,p2,p7,p2,p3,p2,p2,p3")
            assert(not image("piece"))
        """)

    def test_rejects_cross_category_paths_and_nonlocal_objects_before_loading(self):
        self.replay("""
            paint.p2, paint.p4 = 2, 4
            for _, value in ipairs({false, {}, "", "https://example.invalid/a.a", "/Game/UI/Picture/a",
                "/Game/UI/Picture/../tmp/a.a", "/Game/UI/Picture//a.a", "/Game/UI/Picture/x.y",
                "/Game/UI/PictureOther/x.x", "/Game/UI/Picture/a.a?x", "/Game/Mods/Picture/x.x"}) do
                paths[1] = value
                assert(not loadSeasonImage(widget,1))
            end
            paths[2] = "/Game/UI/Icon/Arms/w.w"
            paths[4] = "/Game/UI/Icon/GirlIcon/r.r"
            assert(not image("role",true) and not image("item") and not loadSeasonImage(widget,2))
            paths[2] = "/Game/UI/Picture/DLC10/scene.scene"
            assert(not image("weapon") and not image("role") and not image("item"))
            paths[2] = "/Game/UI/Pose/Girl/r.r"
            assert(not image("role") and not image("piece") and not image("other"))
            assert(#probes == 0 and #loads == 0 and writes == 0)
        """)

    def test_bad_ids_and_missing_host_capabilities_are_noops(self):
        self.replay("""
            assert(not loadSeasonImage(nil,1) and not loadSeasonImage(widget,nil))
            for _, value in ipairs({0,-1,0.5,math.huge,0/0,false,"1",{},function() end}) do
                assert(not loadSeasonImage(widget,value))
                assert(not loadSeasonImage(widget,value,"role"))
                paint.p2 = value
                assert(not image("item"))
            end
            Resource.GetPaintingID = nil
            assert(not image("role",true))
            UE4.UUMGLibrary.IsFileExist = nil
            assert(not loadSeasonImage(widget,1))
            Resource, UE4, GetTexture = nil, nil, nil
            assert(not image("weapon") and #loads == 0 and #probes == 0 and writes == 0)
            assert(_G.loadSeasonImage == nil and _G.seasonPaintings == nil)
        """)
