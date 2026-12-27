using Google.Protobuf;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Server.Packet.Recv.Login;
using MikuSB.Proto;
using MikuSB.TcpSharp;

namespace MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;

[Opcode(CmdIds.ReqReconnect)]
internal sealed class HandlerReqReconnect : Handler
{
    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        ReqReconnect? request = null;
        try
        {
            if (data.Length <= 1024) request = ReqReconnect.Parser.ParseFrom(data);
        }
        catch (InvalidProtocolBufferException)
        {
            // An invalid session cannot be resumed. Use the same login-required signal as ReqLogin.
        }
        if (request == null || LocalReconnect.Resume(connection, request) is not { } player)
        {
            await connection.SendPacket(CmdIds.NtfLogout);
            return;
        }

        try
        {
            OfflineActivityState.RefreshSessionDay(player, OfflineActivityState.SignDayNow());
            OfflineHouse.MarkWaterGunReconnect(player);
            player.RefreshVigor();
            var split = player.InventoryManager.InventoryData.SupportCards.Count > HandlerReqLogin.SupportCardLoginSplitThreshold;
            await connection.SendPacket(CmdIds.RspReconnect, new RspReconnect
            {
                SessionId = connection.SessionId,
                Data = player.ToPlayerProto(!split),
                TimeZone = 8,
                Timestamp = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                WorldChannel = 1
            });
            await HandlerReqLogin.SyncSession(connection, split);
        }
        catch (Exception)
        {
            // A partially built snapshot must never leave a new connection authenticated.
            connection.State = SessionStateEnum.WAITING_FOR_TOKEN;
            connection.SessionId = "";
            connection.Player = null;
            if (ReferenceEquals(player.Connection, connection)) player.Connection = null;
            await connection.SendPacket(CmdIds.NtfLogout);
        }
    }
}
