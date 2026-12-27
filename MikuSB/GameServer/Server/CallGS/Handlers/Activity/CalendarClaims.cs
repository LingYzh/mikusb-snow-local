using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("PlayerReturn_GetReward")]
[CallGSApi("Activity_ReSign")]
internal sealed class CalendarClaims : OfflineActionHandler
{
    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        if (args is not JsonObject request) return (LocalTables.Error(), null);
        if (api == "PlayerReturn_GetReward" && LocalTables.Value(request, "nId") == 604)
        {
            using var receipt = new ActivityReceipt(player);
            var calendar = new OfflineCalendarEvents(player, receipt.Sync);
            var response = await calendar.ClaimReturn(request, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), receipt);
            return response == null ? (LocalTables.Error(), null) : (response, receipt.Sync);
        }

        var sync = new NtfSyncPlayer();
        var result = api == "PlayerReturn_GetReward" ?
            await new OfflineCalendarEvents(player, sync).ClaimReturn(request, DateTimeOffset.UtcNow.ToUnixTimeSeconds()) :
            await ReSign(player, sync, request);
        if (sync.Custom.Count > 0 || sync.Items.Count > 0) RewardGrant.Save(player);
        return (result ?? LocalTables.Error(), sync);
    }

    internal static async Task<JsonObject?> ReSign(PlayerInstance player, NtfSyncPlayer sync, JsonObject request)
    {
        var id = ScriptRequest.UInt(request["nId"]);
        if (ScriptRequest.UInt(request["nType"]) != 2 || !OfflineActivityState.IsPublished(id)) return null;
        var rule = LocalTables.Rows("activity/activities").FirstOrDefault(row =>
            LocalTables.Value(row, "Id") == id && ScriptRequest.Text(row["Class"]) == "signin_monthly");
        if (rule == null || !TryReSignPrice(rule, out var cash, out var cost) ||
            !OfflineSignRewards.Activities.TryGetValue(id, out var shortSign) || !shortSign) return null;

        var today = OfflineActivityState.SignDayNow();
        var (day, status, last, changed) = OfflineActivityState.RefreshSign(player, id, true, today);
        if (changed)
        {
            RewardGrant.SyncAttr(player, sync, day);
            RewardGrant.SyncAttr(player, sync, status);
        }
        if (status.Val != 2 || last.Val != today || day.Val == uint.MaxValue) return null;
        var rewards = OfflineSignRewards.Get(id, day.Val + 1, true);
        if (rewards.Count == 0 || !RewardGrant.TryConsumeCash(player, sync, cash, cost)) return null;
        await RewardGrant.GrantManyAsync(player, sync, rewards);
        day.Val++;
        RewardGrant.SyncAttr(player, sync, day);
        return new JsonObject { ["nId"] = id, ["tbRewards"] = RewardGrant.ToAwardArray(rewards) };
    }

    internal static bool TryReSignPrice(JsonObject rule, out uint cash, out uint cost)
    {
        // Sign.GetResignNum defaults the quantity to one, never the currency.
        cash = LocalTables.Numbers(rule["CashID"]).FirstOrDefault();
        cost = rule["CustomData"] switch
        {
            null or JsonArray { Count: 0 } => 1,
            JsonValue value when value.TryGetValue<string>(out var text) && text.Length == 0 => 1,
            JsonArray prices => ScriptRequest.UInt(prices[0]),
            _ => 0
        };
        return cash != 0 && cost != 0;
    }
}

[CallGSApi("Activity_SetRoleFestivalMessageBeRead")]
internal sealed class FestivalMessageRead : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var calendar = new OfflineCalendarEvents(player, sync);
        var ok = calendar.ReadMessage(ScriptRequest.UInt(ScriptRequest.Parse(param)?["nGirlId"]));
        if (sync.Custom.Count > 0) RewardGrant.Save(player);
        await CallGSRouter.SendScript(connection, ok ? "SetRoleFestivalMessageBeReadSuccess" :
            "SetRoleFestivalMessageFocusClose", "{}", sync);
    }
}

[CallGSApi("Activity_GetRoleFestivalLevelReward")]
internal sealed class FestivalMessageClaim : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var request = ScriptRequest.Parse(param);
        var calendar = new OfflineCalendarEvents(player, sync);
        var result = await calendar.ClaimMessages(ScriptRequest.UInt(request?["nId"]),
            ScriptRequest.UInt(request?["nMessageNum"]));
        if (result != null) RewardGrant.Save(player);
        await CallGSRouter.SendScript(connection, result != null ? "GetRoleFestivalLevelRewardSuccess" :
            "SetRoleFestivalMessageFocusClose", result?.ToJsonString() ?? "{}", sync);
    }
}

[CallGSApi("Activity_MarkTip")]
[CallGSApi("ReservationReward_Gain")]
internal sealed class ActivityNotices : OfflineImmediateAction
{
    internal override string ResponseApi(string api) => api == "Activity_MarkTip" ? api : "";

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        if (args is not JsonObject request) return (LocalTables.Error(), null);
        if (api == "ReservationReward_Gain")
        {
            // The lobby emits this when mail opens. No local reservation roster or award
            // template exists, so record the check without setting the 110/1 paid flag.
            if (!player.Data.StrAttrs.Any(a => a.Gid == OfflineState.ServerGroup && a.Sid == 511))
            {
                OfflineState.Write(player, 511, new { checkedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
                DatabaseHelper.SaveDatabaseType(player.Data);
            }
            return (LocalTables.Error("ui.TxtNotOpen"), null);
        }
        var sub = ScriptRequest.UInt(request["nSubId"]);
        var group = 0u;
        if (sub is 0 or > ushort.MaxValue || request.TryGetPropertyValue("nGId", out var raw) &&
            (raw is not JsonValue value || !value.TryGetValue<uint>(out group) || group > ushort.MaxValue))
            return (LocalTables.Error(), null);
        // Sign.MarkTipGId has no definition in this build. Keep the client-supplied pair
        // in a private list instead of using it as an arbitrary attribute write.
        var notices = OfflineState.Read<HashSet<uint>>(player, 512);
        var key = (group << 16) | sub;
        if (notices.Count >= 512 && !notices.Contains(key)) return (LocalTables.Error(), null);
        if (notices.Add(key))
        {
            OfflineState.Write(player, 512, notices);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }
        return (new JsonObject { ["nSubId"] = sub, ["nGId"] = group }, null);
    }
}
