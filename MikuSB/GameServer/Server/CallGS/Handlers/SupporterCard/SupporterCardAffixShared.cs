using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Support;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

internal static class SupporterCardAffixShared
{
    public const uint BaseGid = 150;
    public const uint FixedResetSid = 1;

    public static SupportCardExcel? GetExcel(GameSupportCardInfo card)
    {
        return GameData.SupportCardData.FirstOrDefault(x => x.TemplateId == card.TemplateId);
    }

    public static Task SendResetResponse(Connection connection, NtfSyncPlayer? sync = null) =>
        sync == null ? CallGSRouter.RejectSupportRequest(connection) :
            CallGSRouter.SendScript(connection, "SupporterCard_ResetAffix", "null", sync);

    public static Task SendSelectResponse(Connection connection, NtfSyncPlayer? sync = null) =>
        sync == null ? CallGSRouter.RejectSupportRequest(connection) :
            CallGSRouter.SendScript(connection, "SupporterCard_SelectAffix", "null", sync);

    internal static NtfSyncPlayer? Reset(PlayerInstance player, uint uid, int slot, uint fixedId = 0)
    {
        var bag = player.InventoryManager.InventoryData;
        var initial = slot is 1 or 2;
        var pending = initial ? SupportAffixStateService.PendingInitialAffixSlot : SupportAffixStateService.PendingMaxAffixSlot;
        if (uid == 0 || !bag.SupportCards.TryGetValue(uid, out var card) || card.UniqueId != uid ||
            card.Expiration != 0 || card.ItemCount != 1 || GetExcel(card) is not { IsClosed: false } excel ||
            slot is < 1 or > 3 || excel.AffixPool.Count < slot || !SupportAffixStateService.HasAffix(card, slot) ||
            SupportAffixStateService.HasAffix(card, pending) ||
            initial && slot > excel.InitialAffixCount || !initial && (card.Level < 16 || fixedId != 0) ||
            !GameData.SupportAffixPoolData.TryGetValue(excel.AffixPool[slot - 1], out var pool)) return null;

        // The fixed picker offers only the first group of this slot, excluding the other active trait.
        var excluded = GetActiveAffixIds(card, slot).ToHashSet();
        uint id, tier;
        if (fixedId > 0)
        {
            if (fixedId > int.MaxValue || excluded.Contains(fixedId) ||
                pool.Groups.FirstOrDefault().Affixs?.Contains((int)fixedId) != true ||
                GameData.SupportAffixData.GetValueOrDefault((int)fixedId)?.TierCount is not > 0) return null;
            id = fixedId;
            tier = SupportAffixService.GenerateTier(id);
        }
        else (id, tier) = SupportAffixService.GenerateRandomAffix(excel.AffixPool[slot - 1], excluded);
        if (id == 0 || tier == 0 || excluded.Contains(id) ||
            GameData.SupportAffixData.GetValueOrDefault((int)id)?.TierCount is not > 0) return null;

        IReadOnlyList<IReadOnlyList<uint>> costs = !initial ? [excel.AffixCost] :
            fixedId > 0 ? [excel.FixedAffixCost] : excel.InitialAffixCost;
        var deductions = new Dictionary<BaseGameItemInfo, uint>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var cost in costs)
        {
            if (cost is not [5, <= ushort.MaxValue, <= ushort.MaxValue, <= ushort.MaxValue, > 0]) return null;
            var template = GameResourceTemplateId.FromGdpl(cost);
            if (!GameData.SuppliesData.ContainsKey(template) ||
                player.InventoryManager.GetNormalItemByTemplateId(template) is not { UniqueId: > 0 } item ||
                bag.Items.GetValueOrDefault(item.UniqueId) != item || InventoryFlags.Protected(item) ||
                InventoryExpiry.Expired(item, now) || (ulong)deductions.GetValueOrDefault(item) + cost[4] > item.ItemCount)
                return null;
            deductions[item] = deductions.GetValueOrDefault(item) + cost[4];
        }
        if (deductions.Count == 0) return null;

        var countReset = initial && fixedId == 0;
        var counter = player.Data.Attrs.FirstOrDefault(a => a.Gid == BaseGid && a.Sid == FixedResetSid);
        if (countReset && counter?.Val == uint.MaxValue) return null;
        var oldIndex = card.AffixId;
        var oldAffixes = card.Affixs.ToList();
        var sync = new NtfSyncPlayer();
        foreach (var (item, amount) in deductions)
        {
            item.ItemCount -= amount;
            if (item.ItemCount == 0) bag.Items.Remove(item.UniqueId);
            sync.Items.Add(item.ToProto());
        }
        SupportAffixStateService.SetAffix(card, pending, id, tier);
        if (initial) card.AffixId = (uint)slot;
        if (countReset)
        {
            var total = counter ?? RewardGrant.GetOrCreateAttr(player, BaseGid, FixedResetSid);
            total.Val++;
            RewardGrant.SyncAttr(player, sync, total);
        }
        sync.Items.Add(card.ToProto());
        if (Commit(player, countReset)) return sync;
        card.Affixs = oldAffixes;
        card.AffixId = oldIndex;
        foreach (var (item, amount) in deductions)
        {
            item.ItemCount += amount;
            bag.Items[item.UniqueId] = item;
        }
        if (countReset && counter != null) counter.Val--;
        else if (countReset) player.Data.Attrs.RemoveAll(a => a.Gid == BaseGid && a.Sid == FixedResetSid);
        return null;
    }

    internal static bool Commit(PlayerInstance player, bool changedPlayer) => CommunityStore.Transaction(() =>
        DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData) &&
        (!changedPlayer || DatabaseHelper.TrySaveDatabaseType(player.Data)));

    public static IEnumerable<uint> GetActiveAffixIds(GameSupportCardInfo card, params int[] ignoreSlots)
    {
        var ignored = ignoreSlots.ToHashSet();
        for (var slot = 1; slot <= SupportAffixStateService.ActiveThirdAffixSlot; slot++)
        {
            if (ignored.Contains(slot))
                continue;

            var (affixId, _) = SupportAffixStateService.GetAffix(card, slot);
            if (affixId > 0)
                yield return affixId;
        }
    }

    internal static NtfSyncPlayer? Select(PlayerInstance player, string param, bool initial)
    {
        var request = ScriptRequest.Parse(param);
        if (request?["SelectNew"] is not JsonValue choice || !choice.TryGetValue<bool>(out var accept)) return null;
        var uid = ScriptRequest.UInt(request["Id"]);
        var slot = initial ? ScriptRequest.UInt(request["Index"]) : 3u;
        var pending = initial ? SupportAffixStateService.PendingInitialAffixSlot : SupportAffixStateService.PendingMaxAffixSlot;
        if (uid == 0 || player.InventoryManager.GetSupportCardItem(uid) is not { Expiration: 0 } card ||
            card.UniqueId != uid || initial && (slot is not (1 or 2) || card.AffixId != slot) ||
            !SupportAffixStateService.HasAffix(card, pending)) return null;

        var previous = card.Affixs.ToList();
        var index = card.AffixId;
        if (accept) SupportAffixStateService.CopyAffix(card, pending, (int)slot);
        SupportAffixStateService.ClearAffix(card, pending);
        // The local server lets the player choose either initial slot again after resolving a preview.
        if (initial) card.AffixId = 0;
        if (Commit(player, changedPlayer: false)) return new NtfSyncPlayer { Items = { card.ToProto() } };
        card.Affixs = previous;
        card.AffixId = index;
        return null;
    }
}
