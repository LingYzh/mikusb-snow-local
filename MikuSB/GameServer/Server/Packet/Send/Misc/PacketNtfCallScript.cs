using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.Data;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Support;
using MikuSB.Proto;
using MikuSB.TcpSharp;

namespace MikuSB.GameServer.Server.Packet.Send.Misc;

// Retain the inventory and GM constructor API. Pure attribute or item updates belong
// on NtfSyncAttr. A script packet with a blank command causes an error in s2c.Dispatch.
public class PacketNtfCallScript : BasePacket
{
    public PacketNtfCallScript(List<CharacterInfo> characters) : base(CmdIds.NtfSyncAttr)
    {
        SetData(new NtfSyncPlayer { Items = { characters.Select(x => x.ToProto()) } });
    }

    public PacketNtfCallScript(List<GameWeaponInfo> weapons) : base(CmdIds.NtfSyncAttr)
    {
        SetData(new NtfSyncPlayer { Items = { weapons.Select(x => x.ToProto()) } });
    }

    public PacketNtfCallScript(List<BaseGameItemInfo> items) : base(CmdIds.NtfSyncAttr)
    {
        SetData(new NtfSyncPlayer { Items = { items.Where(x => !GameData.WeaponParts.IsDisabled(x.TemplateId)).Select(x => x.ToProto()) } });
    }

    public PacketNtfCallScript(List<GameSupportCardInfo> cards) : base(CmdIds.NtfSyncAttr)
    {
        SetData(new NtfSyncPlayer { Items = { cards.Select(ToSupportCardProto) } });
    }

    public PacketNtfCallScript(List<GameSkinInfo> skins) : base(CmdIds.NtfSyncAttr)
    {
        SetData(new NtfSyncPlayer { Items = { skins.Select(x => x.ToProto()) } });
    }

    public PacketNtfCallScript(InventoryData inventory) : base(CmdIds.NtfSyncAttr)
    {

        var extraSync = new NtfSyncPlayer();
        inventory.AddVisibleItems(extraSync.Items);
        foreach (var supportCard in inventory.SupportCards.Values) extraSync.Items.Add(ToSupportCardProto(supportCard));
        SetData(extraSync);
    }

    public PacketNtfCallScript(PlayerInstance Player) : base(CmdIds.NtfSyncAttr)
    {
        Player.BuildPlayerAttr(true);

        var sync = new NtfSyncPlayer();
        foreach (var x in Player.Data.Attrs)
        {
            if (InventorySync.HideAttribute(x.Gid, x.Sid)) continue;
            uint gid = x.Gid;
            uint sid = x.Sid;
            uint val = x.Val;

            if (gid == 0)
            {
                sync.Custom[sid] = val;
                continue;
            }

            sync.Custom[Player.ToPackedAttrKey(gid, sid)] = val;
            sync.Custom[Player.ToShiftedAttrKey(gid, sid)] = val;
        }
        foreach (var (key, value) in Player.BuildMoneySync())
            sync.Money[key] = value;
        SetData(sync);
    }

    private static Item ToSupportCardProto(GameSupportCardInfo card)
    {
        SupportAffixStateService.NormalizePendingState(card);
        var proto = card.ToProto();
        proto.Slots[(uint)ItemSupportCardSlotTypeEnum.SLOT_AFFIXINDEX] = SupportAffixStateService.GetVisibleInitialAffixIndex(card);
        return proto;
    }
}
