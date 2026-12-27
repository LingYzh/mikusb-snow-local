using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Achievement;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    [Fact]
    public async Task Native_single_and_quick_share_receipts_after_capacity_and_write_failures()
    {
        var first = RewardGrant.GetOrCreateAttr(owner, 2, 203);
        var second = RewardGrant.GetOrCreateAttr(owner, 2, 225);
        var balance = RewardGrant.GetOrCreateAttr(owner, 1, 7);
        first.Val = second.Val = 2;
        balance.Val = uint.MaxValue - 14;
        RewardGrant.Save(owner);
        var quick = new Achievement_QuickGetReward();
        const string both = """{"nType":2,"tbIdList":[225,203,203]}""";
        db.Ado.ExecuteCommand("CREATE TRIGGER deny BEFORE UPDATE ON Player BEGIN SELECT RAISE(IGNORE); END;");
        await quick.Handle(owner.Connection!, both, 0);
        Assert.Equal(2u, first.Val);
        Assert.Equal(2u, second.Val);
        Assert.Equal(uint.MaxValue - 14, balance.Val);
        db.Ado.ExecuteCommand("DROP TRIGGER deny;");
        var restored = Reload(owner);
        await quick.Handle(restored.Connection!, both, 0);
        restored = Reload(restored);
        Assert.Equal(3u, RewardGrant.GetOrCreateAttr(restored, 2, 203).Val);
        Assert.Equal(2u, RewardGrant.GetOrCreateAttr(restored, 2, 225).Val);
        var silver = RewardGrant.GetOrCreateAttr(restored, 1, 7);
        Assert.Equal(uint.MaxValue - 9, silver.Val);
        silver.Val--;
        var single = new Achievement_GetReward();
        await single.Handle(restored.Connection!, """{"nId":225}""", 0);
        restored = Reload(restored);
        await quick.Handle(restored.Connection!, both, 0);
        Assert.Equal(3u, RewardGrant.GetOrCreateAttr(restored, 2, 225).Val);
        Assert.Equal(uint.MaxValue, RewardGrant.GetOrCreateAttr(restored, 1, 7).Val);
    }

    [Fact]
    public async Task Achievement_cannot_eat_a_partial_stack_or_a_failed_inventory_write()
    {
        var supply = GameData.SuppliesData[GameResourceTemplateId.FromGdpl(5, 5, 1, 1)];
        var cap = InventoryManager.GetSuppliesMaxCount(supply);
        var stack = (await owner.InventoryManager.AddSuppliesItem(supply, cap - 4, sendPacket: false))!;
        uint[][] awards = [[5, 5, 1, 1, 3], [5, 5, 1, 1, 2], [4, 3, 1, 1, 4]];
        using (var payout = new AchievementPayout(owner)) Assert.False(payout.Fits(awards));
        stack.ItemCount--;
        RewardGrant.Save(owner);
        db.Ado.ExecuteCommand("CREATE TRIGGER deny BEFORE UPDATE ON inventory_data BEGIN SELECT RAISE(IGNORE); END;");
        using (var payout = new AchievementPayout(owner))
        {
            Assert.True(payout.Fits(awards));
            var sync = new NtfSyncPlayer();
            RewardGrant.GetOrCreateAttr(owner, 2, 225).Val = 3;
            await RewardGrant.GrantManyAsync(owner, sync, awards);
            Assert.Equal(cap, stack.ItemCount);
            Assert.False(payout.Commit(sync));
        }
        Assert.Equal(cap - 5, stack.ItemCount);
        Assert.DoesNotContain(owner.Data.Attrs, x => x.Gid == 2 && x.Sid == 225);
        var restored = Reload(owner);
        Assert.DoesNotContain(restored.Data.Attrs, x => x.Gid == 2 && x.Sid == 225);
        Assert.Equal(cap - 5, restored.InventoryManager.InventoryData.Items[stack.UniqueId].ItemCount);
    }
}
