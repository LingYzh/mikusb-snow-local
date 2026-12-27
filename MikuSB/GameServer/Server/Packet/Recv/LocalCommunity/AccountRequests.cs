using Google.Protobuf;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.Packet.Send.Friend;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;

[Opcode(CmdIds.ReqAccountInfo)]
internal sealed class HandlerReqAccountInfo() : CommunityRequest(CmdIds.RspAccountInfo)
{
    internal override IMessage Failure => new AccountInfo { ErrorInfo = { 301u } };
    internal override ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        // Validate the envelope only. The provider/token never selects a different identity.
        var input = new CodedInputStream(data);
        while (!input.IsAtEnd)
        {
            if (input.ReadTag() is not (10 or 18)) return ValueTask.FromResult(Failure);
            input.SkipLastField();
        }
        return ValueTask.FromResult<IMessage>(CommunitySettings.Account(player));
    }
}

[Opcode(CmdIds.ReqSetNewGuide)]
internal sealed class HandlerReqSetNewGuide() : CommunityRequest(CmdIds.RspSetNewGuide)
{
    internal override async ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var sync = new NtfSyncPlayer();
        if (SimpleUint.Parser.ParseFrom(data).Data != 1 || !CommunitySettings.CompleteGuide(player, sync)) return Failure;
        await player.SendPacket(CmdIds.NtfSyncAttr, sync);
        return new SimpleUint { Data = 1 };
    }
}

[Opcode(CmdIds.ReqResign)]
internal sealed class HandlerReqResign() : CommunityRequest(CmdIds.RspResign)
{
    internal override async ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var signature = SimpleString.Parser.ParseFrom(data).Data;
        if (!CommunitySettings.Resign(player, signature)) return Failure;
        await player.SendPacket(CmdIds.NtfSyncAttr, new NtfSyncPlayer { Sign = signature });
        await player.SendPacket(new PacketNtfUpdateFriend(player));
        return new SimpleString { Data = signature };
    }
}

[Opcode(CmdIds.ReqSetCustomRoster)]
internal sealed class HandlerReqSetCustomRoster() : CommunityRequest(CmdIds.RspSetCustomRoster)
{
    internal override async ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var delta = CommunitySettings.SetRoster(player, data);
        if (delta == null) return Failure;
        await player.SendPacket(CmdIds.NtfCustomRoster, delta);
        return new SimpleBoolean { Data = true };
    }
}

[Opcode(CmdIds.ReqWordFilter)]
internal sealed class HandlerReqWordFilter() : CommunityRequest(CmdIds.RspWordFilter)
{
    internal override ValueTask<IMessage> Execute(PlayerInstance player, byte[] data) =>
        ValueTask.FromResult<IMessage>(new SimpleBoolean
        {
            Data = CommunitySettings.AcceptText(SimpleString.Parser.ParseFrom(data).Data, 100)
        });
}

[Opcode(CmdIds.ReqGlobalCounter)]
internal sealed class HandlerReqGlobalCounter() : CommunityRequest(CmdIds.RspGlobalCounter)
{
    internal override IMessage Failure => new GlobalCounterInfo();
    internal override ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var name = SimpleString.Parser.ParseFrom(data).Data;
        return ValueTask.FromResult(OnlineLogin.WorldDamage(player, name) is { } value
            ? new GlobalCounterInfo { CounterName = name, Value = value } : Failure);
    }
}

[Opcode(CmdIds.ReqRecord)]
internal sealed class HandlerReqRecord() : CommunityRequest(CmdIds.RspRecord)
{
    // CmdIds defines the pair but the exported Lua and descriptor set do not specify the
    // record format or any consumer. Do not assume it is telemetry or acknowledge an upload.
    internal override ValueTask<IMessage> Execute(PlayerInstance player, byte[] data) => ValueTask.FromResult(Failure);
}
