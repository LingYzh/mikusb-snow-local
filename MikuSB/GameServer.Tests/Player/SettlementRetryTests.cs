using System.Net;
using System.Net.Sockets;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server;
using MikuSB.GameServer.Server.CallGS.Handlers.Chapter;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Player;

[Collection("Offline progress")]
public sealed class SettlementRetryTests(OfflineProgressData data)
{
    private sealed class TestSession() : Connection(
        new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp),
        new IPEndPoint(IPAddress.Loopback, 0)), IDisposable
    {
        public override void Start() { }
        public void Dispose()
        {
            Socket.Dispose();
            CancelToken.Dispose();
        }
    }

    [Fact]
    public void Current_state_only_same_receipt_for_one_player_and_one_retry_window()
    {
        var player = data.NewPlayer();
        using var session = new TestSession { Player = player };
        var attr = RewardGrant.GetOrCreateAttr(player, 7, 12001);
        attr.Val = 2;
        var update = new NtfSyncPlayer();
        RewardGrant.SyncAttr(player, update, attr);
        Assert.Same(update, SettlementRetry.Recover(session, "a", "ok", update, 1000));
        attr.Val = 3;
        Assert.Null(SettlementRetry.Recover(session, "b", "ok", null, 2000));
        Assert.Null(SettlementRetry.Recover(session, "a", "error", null, 2000));
        for (int i = 1; i <= 5; i++)
        {
            var replay = SettlementRetry.Recover(session, "a", "ok", new NtfSyncPlayer(), 1000 + i * 2000)!;
            Assert.Equal(3u, replay.Custom[player.ToPackedAttrKey(7, 12001)]);
            Assert.Equal(3u, replay.Custom[player.ToShiftedAttrKey(7, 12001)]);
            Assert.Equal(2, replay.Custom.Count);
        }
        Assert.Null(SettlementRetry.Recover(session, "a", "ok", null, 13001));
        Assert.Null(session.LastSettlement);
        SettlementRetry.Recover(session, "a", "ok", update, 14000);
        session.Player = data.NewPlayer();
        Assert.Null(SettlementRetry.Recover(session, "a", "ok", null, 14001));
        Assert.Null(session.LastSettlement);
    }

    [Fact]
    public void Lost_sync_never_restores_a_consumed_stack_or_an_old_balance()
    {
        var player = data.NewPlayer();
        using var session = new TestSession { Player = player };
        var sync = new NtfSyncPlayer();
        var bag = player.InventoryManager.InventoryData;
        var stack = new BaseGameItemInfo { UniqueId = 100001, TemplateId = 12345, ItemCount = 5 };
        bag.Items[stack.UniqueId] = stack;
        sync.Items.Add(stack.ToProto());
        sync.Items.Add(stack.ToProto());
        RewardGrant.GrantCash(player, sync, 1, 150);
        player.SpendVigor(3, sync, 1700000000);
        uint Key(uint g, uint s) => player.ToShiftedAttrKey(g, s);
        player.SetStrAttr(62, 601, "old");
        sync.CustomStr[Key(62, 601)] = "old";
        player.SetStrAttr(OfflineState.ServerGroup, 323, "private");
        sync.CustomStr[Key(OfflineState.ServerGroup, 323)] = "private";
        SettlementRetry.Recover(session, "request", "success", sync, 100);
        player.SetStrAttr(62, 601, "new");
        RewardGrant.GetOrCreateAttr(player, 1, 3).Val = 99;
        player.Data.Vigor = 225;
        stack.ItemCount = 2;
        var retry = SettlementRetry.Recover(session, "request", "success", null, 2100)!;
        Assert.Equal(2u, Assert.Single(retry.Items).Count);
        Assert.Equal(99u, retry.Custom[Key(1, 3)]);
        Assert.Equal(99, retry.Money["gm.gm"]);
        Assert.Equal(225u, retry.Core[(uint)PlayerCoreAttribute.Vigor]);
        Assert.Equal(1700000000u, retry.Core[(uint)PlayerCoreAttribute.VigorTime]);
        Assert.Equal("new", Assert.Single(retry.CustomStr).Value);
        // Saving a checkpoint can repeat its string field and omit the first cash update.
        var partial = new NtfSyncPlayer();
        partial.CustomStr[Key(62, 601)] = "fresh";
        partial.Items.Add(stack.ToProto());
        var completed = SettlementRetry.Recover(session, "request", "success", partial, 3100)!;
        Assert.Equal(99u, completed.Custom[Key(1, 3)]);
        Assert.Equal("fresh", completed.CustomStr[Key(62, 601)]);
        Assert.Equal(2u, Assert.Single(completed.Items).Count);
        Assert.Same(sync, session.LastSettlement!.Changes);
        bag.Items.Remove(stack.UniqueId);
        var afterUse = SettlementRetry.Recover(session, "request", "success", null, 4100)!;
        Assert.Equal(0u, Assert.Single(afterUse.Items).Count);
        Assert.Empty(bag.Items);
        Assert.Equal(5u, sync.Items[0].Count);
    }
}
