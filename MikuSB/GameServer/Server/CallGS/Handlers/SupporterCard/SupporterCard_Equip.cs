using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

[CallGSApi("SupporterCard_Equip")]
public class SupporterCard_Equip : ICallGSHandler
{
    private const string Equip = "ON_LOGISCARD_EQUIP", Replace = "ON_LOGISCARD_REPLACE", Unload = "ON_LOGISCARD_UNLOAD";

    // The confirmation only sends the previous role id. Also bind it to both slots and the displaced item.
    private sealed record Transfer(uint Uid, uint From, uint FromSlot, uint To, uint ToSlot, uint Previous);
    private static readonly ConditionalWeakTable<PlayerInstance, Transfer> Pending = new();

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = ScriptRequest.Parse(param);
        var (api, sync) = Apply(connection.Player!, request);
        if (api == null)
        {
            await CallGSRouter.RejectSupportRequest(connection);
            return;
        }
        await CallGSRouter.SendScript(connection, api, "{}", sync!);
        // Legacy saves may still reference this card in a different slot. The Lua
        // unload callback clears FLAG_USE even then, so resync just that card afterwards.
        if (ScriptRequest.Text(request?["Model"]) == Unload && sync?.Items.Count >= 2 &&
            (sync.Items[1].Flag & (uint)ItemFlagEnum.FLAG_USE) != 0)
            await connection.SendPacket(CmdIds.NtfSyncAttr, new NtfSyncPlayer { Items = { sync.Items[1] } });
    }

    internal static (string? Api, NtfSyncPlayer? Sync) Apply(PlayerInstance player, JsonObject? req)
    {
        if (req == null) return default;
        var model = ScriptRequest.Text(req["Model"]);
        bool force = false;
        uint prior = 0;
        if (req.ContainsKey("Model") && model is not (Equip or Replace or Unload) ||
            req.ContainsKey("bForce") && (req["bForce"] is not JsonValue f || !f.TryGetValue(out force)) ||
            req.ContainsKey("BEqId") && (req["BEqId"] is not JsonValue b || !b.TryGetValue(out prior)) ||
            force != (prior != 0) || force && model is not (Equip or Replace)) return default;

        var roleId = Value(req, "EqId");
        var uid = Value(req, "beEqId");
        var detail = Value(req, "EqSlot");
        var bag = player.InventoryManager.InventoryData;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (roleId == 0 || uid == 0 || detail is < 1 or > 3 ||
            player.CharacterManager.GetCharacterByGUID(roleId) is not { Count: > 0, SupportTeamIndex: <= 3 } role ||
            role.Expiration != 0 && role.Expiration <= now ||
            !bag.SupportCards.TryGetValue(uid, out var item) || item.UniqueId != uid || item.ItemCount != 1 ||
            SupporterCardAffixShared.GetExcel(item) is not { IsClosed: false } template || template.Detail != detail ||
            InventoryExpiry.Expired(item, now) || item.Expiration != 0 && !Allowed(role, item)) return default;

        var slot = role.SupportTeamIndex switch { 2 => detail + 7, 3 => detail + 10, _ => detail };
        var hadSlot = role.SupportSlots.TryGetValue(slot, out var old);
        var api = model == null ? "Logistics_Change" : "Logistics_Equip";
        if (model == Unload && old != uid || model == Equip && old != 0 && old != uid ||
            model == Replace && old == 0) return default;

        CharacterInfo? source = null;
        uint sourceSlot = 0;
        var characters = player.CharacterManager.CharacterData;
        if (model != Unload && old != uid)
        {
            foreach (var owner in characters.Characters)
            foreach (var (key, value) in owner.SupportSlots)
            {
                if (value != uid) continue;
                // Old saves can contain duplicates. Let the player remove each explicitly.
                if (source != null || key != detail && key != detail + 7 && key != detail + 10) return default;
                source = owner;
                sourceSlot = key;
            }
            if (source != null)
            {
                if (model == null) return default;
                var transfer = new Transfer(uid, source.Guid, sourceSlot, roleId, slot, old);
                if (!force)
                {
                    Pending.AddOrUpdate(player, transfer);
                    return ("Logistics_Confirm", null);
                }
                if (prior != source.Guid || !Pending.TryGetValue(player, out var pending) || pending != transfer)
                    return default;
            }
            else if (force) return default;
        }
        Pending.Remove(player);
        var priorTeam = role.SupportTeamIndex;
        var previous = old == uid ? null : bag.SupportCards.GetValueOrDefault(old);
        var flags = item.Flag;
        var oldFlags = previous?.Flag;
        source?.SupportSlots.Remove(sourceSlot);
        if (role.SupportTeamIndex == 0) role.SupportTeamIndex = 1;
        if (model == Unload) role.SupportSlots.Remove(slot);
        else role.SupportSlots[slot] = uid;
        SetUsage(item);
        if (previous != null) SetUsage(previous);

        if (!CommunityStore.Transaction(() => DatabaseHelper.TrySaveDatabaseType(characters) &&
                                               DatabaseHelper.TrySaveDatabaseType(bag)))
        {
            if (hadSlot) role.SupportSlots[slot] = old;
            else role.SupportSlots.Remove(slot);
            if (source != null) source.SupportSlots[sourceSlot] = uid;
            role.SupportTeamIndex = priorTeam;
            item.Flag = flags;
            if (previous != null) previous.Flag = oldFlags!.Value;
            return default;
        }
        var target = role.ToProto();
        if (model == Unload) target.Slots[slot] = 0;
        var sync = new NtfSyncPlayer { Items = { target, item.ToProto() } };
        if (source != null)
        {
            var origin = source == role ? target : source.ToProto();
            origin.Slots[sourceSlot] = 0;
            if (source != role) sync.Items.Add(origin);
        }
        if (previous != null) sync.Items.Add(previous.ToProto());
        return (api, sync);

        void SetUsage(GameSupportCardInfo card)
        {
            if (InventoryFlags.Equipped(player, card.UniqueId)) card.Flag |= ItemFlagEnum.FLAG_USE;
            else card.Flag &= ~ItemFlagEnum.FLAG_USE;
        }
    }

    private static bool Allowed(CharacterInfo role, GameSupportCardInfo item) =>
        Rows("item/card/limited_time").Any(row =>
            GameResourceTemplateId.FromGdpl(Value(row, "Genre"), Value(row, "Detail"), Value(row, "Particular"), Value(row, "Level")) == role.TemplateId &&
            row["support_card"] is JsonArray supports && supports.Any(x => GameResourceTemplateId.FromGdpl(Numbers(x)) == item.TemplateId));
}
