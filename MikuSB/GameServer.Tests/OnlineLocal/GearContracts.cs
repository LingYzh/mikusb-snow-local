using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

public sealed partial class OnlineContracts
{
    private async Task Supply(uint g, uint d, uint part, uint level, uint count)
    {
        AddTemplate(g, d, part, level);
        sync = new NtfSyncPlayer();
        await RewardGrant.GrantAsync(player, sync, new[] { g, d, part, level, count });
    }

    [Fact]
    public async Task ChipBoxesRecommendationsAndBranchLocksUseRealTables()
    {
        var p = new OnlineState(player, null);
        Assert.Equal(1u, OnlineItems.ChipLevel(p, 1));
        Assert.Equal(0u, OnlineItems.ChipLevel(p, 104));
        var equip = new { nOnlineId = 106, nFormationId = 2, nPos = 5, nChipId = 104 };
        await Rejected("OnlineAssaultOps_Equip", equip);
        var money = Get(1, 125);
        await Supply(4, 1, 43, 1, 2);
        Assert.Empty(sync!.Items);
        Assert.Equal(5u, OnlineItems.ChipLevel(p, 104));
        Assert.Equal(money + 300, Get(1, 125));
        Assert.Equal(2u, Get(7, 21111));
        await Rejected("OnlineAssaultOps_Equip", equip);
        Set(184, 11, 1000);
        await Send("OnlineAssaultOps_Equip", equip);
        Assert.Equal(104u, Get(183, 23));
        await Rejected("OnlineAssaultOps_Equip", equip with { nPos = 4 });
        await Rejected("OnlineAssaultOps_Equip", equip with { nPos = 6 });
        await Rejected("OnlineAssaultOps_Equip", equip with { nOnlineId = 113 });
        await Send("OnlineAssaultOps_Equip", new { equip.nOnlineId, equip.nFormationId, equip.nPos,
            equip.nChipId, bUnEquip = true });
        Assert.Equal(0u, Get(183, 23));
        await Send("OnlineAssaultOps_SystemEquip", new { equip.nOnlineId, equip.nFormationId,
            nSysModIndx = 1, tbEquipList = new[] { new[] { 1, 99999 } } });
        Assert.Equal(1u | 2u << 16, Get(183, 21));
        Assert.Equal(3u | 101u << 16, Get(183, 22));
        Assert.Equal(104u, Get(183, 23));
        Assert.Equal(1u << 8, Get(183, 5));
        await Send("OnlineAssaultOps_ChangeFormation", equip);
        OnlineLogin.Initialize(player);
        Assert.Equal(2u, Get(183, 2));
        Assert.Equal(5u, OnlineItems.ChipLevel(p, 104));
        await Supply(4, 1, 41, 1, 2);
        Assert.Empty(sync!.Items);
        Assert.NotEmpty(sync.Custom);
        Assert.False(OnlineItems.TryGrant(player, sync, new() { LuaType = "itembox" }, 1));
    }

    [Fact]
    public async Task SpeedBoardValidatesWholeBatchAndPackedPositions()
    {
        var change = new { nOnlineId = 113, nFormationId = 1 };
        await Send("OnlineSpeedScore_Equip", new { change.nOnlineId, change.nFormationId, nPos = 3, nBuffId = 2 });
        Assert.Equal(2u, Get(176, 12));
        await Rejected("OnlineSpeedScore_QuickEquip", new { change.nOnlineId, change.nFormationId,
            tbEquipList = new[] { new[] { 2, 4 }, new[] { 1, 3 } } });
        Assert.Equal(2u, Get(176, 12));
        await Rejected("OnlineSpeedScore_Equip", new { change.nOnlineId, change.nFormationId, nPos = 1, nBuffId = 2 });
        await Send("OnlineSpeedScore_QuickEquip", new { change.nOnlineId, change.nFormationId,
            tbEquipList = new[] { new[] { 2, 4 }, new[] { 1, 9 } } });
        Assert.Equal(2u << 16, Get(176, 12));
        Assert.Equal(1u, Get(176, 15));
        await Send("OnlineSpeedScore_QuickEquip", new { change.nOnlineId, change.nFormationId, bAllUnEquip = true });
        Assert.Equal(0u, Get(176, 12));
        Assert.Equal(0u, Get(176, 15));
        await Send("OnlineSpeedScore_ChangeFormation", change with { nFormationId = 3 });
        Assert.Equal(3u, Get(176, 2));
        await Rejected("OnlineSpeedScore_ChangeFormation", change with { nFormationId = 4 });
        // Empty the fixture bag so any valid draw changes the level, including capped buffs.
        foreach (var buff in player.Data.Attrs.Where(a => a.Gid == 176 && a.Sid > 100)) buff.Val = 0;
        await Supply(4, 1, 35, 1, 1);
        Assert.Empty(sync!.Items);
        Assert.NotEmpty(sync.Custom);
    }

    [Fact]
    public async Task SeaValidatesPriceBudgetMutexAndPerFormationOptIn()
    {
        var buy = new { nOnlineId = 108, nModId = 3 };
        Set(1, 115, 499);
        Assert.False((await Send("OnlineSea_BuyMod", buy)).GetValue<bool>());
        Assert.Equal(499u, Get(1, 115));
        Set(1, 115, 1800);
        Assert.Equal(3u, (await Send("OnlineSea_BuyMod", buy)).Number("nModId"));
        Assert.False((await Send("OnlineSea_BuyMod", buy)).GetValue<bool>());
        Assert.Equal(1300u, Get(1, 115));
        await Send("OnlineSea_BuyMod", buy with { nModId = 18 });
        Assert.Equal(800u, Get(1, 115));

        var setup = new { nOnlineId = 108, nFormationId = 2, nSysModIndx = -1, tbEquipList = new[] { 3 } };
        await Send("OnlineSea_Equip", setup);
        Assert.Equal(1u << 3, Get(171, 26));
        var preset = setup with { nSysModIndx = 1, tbEquipList = new[] { 6 } };
        await Rejected("OnlineSea_Equip", preset);
        await Send("OnlineSea_SetAutoBuy", new { setup.nOnlineId, setup.nFormationId, bAutoBuy = true });
        Assert.Equal(4u, Get(171, 5));
        await Rejected("OnlineSea_Equip", preset with { tbEquipList = new[] { 6, 9 } });
        Assert.Equal(800u, Get(1, 115));
        Assert.Equal(1u << 3, Get(171, 26));
        await Send("OnlineSea_Equip", preset);
        await Send("OnlineSea_Equip", preset);
        Assert.Equal(400u, Get(1, 115));
        Assert.Equal(1u << 6, Get(171, 26));
        Assert.Equal(1u << 8, Get(171, 2));
        Set(138, 102, 15_000);
        await Rejected("OnlineSea_Equip", setup with { tbEquipList = new[] { 3, 18 } });
        await Send("OnlineSea_UseFormation", new { setup.nOnlineId, setup.nFormationId, nSysModIndx = -1, bUse = true });
        Assert.Equal(2u, Get(171, 3));
        await Send("OnlineSea_UseFormation", new { setup.nOnlineId, setup.nFormationId, nSysModIndx = 0 });
        Assert.Equal(0u, Get(171, 2));
        await Send("OnlineSea_Equip", setup with { tbEquipList = new[] { 3, 5 } });
        Assert.Equal(40u, Get(171, 26));
    }

    [Fact]
    public async Task WeaponCostsStaleLevelsFreeBranchSwitchAndTowerSlotLimits()
    {
        var level = new { nId = 5, nOldLevel = 0, nSelectLevel = 0 };
        await Rejected("OnlineForbidzone_LevelUp", level);
        await Supply(5, 25, 5, 1, 1);
        await Supply(5, 25, 5, 2, 2);
        await Send("OnlineForbidzone_LevelUp", level);
        Assert.Equal(5u | 1u << 16, Get(140, 105));
        await Rejected("OnlineForbidzone_LevelUp", level);
        await Send("OnlineForbidzone_Equip", level);
        await Send("OnlineForbidzone_LevelUp", level with { nOldLevel = 1 });
        Assert.Equal(5u | 2u << 16, Get(140, 11));
        await Rejected("OnlineForbidzone_LevelUp", level with { nOldLevel = 2 });
        await Send("OnlineForbidzone_LevelUp", level with { nOldLevel = 2, nSelectLevel = 4 });
        Assert.Equal(5u | 4u << 16, Get(140, 11));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
        await Send("OnlineForbidzone_LevelUp", level with { nOldLevel = 4, nSelectLevel = 3 });
        Assert.Equal(5u | 3u << 16, Get(140, 11));
        await Send("OnlineForbidzone_Equip", level);
        Assert.Equal(0u, Get(140, 11));

        var tower = new { nOnlineId = 78, nId = 10 };
        await Send("OnlineTowerRush_Equip", tower);
        Assert.Equal(10u, Get(23, OnlineTables.Sid(78, 3)));
        await Rejected("OnlineTowerRush_Equip", tower with { nId = 11 });
        await Rejected("OnlineTowerRush_Equip", tower with { nId = 1 });
        await Send("OnlineTowerRush_Equip", tower);
        Assert.Equal(0u, Get(23, OnlineTables.Sid(78, 3)));
    }

    [Fact]
    public async Task ActualWeaponUpgradesAndCurrencySpendingAdvanceOnlyTheRelevantQuests()
    {
        var level = new { nId = 5, nOldLevel = 0, nSelectLevel = 0 };
        await Supply(5, 25, 5, 1, 1);
        await Supply(5, 25, 5, 2, 2);
        await Send("OnlineForbidzone_LevelUp", level);
        Assert.Equal(2u, Get(7, 15660));
        Assert.Equal(0u, Get(7, 15662));
        await Send("OnlineForbidzone_LevelUp", level with { nOldLevel = 1 });
        await Send("OnlineForbidzone_LevelUp", level with { nOldLevel = 2, nSelectLevel = 3 });
        await Send("OnlineForbidzone_LevelUp", level with { nOldLevel = 3, nSelectLevel = 4 });
        Assert.Equal(2u, Get(7, 15660));
        Assert.Equal(2u, Get(7, 15662));

        var notification = new NtfSyncPlayer();
        Set(1, 125, 2200);
        Assert.False(RewardGrant.TryConsumeCash(player, notification, 62, 2201));
        Assert.Equal(0u, Get(7, 21125));
        Assert.True(RewardGrant.TryConsumeCash(player, notification, 62, 1000));
        Assert.Equal(2000u, Get(7, 21125));
        Assert.True(RewardGrant.TryConsumeCash(player, notification, 62, 1200));
        Assert.Equal(4000u, Get(7, 21125));
        Assert.Equal(4400u, Get(7, 21126));
        Assert.Equal(0u, Get(7, 21123));
        AddTemplate(4, 3, 2, 1);
        var claim = new { nOnlineId = 106, tbIdList = new[] { 21125, 21126 } };
        await Awards("OnlineAssaultOps_QuestAward", claim, 1);
        OnlineLogin.Initialize(player);
        Assert.Equal(0u, Get(1, 125));
        await Awards("OnlineAssaultOps_QuestAward", claim, 0);
        Assert.Equal(4001u, Get(7, 21125));
    }
}
