using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.Login;

[Opcode(CmdIds.NtfReadItem)]
public class HandlerNtfReadItem : Handler
{
    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        foreach (var id in IDArray.Parser.ParseFrom(data).Ids)
            if (id is > 0 and <= uint.MaxValue)
                InventoryFlags.Update(player, sync, (uint)id, ItemFlagEnum.FLAG_READED, true);

        if (sync.Items.Count == 0) return;
        await player.OnHeartBeat();
        await connection.SendPacket(CmdIds.NtfSyncAttr, sync);
    }
}
