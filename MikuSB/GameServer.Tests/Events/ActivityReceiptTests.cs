using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Events;

[Collection("Offline progress")]
public sealed class ActivityReceiptTests(OfflineProgressData data)
{
    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"entries\":{},\"entries\":{}}")]
    public void Conflicting_receipts_never_become_payable_empty_records(string invalid)
    {
        var player = data.NewPlayer();
        const uint slot = 210;
        Assert.Empty(OfflineState.ReadLedger<Dictionary<string, object>>(player, slot));
        player.SetStrAttr(OfflineState.ServerGroup, slot, invalid);
        Assert.Throws<System.Text.Json.JsonException>(() => OfflineState.ReadLedger<Dictionary<string, object>>(player, slot));
        player.SetStrAttr(OfflineState.ServerGroup, slot, "{}");
        player.Data.StrAttrs.Add(new PlayerStrAttr { Gid = OfflineState.ServerGroup, Sid = slot, Val = "{\"Gains\":{\"11\":2}}" });
        Assert.Throws<System.Text.Json.JsonException>(() => OfflineState.ReadLedger<Dictionary<string, object>>(player, slot));
        Assert.Equal(2, player.Data.StrAttrs.Count(a => a.Gid == OfflineState.ServerGroup && a.Sid == slot));
    }

    [Theory]
    [InlineData("Player", false)]
    [InlineData("inventory_data", false)]
    [InlineData("Player", true)]
    public async Task Failed_claim_preserves_task_flags_stacks_and_missed_days(string table, bool ownsReward)
    {
        var player = data.NewPlayer();
        var bag = player.InventoryManager.InventoryData;
        var cursor = bag.NextUniqueUid;
        var original = RewardGrant.GetOrCreateAttr(player, 7, 1520);
        original.Val = 2;
        var slot = LocalEventRewards.Slot;
        player.SetStrAttr(OfflineState.ServerGroup, slot, "prior");
        using var db = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = "Data Source=:memory:;Pooling=False;", DbType = DbType.Sqlite,
            IsAutoCloseConnection = false,
            ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
        });
        db.CodeFirst.InitTables<PlayerGameData, InventoryData>();
        db.Insertable(player.Data).ExecuteCommand();
        db.Insertable(bag).ExecuteCommand();
        var previous = DatabaseHelper.sqlSugarScope;
        DatabaseHelper.sqlSugarScope = db;
        try
        {
            async Task<bool> Claim()
            {
                using var receipt = new ActivityReceipt(player);
                OfflineActivityQuests.MarkClaimed(player, receipt.Sync, 1520);
                OfflineActivityQuests.MarkClaimed(player, receipt.Sync, 1521);
                IReadOnlyList<IReadOnlyList<uint>> rows = ownsReward ? [] : [[5, 26, 1, 4, 3]];
                return await receipt.Commit(26, 2, rows, () =>
                    player.SetStrAttr(OfflineState.ServerGroup, slot, "next"), slot);
            }

            db.Ado.ExecuteCommand($"CREATE TRIGGER refuse BEFORE UPDATE ON [{table}] BEGIN SELECT RAISE(ABORT,'refused'); END");
            Assert.False(await Claim());
            Assert.Equal(2u, original.Val);
            Assert.DoesNotContain(player.Data.Attrs, a => a.Gid == 7 && a.Sid == 1521);
            Assert.Equal("prior", CommunityStore.GetSlot(player, slot));
            Assert.Equal(cursor, bag.NextUniqueUid);
            Assert.Empty(bag.Items);
            Assert.Empty(db.Queryable<InventoryData>().Single().Items);
            Assert.Equal(2u, db.Queryable<PlayerGameData>().Single().Attrs.Single(a => a.Gid == 7 && a.Sid == 1520).Val);
            db.Ado.ExecuteCommand("DROP TRIGGER refuse");
            Assert.True(await Claim());
            var saved = db.Queryable<PlayerGameData>().Single();
            Assert.Equal(3u, saved.Attrs.Single(a => a.Gid == 7 && a.Sid == 1520).Val);
            Assert.Equal(1u, saved.Attrs.Single(a => a.Gid == 7 && a.Sid == 1521).Val);
            Assert.Equal("next", saved.StrAttrs.Single(a => a.Gid == OfflineState.ServerGroup && a.Sid == slot).Val);
            var items = db.Queryable<InventoryData>().Single().Items;
            if (ownsReward) Assert.Empty(items);
            else Assert.Equal(3u, items[cursor].ItemCount);
        }
        finally { DatabaseHelper.sqlSugarScope = previous; }
    }
}
