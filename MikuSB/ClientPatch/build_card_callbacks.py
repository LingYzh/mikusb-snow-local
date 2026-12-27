"""Build readable card and profile callbacks from the matching client scripts."""
from __future__ import annotations
import argparse
import json
from pathlib import Path


def once(text: str, old: str, new: str) -> str:
    if text.count(old) != 1:
        raise ValueError(f"Expected one copy of {old!r}")
    return text.replace(old, new)


def formation(text: str) -> str:
    text = once(text, "if curTbLineup == nil then InCallback() return end",
                "if curTbLineup == nil then Formation.bReq_UpdateLineup = false InCallback() return end")
    return once(text, "function Formation.Rsp_UpdateLineup()\n    UI.CloseConnection()\n    Formation.bReq_UpdateLineup = false",
                """function Formation.Rsp_UpdateLineup(reply)
    UI.CloseConnection()
    Formation.bReq_UpdateLineup = false
    if type(reply) == 'table' and reply.sErr then
        Formation.SaveLineup_Handle = nil
        return UI.ShowTip(reply.sErr)
    end""")


def role(text: str) -> str:
    text = once(text, "        Id = InItem:Id(),\n        tbMaterials = tbMats",
                """        Id = InItem:Id(),
        nBeforeLevel = InItem:EnhanceLevel(),
        nBeforeExp = InItem:Exp(),
        tbMaterials = tbMats""")
    text = once(text, '    RoleCard.tbConsumes = {}\n    if RoleCard.LvUpCallBack then',
                """    RoleCard.tbConsumes = {}
    if type(rsp) == 'table' and rsp.sErr then
        RoleCard.LvUpCallBack = nil
        RoleCard.IsChange = false
        return UI.ShowTip(rsp.sErr)
    end
    if RoleCard.LvUpCallBack then""")
    text = once(text, '    me:CallGS("GirlCard_ProLevelPromote", json.encode({nID = nID}))',
                """    local card = me:GetItem(nID)
    me:CallGS("GirlCard_ProLevelPromote", json.encode({nID = nID, nBeforeProLevel = card and card:ProLevel()}))""")
    return once(text, 's2c.Register("GirlCard_ProLevelPromote", function()\n    UI.CloseConnection()',
                """s2c.Register("GirlCard_ProLevelPromote", function(reply)
    UI.CloseConnection()
    if type(reply) == 'table' and reply.sErr then
        RoleCard.ProLevelPromoteBack = nil
        return UI.ShowTip(reply.sErr)
    end""")


def role_break(text: str) -> str:
    text = once(text, '    local cmd = {nCardId = pCard:Id()}',
                '    local cmd = {nCardId = pCard:Id(), nBreakLv = pCard:Break() + 1}')
    return once(text, 's2c.Register("GirlCard_UpByBreak", function(InParam)\n    UI.CloseConnection()',
                """s2c.Register("GirlCard_UpByBreak", function(InParam)
    UI.CloseConnection()
    if type(InParam) == 'table' and InParam.sErr then
        RBreak.ByBreakCallBack = nil
        return UI.ShowTip(InParam.sErr)
    end""")


def fashion(text: str) -> str:
    return once(text, '    "GirlSkin_Change",\n    function()\n        UI.CloseConnection()',
                """    "GirlSkin_Change",
    function(reply)
        UI.CloseConnection()
        if type(reply) == 'table' and reply.sErr then
            Fashion.ChangeSkinCallBack = nil
            return UI.ShowTip(reply.sErr)
        end""")


def lobby(text: str) -> str:
    return once(text, 's2c.Register("PlayerSetting_ChangeShowCard", function()\n    UI.CloseConnection()',
                """s2c.Register("PlayerSetting_ChangeShowCard", function(reply)
    UI.CloseConnection()
    if type(reply) == 'table' and reply.sErr then return UI.ShowTip(reply.sErr) end""")


def room(text: str) -> str:
    return once(text, 's2c.Register("RecordConfession", function(info)',
                """s2c.Register("RecordConfession", function(info)
    if type(info) == 'table' and info.sErr then return UI.ShowTip(info.sErr) end""")


def background(text: str) -> str:
    text = once(text, 'function RandomShowGirl.SetRandomMainBg(b3D, tbId, pCallBack)',
                """local backgroundRevision = 0
s2c.Register("RandomShowGirl_SetMainBg", function(reply)
    if type(reply) ~= "table" or not reply.sErr or reply.nLocalRequest ~= backgroundRevision or not me then return end
    me:SetClientAttribute(RandomShowGirl.GID, RandomShowGirl.SID_BGMode, reply.nMode or 0)
    RandomShowGirl.nCacheMainSkinId = nil
    RandomShowGirl.Init()
    UI.ShowTip(reply.sErr)
end)

function RandomShowGirl.SetRandomMainBg(b3D, tbId, pCallBack)""")
    text = once(text, "\t\tme:CallGS('RandomShowGirl_SetMainBg', json.encode({b3D = b3D, tbId = sortTb}))",
                "\t\tbackgroundRevision = backgroundRevision % 2147483647 + 1\n"
                "\t\tme:CallGS('RandomShowGirl_SetMainBg', json.encode({b3D = b3D, tbId = sortTb, nLocalRequest = backgroundRevision}))")
    return once(text, "EventSystem.On(Event.Logined, function(bReconnected)",
                "EventSystem.On(Event.Logined, function(bReconnected)\n\tbackgroundRevision = backgroundRevision % 2147483647 + 1")


ADAPTERS = {
    "Formation/Formation.lua": formation,
    "UMG/Role/RoleCard.lua": role,
    "Item/RoleBreak.lua": role_break,
    "Item/Fashion.lua": fashion,
    "Setting/PlayerSetting.lua": lobby,
    "Preview/PreviewSkin.lua": room,
    "Preview/RandomShowGirl.lua": background,
}


def compose(source: Path, output: Path):
    if output.resolve().is_relative_to(source.resolve()):
        raise ValueError("Choose an independent review directory")
    staged = {name: transform((source / name).read_text(encoding="utf-8-sig"))
              for name, transform in ADAPTERS.items()}
    for name, body in staged.items():
        path = output / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(body, encoding="utf-8", newline="\n")
    return list(staged)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    print(json.dumps(compose(args.source, args.output), indent=2))
