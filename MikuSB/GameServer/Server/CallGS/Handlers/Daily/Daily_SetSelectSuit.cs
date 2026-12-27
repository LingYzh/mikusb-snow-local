using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Daily;

[CallGSApi("Daily_SetSelectSuit")]
public sealed class Daily_SetSelectSuit : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        DailyLogistics.Handle(connection, param, claim: false);
}

[CallGSApi("Daily_GetGuaranteeReward")]
public sealed class Daily_GetGuaranteeReward : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        DailyLogistics.Handle(connection, param, claim: true);
}

internal static class DailyLogistics
{
    // The two dungeon panels read the suit in the high 16 bits and progress in the low 16.
    private const uint Group = 102;

    internal static void Record(PlayerInstance player, NtfSyncPlayer sync, DailyLevelExcel level, uint attempts)
    {
        if (level.Guarantee == 0 || attempts == 0 ||
            !GameData.DailySuits.TryGetValue(level.Type, out var suits) || suits.Count == 0)
            return;

        var attr = RewardGrant.GetOrCreateAttr(player, Group, level.Type);
        var suit = attr.Val >> 16;
        if (!suits.Contains(suit))
            suit = suits[0];
        var total = (attr.Val & 0xffff) + (ulong)level.Guarantee * attempts;
        attr.Val = suit << 16 | (uint)Math.Min(ushort.MaxValue, total);
        RewardGrant.SyncAttr(player, sync, attr);
    }

    internal static async Task Handle(Connection connection, string param, bool claim)
    {
        var api = claim ? "Daily_GetGuaranteeReward" : "Daily_SetSelectSuit";
        var sync = new NtfSyncPlayer();
        var response = await Apply(connection.Player!, ScriptRequest.Parse(param), claim, sync);
        // Both callbacks stop on false. An empty table would open GainItem with a nil item.
        await CallGSRouter.SendScript(connection, api, response?.ToJsonString() ?? "false", sync);
    }

    internal static async Task<JsonObject?> Apply(PlayerInstance player, JsonObject? request, bool claim, NtfSyncPlayer sync)
    {
        var category = ScriptRequest.UInt(request?["Type"]);
        var suit = ScriptRequest.UInt(request?["Suit"]);
        if (!GameData.DailyCategories.TryGetValue(category, out var config) || config.Guarantee == 0 ||
            !GameData.DailySuits.TryGetValue(category, out var suits) || !suits.Contains(suit) ||
            request?["bDlc"] is { } flag && (flag is not JsonValue value || !value.TryGetValue<bool>(out var dlc) || dlc != (category == 7)))
            return null;

        var current = player.Data.Attrs.FirstOrDefault(a => a.Gid == Group && a.Sid == category)?.Val ?? 0;
        var progress = current & 0xffff;
        var result = new JsonObject { ["SuitId"] = suit };
        if (claim)
        {
            if (current >> 16 != suit || progress < config.Guarantee)
                return null;
            var members = GameData.SupportCardData.Where(x =>
                x.Genre == 3 && x.Particular == suit && x.Level == 1 && !x.IsClosed).ToArray();
            if (members.Length == 0)
                return null;
            var member = members[Random.Shared.Next(members.Length)];
            var card = await player.InventoryManager.AddSupportCardItem(member.Detail, suit, member.Level, sendPacket: false);
            if (card == null)
                return null;
            sync.Items.Add(card.ToProto());
            OfflineActivityQuests.RecordEvent(player, sync, 3, 3, 1);
            OfflineActivityQuests.RecordSevenDayInventory(player, sync);
            result["tbItem"] = RewardGrant.ToAwardArray([[member.Genre, member.Detail, suit, member.Level, 1]]);
            progress -= config.Guarantee;
        }

        var attr = RewardGrant.GetOrCreateAttr(player, Group, category);
        attr.Val = suit << 16 | progress;
        RewardGrant.SyncAttr(player, sync, attr);
        if (claim)
            RewardGrant.Save(player);
        else if (current != attr.Val)
            DatabaseHelper.SaveDatabaseType(player.Data);
        return result;
    }
}
