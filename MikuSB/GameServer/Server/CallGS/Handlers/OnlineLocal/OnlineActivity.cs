using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;

[CallGSApi("OnlineActivity_SetProfession")]
[CallGSApi("OnlineActivity_SetOnlineTrial")]
[CallGSApi("OnlineActivity_QuestAward")]
[CallGSApi("Online_CostVigour")]
[CallGSApi("Online_WeeklyAward")]
[CallGSApi("Online_ClientLog")]
[CallGSApi("Online_RecordPartySpectateLog")]
internal class OnlineActivity : OnlineAction
{
    internal sealed class Counters
    {
        internal long Client;
        internal long Spectate;
    }

    // Retain only per-session counts, never raw log contents or an external reporting receipt.
    private static readonly ConditionalWeakTable<PlayerInstance, Counters> Logs = new();
    internal static Counters Counts(PlayerInstance player) => Logs.GetOrCreateValue(player);

    internal override async Task<JsonNode> Apply(OnlineState p, string api, JsonObject req, JsonArray? list)
    {
        switch (api)
        {
            case "Online_ClientLog":
                Interlocked.Increment(ref Counts(p.Player).Client);
                Game.Diagnostics.LocalGameMetrics.TryRecord(api, req);
                return new JsonObject();
            case "Online_RecordPartySpectateLog":
                Interlocked.Increment(ref Counts(p.Player).Spectate);
                Game.Diagnostics.LocalGameMetrics.TryRecord(api, req);
                return new JsonObject();
            case "OnlineActivity_Request":
                OnlineLogin.RefreshModes(p);
                p.Resend(23);
                var response = new JsonObject { ["nId"] = p.Get(23, 3), ["nWeeklyPoint"] = p.Get(23, 1) };
                LocalPractice.Advertise(p.Player, req, response);
                return response;
            case "Online_CostVigour":
                if (req.Flag("bOpen") is not { } enabled) return Error();
                if (enabled && Mode(p.Get(23, 3)) is { } current && p.Player.Data.Vigor < current.Number("ConsumeVigor"))
                    return Error("tip.online_NoVigour");
                // This switch records a preference. Only a real battle can charge vigor.
                p.Set(23, 5, enabled ? 1u : 0);
                return new JsonObject { ["bOpen"] = enabled };
            case "Online_WeeklyAward":
                if (list == null) return Error();
                var awards = await OnlineRewards.ClaimTiers(p, Rows("online/reward"), Requested(list),
                    23, 2, p.Get(23, 1), "Point");
                return new JsonObject { ["tbAwardList"] = awards };
        }

        var id = req.Number("nId");
        if (Mode(id) is not { } mode) return Error();
        var type = mode.Number("Type");
        switch (api)
        {
            case "Online_FirstPop":
                if (id >= 300) return Error();
                var sid = 20 + id / 30;
                p.Set(23, sid, p.Get(23, sid) | 1u << (int)(id % 30));
                return new JsonObject();
            case "OnlineActivity_SetProfession":
                var profession = req.Number("nProf");
                if (type is not (2 or 5) || profession is < 1 or > 3) return Error();
                p.Set(23, Sid(id, 4), profession);
                return new JsonObject { ["nId"] = id, ["nProf"] = profession };
            case "OnlineActivity_SetOnlineTrial":
                if (type is not (6 or 8 or 9 or 10 or 12 or 13) ||
                    !req.TryUInt("nTrialId", out var trial) || trial != 0 && !Numbers(mode["TrialID"]).Contains(trial))
                    return Error();
                p.Set(23, 15, trial);
                p.Set(23, Sid(id, 2), trial);
                return new JsonObject { ["nId"] = id, ["nTrialId"] = trial };
            case "OnlineActivity_QuestAward":
                if (type != 2 || Row("activity/activities", mode["CustomData"].At(0)) is not { } activity ||
                    ScriptRequest.Text(activity["Class"]) != "activity_quest") return Error();
                var items = await OnlineRewards.ClaimQuests(p, Tasks(activity, "Daily", "Weekly", "Normal"),
                    Requested(req["tbIdList"]));
                return new JsonObject { ["nId"] = id, ["tbAwardList"] = items };
            default:
                return Error();
        }
    }
}
