using Google.Protobuf;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;
using MikuSB.GameServer.Server.Packet.Send.Friend;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.Friend;

[Opcode(CmdIds.ReqFindPlayer)]
internal sealed class HandlerReqFindPlayer() : CommunityRequest(CmdIds.RspFindPlayer)
{
    internal override IMessage Failure => new PlayerProfile();
    internal override ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var id = SimpleUint.Parser.ParseFrom(data).Data;
        lock (LocalFriends.Gate)
            return ValueTask.FromResult<IMessage>(LocalFriends.Profile(player, id) ?? Failure);
    }
}

[Opcode(CmdIds.ReqPlayerProfile)]
internal sealed class HandlerReqPlayerProfile() : CommunityRequest(CmdIds.RspPlayerProfile)
{
    internal override IMessage Failure => new PlayerProfileArray();
    internal override ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var ids = IDArray.Parser.ParseFrom(data).Ids;
        lock (LocalFriends.Gate)
            return ValueTask.FromResult<IMessage>(LocalFriends.Profiles(player, ids));
    }
}

[Opcode(CmdIds.ReqPlayerRecommend)]
internal sealed class HandlerReqPlayerRecommend() : CommunityRequest(CmdIds.RspPlayerRecommend)
{
    internal override IMessage Failure => new PlayerProfileArray();
    internal override ValueTask<IMessage> Execute(PlayerInstance player, byte[] data) =>
        ValueTask.FromResult<IMessage>(LocalFriends.Recommend(player, SimpleUint.Parser.ParseFrom(data).Data));
}

[Opcode(CmdIds.ReqBlockFriendReq)]
internal sealed class HandlerReqBlockFriendReq() : CommunityRequest(CmdIds.RspBlockFriendReq)
{
    internal override async ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        // False is the default protobuf value and can be encoded as an empty message.
        if (data.Length != 0 && !(data.Length == 2 && data[0] == 8 && data[1] <= 1)) return Failure;
        var block = SimpleBoolean.Parser.ParseFrom(data);
        lock (LocalFriends.Gate)
        {
            var settings = CommunitySettings.Read(player);
            settings.BlockRequests = block.Data;
            if (!CommunityStore.Write(player, CommunitySettings.Slot, settings)) return Failure;
        }
        await player.SendPacket(CmdIds.NtfBlockFriendReq, block);
        return new SimpleBoolean { Data = true };
    }
}

[Opcode(CmdIds.ReqAddFriendReq)]
internal sealed class HandlerReqAddFriendReq() : FriendMutation(CmdIds.RspAddFriendReq, FriendChange.Request);

[Opcode(CmdIds.ReqAgreeFriendReq)]
internal sealed class HandlerReqAgreeFriendReq() : FriendMutation(CmdIds.RspAgreeFriendReq, FriendChange.Accept);

[Opcode(CmdIds.ReqRefuseFriendReq)]
internal sealed class HandlerReqRefuseFriendReq() : FriendMutation(CmdIds.RspRefuseFriendReq, FriendChange.Refuse);

[Opcode(CmdIds.ReqRemoveFriend)]
internal sealed class HandlerReqRemoveFriend() : FriendMutation(CmdIds.RspRemoveFriend, FriendChange.Remove);

[Opcode(CmdIds.ReqAddBlockList)]
internal sealed class HandlerReqAddBlockList() : FriendMutation(CmdIds.RspAddBlockList, FriendChange.Block);

[Opcode(CmdIds.ReqDelBlockList)]
internal sealed class HandlerReqDelBlockList() : FriendMutation(CmdIds.RspDelBlockList, FriendChange.Unblock);

internal abstract class FriendMutation(int response, FriendChange operation) : CommunityRequest(response)
{
    internal override IMessage Failure => new SimpleUint();
    internal override async ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var id = SimpleUint.Parser.ParseFrom(data).Data;
        if (!LocalFriends.Change(player, id, operation)) return Failure;
        var peer = Listener.GetActiveConnection((int)id)?.Player;
        if (operation == FriendChange.Request)
            await RecordFriendProgress(player, requested: true);
        else if (operation == FriendChange.Accept)
        {
            await RecordFriendProgress(player, requested: false);
            if ((peer ?? LocalFriends.Existing((int)id)) is { } requester)
                await RecordFriendProgress(requester, requested: false);
        }
        switch (operation)
        {
            case FriendChange.Request when !LocalFriends.ServerContact((int)id):
                if (peer != null) await CommunityLogin.SyncLists(peer);
                break;
            case FriendChange.Request:
            case FriendChange.Accept:
                await RefreshContacts(player);
                if (peer != null) await RefreshContacts(peer);
                await CommunityLogin.SyncLists(player);
                break;
            case FriendChange.Remove:
            case FriendChange.Block:
                await player.SendPacket(CmdIds.NtfDelFriend, new SimpleUint { Data = id });
                if (peer != null)
                {
                    await peer.SendPacket(CmdIds.NtfDelFriend, new SimpleUint { Data = (ulong)player.Uid });
                    await CommunityLogin.SyncLists(peer);
                }
                await CommunityLogin.SyncLists(player);
                break;
            default:
                await CommunityLogin.SyncLists(player);
                break;
        }
        return new SimpleUint { Data = id };
    }

    private static async Task RecordFriendProgress(PlayerInstance player, bool requested)
    {
        var sync = new NtfSyncPlayer();
        var achievements = new OfflineAchievements(player, sync);
        // The separate Lua notification carries no friend ID or success flag.
        if (!(requested ? achievements.Update(93, _ => 1) : achievements.RecordContacts())) return;
        if (!DatabaseHelper.TrySaveDatabaseType(player.Data)) DatabaseHelper.MarkDirty(player.Uid);
        await player.SendPacket(CmdIds.NtfSyncAttr, sync);
    }

    private static async Task RefreshContacts(PlayerInstance player)
    {
        await player.SendPacket(new PacketNtfUpdateFriend(player));
        await player.SendPacket(CmdIds.NtfFriendVigor, OfflineFriendVigor.Status(player, OfflineActivityState.SignDayNow()));
    }
}
