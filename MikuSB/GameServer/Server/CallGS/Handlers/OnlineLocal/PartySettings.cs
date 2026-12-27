using MikuSB.GameServer.Game.OnlineLocal;
using System.Text.Json;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;

[CallGSApi("PartyLogic_SetFightCard")]
[CallGSApi("PartyLogic_SetSkillID")]
[CallGSApi("PartyLogic_SetMatchId")]
[CallGSApi("PartyLogic_SetMatchMode")]
[CallGSApi("PartyLogic_SetRandomMapId")]
[CallGSApi("PartyLogic_CheckFirstSign")]
[CallGSApi("PartyLogic_SetFirstSign")]
[CallGSApi("PartyLogic_SetTitle")]
[CallGSApi("PartyLogic_SetTitleShow")]
internal sealed class PartySettings : OnlineAction
{
    internal override Task<JsonNode> Apply(OnlineState p, string api, JsonObject req, JsonArray? list) =>
        Task.FromResult<JsonNode>(Change(p, api, req));

    private static JsonObject Change(OnlineState p, string api, JsonObject req)
    {
        var id = req.Number("nId");
        switch (api)
        {
            case "PartyLogic_SetFightCard":
                if (Row("party/party_card", id, "ID") is not { } card ||
                    card.Number("LevelLimit") > p.Get(138, 62) / 1000 ||
                    card["tbCondition"] is JsonObject or JsonArray) return Error();
                p.Set(23, 16, id);
                break;
            case "PartyLogic_SetSkillID":
                var first = req.Number("nId1");
                var second = req.Number("nId2");
                if (!Skill(first, 1) || !Skill(second, 2)) return Error();
                p.Set(23, 18, first | (second << 16));
                break;
            case "PartyLogic_SetMatchId":
                if (Row("party/party_matching", id, "ID") == null) return Error();
                p.Set(23, 17, id);
                break;
            case "PartyLogic_SetMatchMode":
                if (!req.TryUInt("nSingle", out var single) || single > 1) return Error();
                p.Set(23, 19, single);
                break;
            case "PartyLogic_SetRandomMapId":
                return Maps(p, req, id);
            case "PartyLogic_SetFirstSign":
            case "PartyLogic_CheckFirstSign":
                if (Mode(id) is not { } mode || mode.Number("Type") != 7) return Error();
                var teach = 0u;
                if (api == "PartyLogic_CheckFirstSign" && (!req.TryUInt("nTeach", out teach) || teach > 1 ||
                    teach != 0 && mode["CustomData"].At(2) == 0)) return Error();
                p.Set(146, 0, teach);
                break;
            case "PartyLogic_SetTitle":
                if (!req.TryUInt("nId", out id) || id != 0 &&
                    (Row("party/party_title", id, "ID") == null || p.Get(147, id) != 1)) return Error();
                p.Set(147, 0, id);
                break;
            case "PartyLogic_SetTitleShow":
                if (!req.TryUInt("nType", out var visibility) || visibility > 2) return Error();
                p.Set(148, 0, visibility);
                break;
            default:
                return Error();
        }
        return new JsonObject { ["nId"] = id };
    }

    private static bool Skill(uint id, uint team) => Row("party/party_items", id) is { } item &&
        item.Number("TeamID") == team && item.Number("CanEquip") == 1;

    private static JsonObject Maps(OnlineState p, JsonObject req, uint id)
    {
        if (Mode(id) is not { } mode || mode.Number("Type") != 7) return Error();
        var changeMode = req.ContainsKey("nSingle");
        var maps = req["tbMapId"];
        var single = 0u;
        if (!changeMode && maps == null || changeMode && (!req.TryUInt("nSingle", out single) || single > 1))
            return Error();
        if (maps != null)
        {
            // Lua represents a cleared map selection as either [] or {}.
            if (maps is not (JsonArray { Count: <= 60 } or JsonObject { Count: 0 })) return Error();
            var selected = Numbers(maps).Distinct().ToArray();
            var enabled = Rows("party/party_handbook").Where(r => r.Number("Switch") == 1 && r.Number("MapType") == 0)
                .Select(r => r.Number("MapID")).ToHashSet();
            if (selected.Any(map => !enabled.Contains(map))) return Error();
            p.Str(103, 1, JsonSerializer.Serialize(new { nId = id, tbMapId = selected }));
        }
        if (changeMode) p.Set(23, 19, single);
        return new JsonObject { ["nSetMode"] = changeMode ? 1 : 0 };
    }
}
