using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlSkinParts_Update")]
public class GirlSkinParts_Update : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = ScriptRequest.Parse(param);
        var player = connection.Player!;
        var id = ScriptRequest.UInt(req?["nSkinId"]);
        if (!GirlSkin_Change.Owned(player, id) || req?["tbPartsID"] is not JsonArray { Count: > 0 and <= 10 } parts)
            return Reject();

        var bag = player.InventoryManager.InventoryData;
        var skin = bag.Skins[id];
        var options = SkinPartCatalog.Entries().Where(x => x.Skin == skin.TemplateId).ToArray();
        var updates = new Dictionary<uint, ulong>();
        foreach (var entry in parts)
        {
            var part = player.InventoryManager.GetNormalItem(ScriptRequest.UInt(entry));
            if (!PresentationChange.Owns(part, ItemTypeEnum.TYPE_CARD_SKIN_PART)) return Reject();
            var slot = options.FirstOrDefault(x => x.Part == part!.TemplateId).Slot;
            if (slot == 0 || !updates.TryAdd(slot, part!.UniqueId)) return Reject();
        }

        var previous = skin.PartSlots;
        skin.PartSlots = new(previous);
        foreach (var (slot, uid) in updates) skin.PartSlots[slot] = uid;
        if (!DatabaseHelper.TrySaveDatabaseType(bag))
        {
            skin.PartSlots = previous;
            return Reject();
        }
        return CallGSRouter.SendScript(connection, nameof(GirlSkinParts_Update), "{}",
            new NtfSyncPlayer { Items = { skin.ToProto() } });

        Task Reject() => CallGSRouter.SendScript(connection, nameof(GirlSkinParts_Update), """{"sErr":"error.BadParam"}""");
    }
}
