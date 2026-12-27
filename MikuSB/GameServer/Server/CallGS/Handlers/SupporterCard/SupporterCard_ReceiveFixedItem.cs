using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

[CallGSApi("SupporterCard_ReceiveFixedItem")]
public class SupporterCard_ReceiveFixedItem : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var (arg, sync) = await Claim(connection.Player!);
        if (sync == null) await CallGSRouter.RejectSupportRequest(connection);
        else await CallGSRouter.SendScript(connection, "SupporterCard_ReceiveFixedItem", arg.ToJsonString(), sync);
    }

    internal static async Task<(JsonObject Arg, NtfSyncPlayer? Sync)> Claim(PlayerInstance player)
    {
        var counter = player.Data.Attrs.FirstOrDefault(a => a.Gid == SupporterCardAffixShared.BaseGid &&
            a.Sid == SupporterCardAffixShared.FixedResetSid);
        if (counter == null || !GameData.SupportFixedData.TryGetValue(1, out var rule) ||
            rule.Num <= 0 || rule.Item is not [5, <= ushort.MaxValue, <= ushort.MaxValue, <= ushort.MaxValue, > 0] ||
            counter.Val < rule.Num) return (new(), null);

        var template = GameResourceTemplateId.FromGdpl(rule.Item);
        if (!GameData.SuppliesData.TryGetValue(template, out var supply)) return (new(), null);
        var bag = player.InventoryManager.InventoryData;
        var stack = player.InventoryManager.GetNormalItemByTemplateId(template);
        var next = bag.NextUniqueUid;
        var before = stack?.ItemCount ?? 0;
        var oldCounter = counter.Val;
        var amount = (ulong)(oldCounter / (uint)rule.Num) * rule.Item[4];
        if (amount + before > InventoryManager.GetSuppliesMaxCount(supply) ||
            stack != null && (stack.UniqueId == 0 || bag.Items.GetValueOrDefault(stack.UniqueId) != stack) ||
            stack == null && (next is 0 or uint.MaxValue || InventoryFlags.Find(bag, next) != null ||
                player.CharacterManager.GetCharacterByGUID(next) != null)) return (new(), null);

        var granted = await player.InventoryManager.AddSuppliesItem(supply, (uint)amount, sendPacket: false);
        if (granted == null) return (new(), null);
        counter.Val %= (uint)rule.Num;
        if (!SupporterCardAffixShared.Commit(player, changedPlayer: true))
        {
            counter.Val = oldCounter;
            if (stack != null) stack.ItemCount = before;
            else
            {
                bag.Items.Remove(next);
                bag.NextUniqueUid = next;
            }
            return (new(), null);
        }

        var sync = new NtfSyncPlayer();
        sync.Items.Add(granted.ToProto());
        RewardGrant.SyncAttr(player, sync, counter);
        var reward = new JsonArray(rule.Item[0], rule.Item[1], rule.Item[2], rule.Item[3], (uint)amount);
        return (new JsonObject { ["tbRewards"] = reward }, sync);
    }
}
