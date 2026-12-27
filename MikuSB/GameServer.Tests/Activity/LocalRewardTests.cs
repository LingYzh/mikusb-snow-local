using System.Net;
using System.Net.Sockets;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Command;
using MikuSB.GameServer.Command.Commands;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server;
using MikuSB.GameServer.Server.CallGS.Handlers.Daily;
using MikuSB.GameServer.Server.CallGS.Handlers.House;
using MikuSB.Proto;
using MikuSB.TcpSharp;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class LocalRewardTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 26, 12, 0, 0, TimeSpan.FromHours(8));
    private readonly PlayerInstance player;
    private readonly FixtureConnection connection = new();

    private sealed class FixtureConnection() : Connection(
        new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp), new IPEndPoint(IPAddress.Loopback, 0))
    {
        public override void Start() => State = SessionStateEnum.ACTIVE;
        public void Release() { Socket.Dispose(); CancelToken.Dispose(); }
    }

    private sealed class Messages(int id) : ICommandSender
    {
        internal string Text { get; private set; } = "";
        public int GetSender() => id;
        public ValueTask SendMsg(string line) { Text += line; return ValueTask.CompletedTask; }
    }

    public LocalRewardTests(OfflineProgressData fixture)
    {
        player = fixture.NewPlayer();
        player.Data.Vigor = 250;
        connection.Player = player;
        connection.SessionId = "offline-test";
        connection.State = SessionStateEnum.ACTIVE;
        player.Connection = connection;
    }

    public void Dispose() => connection.Release();

    [Fact]
    public async Task Solo_picker_never_submits_a_survey_on_query_or_for_a_stale_player()
    {
        var initial = player.Data.StrAttrs.Count;
        var list = await CommandSolo.Process(connection, player.Uid, "survey", instant: Noon);
        Assert.True(list.Ok);
        Assert.Equal(4, list.Choices!.Length);
        var offer = list.Choices.First();
        Assert.Equal(initial, player.Data.StrAttrs.Count);
        Assert.False((await CommandSolo.Process(connection, player.Uid + 1, "survey")).Ok);
        Assert.False((await CommandSolo.Process(connection, player.Uid, "survey", 1, "0_Q-1", instant: Noon)).Ok);
        Assert.False((await CommandSolo.Process(connection, player.Uid, "survey", 1, "invalid key", instant: Noon)).Ok);
        Assert.False((await CommandSolo.Process(connection, player.Uid, "unknown")).Ok);
        Assert.False((await CommandSolo.Process(connection, player.Uid, "pass", 1, offer.Key)).Ok);
        Assert.False((await CommandSolo.Process(null, player.Uid, "dark")).Ok);
        connection.SessionId = "";
        Assert.False((await CommandSolo.Process(connection, player.Uid, "survey", offer.Id, offer.Key)).Ok);
        Assert.Equal(initial, player.Data.StrAttrs.Count);
    }

    [Fact]
    public async Task Solo_wrong_origins_and_multiple_targets_cannot_select_a_choice()
    {
        var peer = new Messages(player.Uid);
        var console = new Messages((int)ServerEnum.Console);
        var command = new CommandSolo();
        await command.Run(new CommandArg("survey", peer) { Target = connection, TargetUid = player.Uid });
        await command.Run(new CommandArg($"survey @{player.Uid} @{player.Uid}", console) { Target = connection, TargetUid = player.Uid });
        Assert.Contains("本地启动器", peer.Text);
        Assert.Contains("一位在线玩家", console.Text);
    }

    private async Task<string> Run(string command, DateTimeOffset? time = null, bool console = true)
    {
        var output = new Messages(console ? (int)ServerEnum.Console : player.Uid);
        await CommandReward.Execute(new CommandArg(command,output) { Target = connection, TargetUid = player.Uid }, time ?? Noon);
        return output.Text;
    }

    [Fact]
    public async Task Status_and_invalid_targets_never_touch_player_attributes()
    {
        var before = player.Data.Attrs.Count;
        var text = await Run("status");
        Assert.Contains("午餐  11:00–23:59  可领取", text);
        Assert.Contains("晚餐  17:00–23:59  未到时间", text);
        Assert.Contains("水枪  未完成", text);
        Assert.Contains("本机启动器", await Run("meal 1", console:false));
        connection.State = SessionStateEnum.WAITING_FOR_TOKEN;
        Assert.Contains("重新选择", await Run("meal 1"));
        Assert.Equal(before,player.Data.Attrs.Count);
        Assert.Equal(250u,player.Data.Vigor);
    }

    [Fact]
    public async Task Reject_multiple_targets_even_if_the_last_player_is_connected()
    {
        var output = new Messages((int)ServerEnum.Console);
        var command = new CommandArg($"reward meal 1 @broken @{player.Uid}", output)
        {
            Target = connection,
            TargetUid = player.Uid
        };
        command.Args.Clear();
        command.Args.AddRange(["meal", "1"]);
        await CommandReward.Execute(command, Noon);
        Assert.Contains("一位在线玩家", output.Text);
        Assert.Equal(250u, player.Data.Vigor);
    }

    [Fact]
    public async Task Midnight_preview_keeps_yesterdays_receipt_until_a_real_claim()
    {
        Assert.Contains("+30", await Run("meal 1"));
        Assert.Empty(VigourSupply_CheckRefresh.Refresh(player,new NtfSyncPlayer(),1,Noon));
        var reset = player.Data.Attrs.Single(a => a.Gid==105 && a.Sid==0).Val;
        Assert.Contains("午餐  11:00–23:59  未到时间", await Run("status",Noon.AddHours(12)));
        Assert.Equal(reset,player.Data.Attrs.Single(a => a.Gid==105 && a.Sid==0).Val);
        Assert.Contains("+30", await Run("meal 1",Noon.AddDays(1)));
        Assert.Equal(310u,player.Data.Vigor);
    }

    [Fact]
    public async Task Concurrent_queued_claims_serialize_and_recheck_the_active_player()
    {
        await connection.PlayerActions.WaitAsync();
        var first = Run("meal 1");
        var second = Run("meal 1");
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        connection.PlayerActions.Release();
        var replies = await Task.WhenAll(first,second);
        Assert.Single(replies, text => text.Contains("+30"));
        Assert.Single(replies, text => text.Contains("已领取"));
        Assert.Equal(280u,player.Data.Vigor);
        await connection.PlayerActions.WaitAsync();
        var stale = Run("meal 2", Noon.AddHours(6));
        player.Connection = null;
        connection.PlayerActions.Release();
        Assert.Contains("重新选择", await stale);
        Assert.Equal(280u,player.Data.Vigor);
    }

    [Fact]
    public async Task Base_reward_never_spends_a_receipt_on_a_truncated_grant()
    {
        Assert.True(OfflineActivityQuests.Complete(player,new NtfSyncPlayer(),20703));
        var cash = RewardGrant.GetOrCreateAttr(player,1,5);
        cash.Val = uint.MaxValue-2;
        Assert.Contains("余额空间不足",await Run("house 3"));
        Assert.Equal(uint.MaxValue-2,cash.Val);
        Assert.Equal(2u,OfflineActivityQuests.ReadProgress(player,20703));
        cash.Val--;
        Assert.Equal(HouseQuestRewards.OverviewState.Ready,HouseQuestRewards.Overview(player,3,out _));
        Assert.Contains("已领取",await Run("house 3"));
        Assert.Equal(uint.MaxValue,cash.Val);
        Assert.Equal(3u,OfflineActivityQuests.ReadProgress(player,20703));
        Assert.Equal(HouseQuestRewards.OverviewState.Claimed,HouseQuestRewards.Overview(player,3,out _));
    }
}
