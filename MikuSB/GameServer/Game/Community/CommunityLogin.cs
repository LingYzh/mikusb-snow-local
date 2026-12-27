using System.Text.Json;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server;
using MikuSB.Proto;
using MikuSB.TcpSharp;

namespace MikuSB.GameServer.Game.Community;

internal static class CommunityLogin
{
    internal static PlayerInstance? Active(Connection connection) =>
        connection.IsOnline && connection.State == SessionStateEnum.ACTIVE && connection.SessionId.Length > 0 &&
        connection.Player is { Uid: > 0 } player && ReferenceEquals(player.Connection, connection) &&
        player.Uid == player.Data.Uid ? player : null;

    internal static void Fill(PlayerInstance player, Proto.Player proto)
    {
        proto.Sign = player.Data.Signature ?? "";
        proto.CreateTime = (uint)Math.Clamp(player.Data.RegisterTime, 0, uint.MaxValue);
        foreach (var letter in LocalMailbox.Visible(player))
        {
            proto.MailBox[letter.Mid] = new PlayerMail
            {
                Mid = letter.Mid, Stat = letter.Stat, Time = letter.Time, Expiration = letter.Expiration
            };
            proto.LastPersonMid = Math.Max(proto.LastPersonMid, letter.Mid);
        }
    }

    internal static async Task Sync(Connection connection)
    {
        if (connection.Player is not { } player) return;
        try
        {
            var settings = CommunitySettings.Read(player);
            await connection.SendPacket(CmdIds.NtfBlockFriendReq, new SimpleBoolean { Data = settings.BlockRequests });
            await connection.SendPacket(CmdIds.NtfCustomRoster, settings.ToRoster(player));
        }
        catch (JsonException)
        {
            // The remaining parts of the login snapshot are independent of the roster.
        }
        await SyncLists(player);
        MikuSB.GameServer.Game.Diagnostics.LocalFeedback.Restore(player);
        LocalMailDelivery.Import(player);
        foreach (var letter in LocalMailbox.Visible(player)) await player.SendPacket(CmdIds.NtfSyncNewMail, letter);
    }

    internal static async Task SyncLists(PlayerInstance player)
    {
        PlayerProfileArray pending, blocked;
        try
        {
            lock (LocalFriends.Gate)
            {
                var book = LocalFriends.Book(player);
                pending = LocalFriends.Profiles(player, book.Incoming.Select(i => (ulong)i));
                blocked = LocalFriends.Profiles(player, book.Blocked.Select(i => (ulong)i), forBlockList: true);
            }
        }
        catch (JsonException) { return; }
        await player.SendPacket(CmdIds.NtfBlacklist, blocked);
        await player.SendPacket(CmdIds.NtfFriendReq, pending);
    }
}
