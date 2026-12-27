using MikuSB.GameServer.Game.OnlineLocal;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineLogin;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;

[CallGSApi("OnlineBattlePass_ClientRefresh")]
[CallGSApi("OnlineBattlePass_LevelAward")]
[CallGSApi("OnlineBattlePass_QuestAward")]
[CallGSApi("OnlineCombineBattlePass_ClientRefresh")]
[CallGSApi("OnlineCombineBattlePass_LevelAward")]
[CallGSApi("OnlineCombineBattlePass_QuestAward")]
[CallGSApi("OnlineAssaultOpsBattlePass_ChangeBP")]
[CallGSApi("OnlineAssaultOpsBattlePass_LevelAward")]
[CallGSApi("OnlineAssaultOps_QuestAward")]
internal class OnlinePasses : OnlineAction
{
    private static JsonObject Times(JsonObject row) => new()
    {
        ["nId"] = row.Number("Id"), ["nStartTime"] = Start(row), ["nEndTime"] = LocalEnd
    };

    internal override async Task<JsonNode> Apply(OnlineState p, string api, JsonObject req, JsonArray? list)
    {
        var assault = api.StartsWith("OnlineAssaultOps", StringComparison.Ordinal);
        var combined = api.StartsWith("OnlineCombine", StringComparison.Ordinal);
        var table = assault ? AssaultPass : combined ? CombinedPass : NormalPass;
        var group = assault ? 184u : combined ? 138u : 125u;
        if (api.EndsWith("_ClientRefresh", StringComparison.Ordinal))
        {
            RefreshPasses(p);
            p.Resend(group);
            if (combined)
            {
                var periods = new JsonArray();
                foreach (var (type, offset) in PassOffsets)
                    if (Row(table, p.Get(group, offset + 1)) is { } active && active.Number("Type") == type)
                        periods.Add(Times(active));
                return periods;
            }
            if (Row(table, p.Get(group, 1)) is not { } current) return Error("ui.TxtNotOpen");
            if (!assault) return Times(current);
            p.Resend(183);
            return new JsonObject { ["nId"] = p.Get(184, 1), ["nMaxId"] = p.Get(184, 2) };
        }

        var id = api == "OnlineAssaultOps_QuestAward" ? p.Get(184, 1) : req.Number("nId");
        if (Row(table, id) is not { } pass || pass.Number("ExpStep") == 0) return Error();
        var offsetSid = 0u;
        var typeId = pass.Number("Type");
        if (combined && !PassOffsets.TryGetValue(typeId, out offsetSid)) return Error();
        var expSid = assault ? 11 + 2 * (id - 1) : offsetSid + 2;
        if (assault)
        {
            if (id > p.Get(184, 2) || (p.Get(184, expSid + 1) & 1) == 0) return Error();
            if (api == "OnlineAssaultOpsBattlePass_ChangeBP")
            {
                p.Set(184, 1, id);
                return new JsonObject { ["nId"] = id };
            }
        }
        else if (id != p.Get(group, offsetSid + 1)) return Error("ui.TxtNotOpen");

        var requested = Requested(req["tbIdList"]);
        if (requested.Length == 0) return Error();
        JsonArray awards;
        if (api.EndsWith("_QuestAward", StringComparison.Ordinal))
        {
            if (assault)
            {
                var mode = Mode(req.Number("nOnlineId"));
                if (mode == null || mode.Number("Type") != 13 || mode["CustomData"].At(0) != p.Get(183, 3) ||
                    Row(Seasons, p.Get(183, 3)) is not { } season) return Error();
                var tasks = Tasks(season, "DailyQuest", "WeeklyQuest", "ActivityQuest", "AccumulateQuest");
                OnlineItems.CheckProgress(p);
                awards = await OnlineRewards.ClaimQuests(p, tasks, requested, group, expSid);
                OnlineItems.CheckProgress(p);
            }
            else
            {
                if (typeId == 8) OnlineItems.WeaponProgress(p);
                // Param2 in the experience box selects the mode. The original pass uses tower defense.
                uint expType = typeId switch { 0 or 5 => 1, 6 => 2, 7 => 3, 8 => 4, 10 => 5, 9 => 6, _ => 0 };
                awards = await OnlineRewards.ClaimQuests(p, Tasks(pass, "Daily", "Weekly", "Normal"),
                    requested, group, expSid, expType);
            }
        }
        else
        {
            var level = p.Get(group, expSid) / pass.Number("ExpStep");
            var tiers = Rows(table + "_award").Where(r => r.Number("Id") == id)
                .ToDictionary(r => r.Number("Level"));
            var items = new List<uint[]>();
            var space = new OnlineRewards.ClaimSpace(p);
            foreach (var tier in requested)
            {
                if (tier == 0 || tier > level || assault && tier > 30 ||
                    !tiers.TryGetValue(tier, out var row)) continue;
                var sid = assault ? expSid + 1 : offsetSid + 10 + tier / 30;
                var bit = 1u << (int)(assault ? tier : tier % 30);
                var mask = p.Get(group, sid);
                var award = Numbers(row["AwardList"]);
                if ((mask & bit) != 0) continue;
                if (!space.OwnsProfile(award))
                {
                    if (!space.TryReserve(award)) continue;
                    items.Add(award);
                }
                p.Set(group, sid, mask | bit);
            }
            awards = await p.Grant(items);
        }
        return new JsonObject { ["nId"] = id, ["tbAwardList"] = awards };
    }
}
