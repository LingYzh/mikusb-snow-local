using Google.Protobuf;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.Packet.Send.Misc;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using MikuSB.TcpSharp;
using Xunit;

namespace MikuSB.GameServer.Tests.Network;

[Collection("Offline progress")]
public sealed class ClientCompatibilityTests(OfflineProgressData fixture)
{
    [Fact]
    public void Lobby_and_item_sync_never_dispatch_an_empty_lua_command()
    {
        var player = fixture.NewPlayer();
        RewardGrant.GetOrCreateAttr(player, 101, 74).Val = 5898330;
        var packet = new PacketNtfCallScript(player);
        Assert.Equal(CmdIds.NtfSyncAttr, packet.CmdId);
        Assert.IsType<NtfSyncPlayer>(packet.Message);
        var sync = NtfSyncPlayer.Parser.ParseFrom(packet.Body);
        Assert.Equal(5898330u, sync.Custom[player.ToPackedAttrKey(101, 74)]);
        Assert.Equal(5898330u, sync.Custom[player.ToShiftedAttrKey(101, 74)]);
        var card = new MikuSB.Database.Character.CharacterInfo { Guid = 135, Level = 5, TemplateId = 1234 };
        var addition = new PacketNtfCallScript([card]);
        Assert.Equal(CmdIds.NtfSyncAttr, addition.CmdId);
        Assert.Equal(card.ToProto(), Assert.Single(NtfSyncPlayer.Parser.ParseFrom(addition.Body).Items));
    }

    [Fact]
    public void Desktop_client_receives_nonempty_proto3_defaults_and_no_placeholder_profile()
    {
        static T Send<T>(ushort op, T message, MessageParser<T> parser) where T : IMessage<T>
        {
            var packet = new BasePacket(op);
            packet.SetData(message);
            Assert.NotEmpty(packet.Body);
            return parser.ParseFrom(packet.Body);
        }
        Assert.False(Send(CmdIds.NtfBlockFriendReq, new SimpleBoolean(), SimpleBoolean.Parser).Data);
        foreach (var op in new ushort[] { CmdIds.NtfFriendReq, CmdIds.NtfBlacklist })
            Assert.Empty(Send(op, new PlayerProfileArray(), PlayerProfileArray.Parser).List);
        Assert.Equal(new RankInfo(), Send(CmdIds.RspRank, new RankInfo(), RankInfo.Parser));
        Assert.Equal(new RankList(), Send(CmdIds.RspRankList, new RankList(), RankList.Parser));
        Assert.Equal(new RspRoomStart(), Send(CmdIds.RspRoomStart, new RspRoomStart(), RspRoomStart.Parser));
        var existing = new RankInfo { Rank = 7, Score = 52, Sum = 12 };
        var packet = new BasePacket(CmdIds.RspRank);
        packet.SetData(existing);
        Assert.Equal(existing.ToByteArray(), packet.Body);
        Assert.Empty(new BasePacket(CmdIds.NtfLogout).Body);
    }
}
