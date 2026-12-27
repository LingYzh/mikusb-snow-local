using System.Reflection;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    // Use the production manager load order without running unrelated login grants.
    private async Task<PlayerInstance> OpenInventoryFromDisk()
    {
        DatabaseHelper.UidInstanceMap.TryRemove(owner.Uid, out _);
        var actor = new PlayerInstance(DatabaseHelper.GetInstance<PlayerGameData>(owner.Uid)!);
        var init = typeof(PlayerInstance).GetMethod("InitialPlayerManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (ValueTask)init.Invoke(actor, null)!;
        return actor;
    }

    [Fact]
    public async Task InventoryCursor_legacy_stack_survives_grant_save_and_reopen()
    {
        var state = owner.InventoryManager.InventoryData;
        state.Items[100000] = new() { UniqueId = 100000, ItemCount = 11, TemplateId = 9001 };
        Assert.True(DatabaseHelper.TrySaveDatabaseType(state));
        var actor = await OpenInventoryFromDisk();
        var bag = actor.InventoryManager.InventoryData;
        var sync = new NtfSyncPlayer();
        await RewardGrant.GrantAsync(actor, sync, [5, 5, 1, 1, 2]);
        Assert.Equal(11u, bag.Items[100000].ItemCount);
        Assert.Equal(100001u, Assert.Single(sync.Items).Id);
        Assert.Equal(2u, bag.Items[100001].ItemCount);
        Assert.Equal(100002u, bag.NextUniqueUid);
        Assert.True(DatabaseHelper.TrySaveDatabaseType(bag));
        var saved = (await OpenInventoryFromDisk()).InventoryManager.InventoryData;
        Assert.Equal(100002u, saved.NextUniqueUid);
        Assert.Equal(11u, saved.Items[100000].ItemCount);
        Assert.Equal(9001ul, saved.Items[100000].TemplateId);
        Assert.Equal(2u, saved.Items[100001].ItemCount);
    }

    [Theory]
    [InlineData(0u, 100000u)]
    [InlineData(100000u, 100000u)]
    [InlineData(570000u, 570000u)]
    [InlineData(uint.MaxValue, 100000u)]
    [InlineData(uint.MaxValue - 1, 100000u)]
    public async Task InventoryCursor_default_or_damaged_cursor_is_repaired_in_memory_only(uint input, uint expected)
    {
        var source = owner.InventoryManager.InventoryData;
        source.NextUniqueUid = input;
        Assert.True(DatabaseHelper.TrySaveDatabaseType(source));
        var actor = await OpenInventoryFromDisk();
        var bag = actor.InventoryManager.InventoryData;
        Assert.Equal(expected, bag.NextUniqueUid);
        Assert.Equal(input, db.Queryable<InventoryData>().Single(r => r.Uid == owner.Uid).NextUniqueUid);
        Assert.Equal(1u, actor.CharacterManager.CharacterData.NextCharacterGuid);
        var sync = new NtfSyncPlayer();
        await RewardGrant.GrantAsync(actor, sync, [5,5,1,1,2]);
        Assert.Equal(expected, Assert.Single(sync.Items).Id);
    }

    [Theory]
    [InlineData("inventory")]
    [InlineData("weapon")]
    [InlineData("support")]
    [InlineData("skin")]
    [InlineData("character")]
    public async Task InventoryCursor_reserves_sparse_keys_and_mismatched_wire_ids_in_all_categories(string kind)
    {
        const uint high = 8_000_001;
        var bag = owner.InventoryManager.InventoryData;
        var roster = owner.CharacterManager.CharacterData;
        roster.NextCharacterGuid = 12;
        switch (kind)
        {
            case "inventory": bag.Items[high] = new() { UniqueId = 200000 }; break;
            case "weapon": bag.Weapons[200000] = new() { UniqueId = high }; break;
            case "support": bag.SupportCards[high] = new() { UniqueId = 0 }; break;
            case "skin": bag.Skins[200000] = new() { UniqueId = high }; break;
            case "character": roster.Characters.Add(new() { Guid = high }); break;
        }
        Assert.True(DatabaseHelper.TrySaveDatabaseType(bag));
        Assert.True(DatabaseHelper.TrySaveDatabaseType(roster));
        var actor = await OpenInventoryFromDisk();
        Assert.Equal(12u, actor.CharacterManager.CharacterData.NextCharacterGuid);
        Assert.Equal(high + 1, actor.InventoryManager.InventoryData.NextUniqueUid);
        InventoryFlags.RepairNextUniqueUid(actor);
        Assert.Equal(high + 1, actor.InventoryManager.InventoryData.NextUniqueUid);
        Assert.Equal(roster.Characters.Select(x => x.Guid), actor.CharacterManager.CharacterData.Characters.Select(x => x.Guid));
    }

    [Fact]
    public async Task InventoryCursor_extreme_ids_choose_a_contiguous_safe_run_and_preserve_entries_on_rollback()
    {
        var original = owner.InventoryManager.InventoryData;
        original.Items[100000] = new() { UniqueId = 100000, TemplateId = 9001, ItemCount = 11 };
        original.Weapons[100002] = new() { UniqueId = 100005 };
        original.Skins[100010] = new() { UniqueId = uint.MaxValue };
        original.SupportCards[uint.MaxValue - 1] = new() { UniqueId = 100021 };
        var roster = owner.CharacterManager.CharacterData;
        roster.Characters.Add(new() { Guid = 100023 });
        Assert.True(DatabaseHelper.TrySaveDatabaseType(original));
        Assert.True(DatabaseHelper.TrySaveDatabaseType(roster));
        var actor = await OpenInventoryFromDisk();
        var bag = actor.InventoryManager.InventoryData;
        Assert.Equal(100024u, bag.NextUniqueUid);
        var letter = Letter(Mid, Supply(3));
        Assert.True(LocalMailbox.Deliver(actor, letter));
        // The private SQLite database declines the update after the grant has assigned an ID.
        db.Ado.ExecuteCommand("CREATE TRIGGER decline_inventory BEFORE UPDATE ON inventory_data BEGIN SELECT RAISE(IGNORE); END");
        var reachedCommit = false;
        Assert.Null(await MailAward.Grant(actor, letter, () =>
        {
            reachedCommit = true;
            Assert.Equal(3u, bag.Items[100024].ItemCount);
            Assert.Equal(100025u, bag.NextUniqueUid);
        }, 402));
        db.Ado.ExecuteCommand("DROP TRIGGER decline_inventory");
        Assert.True(reachedCommit);
        Assert.Equal(100024u, bag.NextUniqueUid);
        Assert.Equal(11u, Assert.Single(bag.Items.Values).ItemCount);
        Assert.Equal(100005u, bag.Weapons[100002].UniqueId);
        Assert.Equal(uint.MaxValue, bag.Skins[100010].UniqueId);
        Assert.Equal(100021u, bag.SupportCards[uint.MaxValue - 1].UniqueId);
        Assert.Equal(100023u, Assert.Single(actor.CharacterManager.CharacterData.Characters).Guid);
        var sync = new NtfSyncPlayer();
        await RewardGrant.GrantAsync(actor, sync, [5,5,1,1,2]);
        Assert.Equal(100024u, Assert.Single(sync.Items).Id);
        Assert.True(DatabaseHelper.TrySaveDatabaseType(bag));
        var saved = (await OpenInventoryFromDisk()).InventoryManager.InventoryData;
        Assert.Equal(100025u, saved.NextUniqueUid);
        Assert.Equal(11u, saved.Items[100000].ItemCount);
        Assert.Equal(2u, saved.Items[100024].ItemCount);
    }
}
