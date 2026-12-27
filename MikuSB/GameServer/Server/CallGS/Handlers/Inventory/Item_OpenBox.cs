using MikuSB.Data;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.Packet;
using MikuSB.Proto;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Server.CallGS.Handlers.Shop;
using MikuSB.Util;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Inventory;

internal static class ItemBoxService
{
    private static readonly Logger Logger = new("ItemBox");

    public static async Task OpenBoxAsync(Connection connection, string param)
    {
        var request = ParseObject(param);
        var itemId = ReadUInt(request?["Id"] ?? request?["nId"] ?? request?["ItemId"]);
        var countNode = request?["Count"] ?? request?["nCount"];
        var count = countNode == null ? 1u : ReadUInt(countNode);
        var player = connection.Player!;
        var item = player.InventoryManager.GetNormalItem(itemId);
        if (item == null || InventoryFlags.Protected(item) || InventoryExpiry.Expired(item, DateTimeOffset.UtcNow.ToUnixTimeSeconds()) ||
            item.ItemType != ItemTypeEnum.TYPE_USEABLE ||
            !GameData.OtherItemData.TryGetValue(item.TemplateId, out var template) ||
            template.LuaType != "itembox")
        {
            await SendError(connection, "Item_OpenBox");
            return;
        }

        uint[]? selection = null;
        int? group = null;
        if (request?["tbSelect"] is JsonArray { Count: 1 } choices && choices[0] is JsonObject choice &&
            choice["tbGDPLN"] is JsonArray row)
        {
            selection = row.Select(ReadUInt).ToArray();
            if (choice.ContainsKey("nGroup"))
                group = (int)ReadUInt(choice["nGroup"]);
        }
        var awards = count <= item.ItemCount ? ItemBoxRewards.Resolve(template.Param1, count, selection, group) : null;
        if (awards == null || !FitsAvailableSpace(player, awards))
        {
            await SendError(connection, "Item_OpenBox");
            return;
        }

        // Build one sync packet: consume the source first, then grant every
        // configured fixed/random/selected reward from item/box.json.
        var sync = new NtfSyncPlayer();
        using var receipt = new ShopReceipt(player);
        if (!RewardGrant.TryConsumeItem(player, sync, item, count))
        {
            await SendError(connection, "Item_OpenBox");
            return;
        }
        await RewardGrant.GrantManyAsync(player, sync, awards);
        if (!receipt.Commit())
        {
            await SendError(connection, "Item_OpenBox");
            return;
        }

        var response = new JsonObject { ["tbAward"] = RewardGrant.ToAwardArray(awards) };
        Logger.Info($"OpenBox item={itemId} template={item.TemplateId} count={count} awards={awards.Count}");
        await CallGSRouter.SendScript(connection, "Item_OpenBox", response.ToJsonString(), sync);
    }

    private static bool FitsAvailableSpace(PlayerInstance player, List<uint[]> awards)
    {
        foreach (var group in awards.Where(a => a[0] == 5).GroupBy(a => GameResourceTemplateId.FromGdpl(a)))
        {
            if (!GameData.SuppliesData.TryGetValue(group.Key, out var supply)) return false;
            var have = player.InventoryManager.GetNormalItemByTemplateId(group.Key)?.ItemCount ?? 0;
            if (have + group.Sum(a => (long)a[4]) > InventoryManager.GetSuppliesMaxCount(supply)) return false;
        }
        return true;
    }

    public static async Task UseCashBoxAsync(Connection connection, uint itemId, uint count)
    {
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        using var receipt = new ShopReceipt(player);
        var api = UseItems(player, sync, [itemId], count);
        if (api != null && receipt.Commit())
        {
            await CallGSRouter.SendScript(connection, api, """{"tbAward":[]}""", sync);
        }
        await connection.SendPacket(CmdIds.RspUseItem);
    }

    internal static string? UseItems(PlayerInstance player, NtfSyncPlayer sync, IReadOnlyList<uint> ids,
        uint count, bool vigorOnly = false, bool tokenOnly = false)
    {
        if (ids.Count == 0 || count == 0 || ids.Count > player.InventoryManager.InventoryData.Items.Count)
            return null;
        var items = new List<BaseGameItemInfo>();
        var seen = new HashSet<uint>();
        uint money = 0;
        ulong amount = 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var id in ids)
        {
            var item = player.InventoryManager.GetNormalItem(id);
            if (item == null || item.ItemCount < count || !seen.Add(id) || InventoryFlags.Protected(item) ||
                InventoryExpiry.Expired(item, now) ||
                !GameData.OtherItemData.TryGetValue(item.TemplateId, out var template))
                return null;

            if (!tokenOnly && template.LuaType == "vigor_box" && money is 0 or 4)
            {
                money = 4;
                amount += (ulong)template.Param1 * count;
            }
            else if (!vigorOnly && (template.LuaType == "token_box" || !tokenOnly && ids.Count == 1 && template.LuaType == "cashbox") &&
                     template.Param1 is > 0 and not 4 && (money == 0 || money == template.Param1))
            {
                money = template.Param1;
                amount += (ulong)Math.Max(1u, template.Param2) * count;
            }
            else
                return null;
            if (amount > uint.MaxValue) return null;
            items.Add(item);
        }
        var owned = money == 4 ? player.Data.Vigor :
            player.Data.Attrs.FirstOrDefault(a => a.Gid == RewardGrant.CashGroupId && a.Sid == money * 2 + 1)?.Val ?? 0;
        if (money == 0 || amount == 0 || amount > uint.MaxValue - owned)
            return null;
        foreach (var item in items)
            RewardGrant.TryConsumeItem(player, sync, item, count);
        RewardGrant.GrantCash(player, sync, money, (uint)amount);
        return money == 4 ? "VigorBox_Use" : "TokenBox_Use";
    }

    internal static Task UseVigorList(Connection connection, string param)
    {
        const string api = "VigorBox_Use";
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        using var receipt = new ShopReceipt(player);
        if (ParseObject(param)?["tbList"] is not JsonArray ids ||
            UseItems(player, sync, ids.Select(ReadUInt).ToArray(), 1, vigorOnly: true) == null)
            return SendError(connection, api);
        if (!receipt.Commit()) return SendError(connection, api);
        return CallGSRouter.SendScript(connection, api, """{"tbAward":[]}""", sync);
    }

    private static JsonObject? ParseObject(string raw)
    {
        try { return JsonNode.Parse(raw) as JsonObject; }
        catch { return null; }
    }

    private static uint ReadUInt(JsonNode? node)
    {
        if (node is not JsonValue value)
            return 0;
        if (value.TryGetValue<uint>(out var u)) return u;
        if (value.TryGetValue<int>(out var i) && i > 0) return (uint)i;
        if (value.TryGetValue<long>(out var l) && l is > 0 and <= uint.MaxValue) return (uint)l;
        return value.TryGetValue<string>(out var s) && uint.TryParse(s, out var parsed) ? parsed : 0;
    }

    private static Task SendError(Connection connection, string api) =>
        CallGSRouter.SendScript(connection, api, "{\"sErr\":\"error.BadParam\"}");
}

[CallGSApi("VigorBox_Use")]
public sealed class VigorBox_Use : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) => ItemBoxService.UseVigorList(connection, param);
}

[CallGSApi("Item_OpenBox")]
public class Item_OpenBox : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) => ItemBoxService.OpenBoxAsync(connection, param);
}

[Opcode(CmdIds.ReqUseItem)]
public class HandlerReqUseItem : Handler
{
    public override Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var request = ReqUseItem.Parser.ParseFrom(data);
        return request.Id > uint.MaxValue
            ? connection.SendPacket(CmdIds.RspUseItem)
            : ItemBoxService.UseCashBoxAsync(connection, (uint)request.Id, request.Count);
    }
}
