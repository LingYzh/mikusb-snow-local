using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.Packet.Recv.OnlineLocal;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

public sealed partial class OnlineContracts
{
    private static void NoCoopParticipation(PlayerInstance owner)
    {
        var state = new OnlineState(owner, null);
        Assert.Equal(0u, state.Get(23, 1));
        Assert.Equal(0u, state.Get(23, 2));
        foreach (var id in new uint[] { 201, 202, 4115, 4125, 4142, 7436, 7437, 7438, 9502 })
            Assert.Equal(0u, state.Get(7, id));
    }

    [Fact]
    public async Task TrainingBindsModeAndRestoresOnePendingSettlementWithoutGrantingCoopCredit()
    {
        const string begin = "OnlineTraining_EnterLevel", settle = "OnlineTraining_LevelSettlement";
        var pair = new { nOnlineId = 78, nID = 9502, nTeamID = 1 };
        var modes = LocalTables.Rows("online/online").Where(m => LocalTables.Numbers(m["Training"]).Contains(9502u))
            .Select(m => m.Number("Id")).Order().ToArray();
        Assert.Equal(new uint[] { 78, 79, 95, 96 }, modes);
        foreach (var mode in new[] { 108, 109, 110 })
            await Rejected(begin, pair with { nOnlineId = mode, nID = 9200 });
        foreach (var mode in new[] { 106, 107 })
            await Rejected(begin, pair with { nOnlineId = mode, nID = 60208 });
        foreach (var level in new[] { 10, 11, 12 })
            await Rejected(begin, pair with { nID = level });
        await Rejected(begin, pair with { nTeamID = 0 });
        var token = (await Send(begin, pair)).Number("nSeed");
        Assert.NotEqual(0u, token);
        await Rejected("OnlineTraining_LevelFail", new { pair.nID, nSeed = token + 1 });
        var route = CallGSRouter.FindSettlement(settle)!;
        var body = JsonSerializer.SerializeToNode(new { pair.nID, nSeed = token });
        var recovered = RestoreAttributes(player);
        await WithPersonalStorage(async db =>
        {
            db.Insertable(recovered.Data).ExecuteCommand();
            var (result, changes) = await route.Execute(recovered, settle, body);
            Assert.Equal(2, result[0]!.AsArray().Count);
            Assert.NotNull(changes);
            var paid = RestoreAttributes(recovered);
            var (replay, nothing) = await route.Execute(paid, settle, body);
            Assert.True(JsonNode.DeepEquals(result, replay));
            Assert.Null(nothing);
            var state = new OnlineState(paid, null);
            Assert.Equal(1u, state.Get(24, 9502));
            Assert.Equal(20u, state.Get(1, 5));
            Assert.Equal(2000u, state.Get(1, 7));
            NoCoopParticipation(paid);
        });

        // On a separate copy of the same initial save all four modes share one first-clear key.
        for (var i = 0; i < modes.Length; i++)
        {
            var seed = i == 0 ? token : (await Send(begin, pair with { nOnlineId = (int)modes[i] })).Number("nSeed");
            var paidItems = await Send(settle, new { pair.nID, nSeed = seed });
            Assert.Equal(i == 0 ? 2 : 0, paidItems[0]!.AsArray().Count);
            Assert.Equal((uint)i + 1, Get(24, 9502));
            Assert.Equal(20u, Get(1, 5));
            Assert.Equal(2000u, Get(1, 7));
        }
        NoCoopParticipation(player);
    }

    [Fact]
    public async Task SoloBossCompletesFiveStagesAndElevenDamageThresholdsExactlyOnce()
    {
        const string begin = "OnlineBoss_EnterLevel", settle = "OnlineBoss_LevelSettlement";
        var open = await Send("OnlineBoss_CheckOpenAct");
        Assert.Equal(OnlineTables.LocalEnd, open.Number("nEndTime"));
        var roster = open["tbLevel"]!.AsArray();
        Assert.All(roster, level => Assert.Equal(OnlineTables.LocalEnd, level.At(2)));
        uint[] caps = [76_650, 132_550, 213_300, 319_675];
        async Task Fight(uint id, bool win, uint damage, uint expected)
        {
            var seed = (await Send(begin, new { nID = id, nTeamID = 1 })).Number("nSeed");
            Assert.NotEqual(0u, seed);
            var report = new { nID = id, nSeed = seed, nAllDamage = damage, bSuccess = win };
            var receipt = await Send(settle, report);
            Assert.Equal(expected, receipt.Number("nAllDamage"));
            Assert.True(JsonNode.DeepEquals(receipt, await Send(settle, report)));
            Assert.Null(sync);
            await Rejected(settle, report with { bSuccess = !win });
        }
        await Fight(2020, false, 76_650, 76_650);
        await Rejected(begin, new { nID = 2021, nTeamID = 1 });
        for (var i = 0; i < caps.Length; i++)
        {
            var id = roster[i].At(0);
            Assert.Equal((uint)i + 2020, id);
            await Fight(id, true, uint.MaxValue, caps[i]);
            Assert.Equal(caps[i], Get(119, id));
            Assert.Equal(1u, Get(22, id));
        }
        await Fight(2024, false, 257_825, 257_825);
        await Fight(2024, false, 100, 100);
        Assert.Equal(257_825u, Get(119, 2024));
        Assert.Equal(0u, Get(22, 2024));
        Assert.Equal(1_000_000u, Assert.Single(OnlineRanks.List(player, "OnlineBossCoop_Rank10").List).Score);
        Assert.Empty(OnlineRanks.List(player, "OnlineBossCoop_Rank9").List);
        var request = new { tbIdList = Enumerable.Range(1, 11).ToArray() };
        await Awards("OnlineBoss_DamageAward", request, 22);
        OnlineLogin.Initialize(player);
        await Awards("OnlineBoss_DamageAward", request, 0);
        Assert.Equal(4094u, Get(120, 2));
        Assert.Equal(90u, Get(1, 5));
        Assert.Equal(69_000u, Get(1, 7));
        uint Owned(uint level) => player.InventoryManager.InventoryData.Items.Values.Single(i =>
            i.TemplateId == GameResourceTemplateId.FromGdpl(5, 5, 1, level)).ItemCount;
        Assert.Equal(25u, Owned(1));
        Assert.Equal(10u, Owned(2));
        NoCoopParticipation(player);
    }

    [Theory]
    [InlineData(1u, 2501u, 21009)]
    [InlineData(2u, 2511u, 21015)]
    public async Task OnlyConfirmedWorldScoresCreditSixOwnTasksPerPhase(uint phase, uint level, int first)
    {
        AddTemplate(5, 29, 18, 1);
        Set(179, 1, phase);
        var enter = new { nID = 1, nActID = phase, nLevelID = level, nTeamID = 1 };
        var tasks = Enumerable.Range(first, 6).ToArray();
        var request = new { tbTaskID = tasks.Concat(tasks).Append(21001).ToArray() };
        foreach (var damage in new[] { 29_999_999, 60_000_000, 100_000_000 })
        {
            var token = (await Send("WorldBossLogic_EnterLevel", enter)).Number("nSeed");
            var result = new { enter.nID, enter.nActID, enter.nLevelID, enter.nTeamID, nSeed = token,
                nDamageNum = damage };
            var save = new { enter.nID, enter.nActID, enter.nLevelID, nSeed = token, bRecord = true };
            await Rejected("WorldBossLogic_LevelFail", new { enter.nID, enter.nActID, enter.nLevelID, enter.nTeamID,
                nSeed = token, nDamageNum = damage, nManualExit = 2 });
            var before = Get(179, 2);
            var api = damage == 60_000_000 ? "WorldBossLogic_LevelFail" : "WorldBossLogic_LevelSettlement";
            Assert.Equal((uint)damage, (await Send(api, result)).Number("nDamageNum"));
            await Rejected(api, result);
            Assert.Equal(before, Get(179, 2));
            Set(179, 1, 3 - phase);
            await Rejected("WorldBossLogic_Record", save);
            Set(179, 1, phase);
            if (before == 3)
            {
                var restored = RestoreAttributes(player);
                var reply = await Handlers["WorldBossLogic_Record"].Execute(restored, "WorldBossLogic_Record",
                    JsonSerializer.SerializeToNode(save));
                Assert.True(reply.Payload["bRecord"]!.GetValue<bool>());
                Assert.Equal(2u, new OnlineState(restored, null).Get(179, 2));
            }
            Assert.True((await Send("WorldBossLogic_Record", save))["bRecord"]!.GetValue<bool>());
            await Rejected("WorldBossLogic_Record", save);
            Assert.Equal(before - 1, Get(179, 2));
            Assert.Equal((uint)damage * 2, Get(7, (uint)first + 2));
        }
        await Rejected("WorldBossLogic_EnterLevel", enter);
        await Send("WorldBossLogic_UpdateProgressTask", new { enter.nID });
        Assert.Equal(189u, OnlineLogin.WorldDamage(player, "WorldBoss_Global_" + level));
        Assert.Equal(6, (await Send("WorldBossLogic_GetReward", request))["tbAward"]!.AsArray().Count);
        OnlineLogin.Initialize(player);
        Assert.Empty((await Send("WorldBossLogic_GetReward", request))["tbAward"]!.AsArray());
        Assert.All(tasks, id => Assert.Equal(1u, Get(7, (uint)id) & 1));
        Assert.Equal(140u, Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount);
        Assert.Equal(0u, Get(7, phase == 1 ? 21015u : 21009u));
        Assert.Equal(0u, Get(7, 21001));
        NoCoopParticipation(player);
    }

    [Fact]
    public async Task WorldLineupRanksUseEarliestTimeThenHigherTeamIdAndRespectTheRecordLimit()
    {
        const string name = "WorldBoss_Rank_1002";
        for (uint i = 1; i <= 99; i++)
        {
            var slot = 1000 + i * 10;
            Set(179, slot + 1, i);
            Set(179, slot + 2, 100);
            Set(179, slot + 3, i switch { 1 => 901, 2 => 902, 3 => 903, 4 => 100_001, _ => 901 });
            Set(179, slot + 6, 1);
            Set(179, slot + 7, 2);
            Set(179, slot + 9, i == 1 ? 10u : 11u);
        }
        Assert.Equal(new[] { "00901", "00903", "00902" },
            OnlineRanks.List(player, name).List.Select(r => r.MemberName));
        var query = OnlineRanks.Query(player, new StringArray { List = { name, "00902" } });
        Assert.Equal(3u, query.Rank);
        Assert.Equal(3u, query.Sum);
        Assert.Single(OnlineRanks.List(player, "WorldBoss_Rank_2002").List);
        var enter = new { nID = 1, nActID = 2, nLevelID = 2511, nTeamID = 1 };
        var token = (await Send("WorldBossLogic_EnterLevel", enter)).Number("nSeed");
        await Send("WorldBossLogic_LevelSettlement", new { enter.nID, enter.nActID, enter.nLevelID, enter.nTeamID,
            nSeed = token, nDamageNum = 1_000_000 });
        await Send("WorldBossLogic_Record", new { enter.nID, enter.nActID, enter.nLevelID, nSeed = token, bRecord = true });
        Assert.Equal(100u, Get(179, 2001));
        Assert.Equal(1_000_000u, Get(179, 2002));
        await Rejected("WorldBossLogic_EnterLevel", enter);
        Assert.Equal(2u, Get(179, 2));
        Assert.Equal(0u, Get(179, 2011));
    }

    [Fact]
    public void MondayAtFourResetsOnlyCurrentDailyAndWeeklyTracksOnce()
    {
        var today = OfflineActivityState.SignDayNow();
        var monday = today + 7 + (7 - (today + 3) % 7) % 7;
        var boundary = (long)monday * 86400 - 14400;
        Assert.Equal(monday - 1, OfflineActivityState.SignDay(boundary - 1));
        Assert.Equal(monday, OfflineActivityState.SignDay(boundary));
        OnlineLogin.RefreshDay(player, null, monday - 1);
        uint[] daily = [15001, 15501, 17001], weekly = [15002, 15502, 17018, 21102];
        uint[] preserved = [15005, 21104, 9851, 9852];
        foreach (var id in daily.Concat(weekly).Concat(preserved)) Set(7, id, 3);
        Set(23, 1, 99);
        Set(23, 2, 8);
        Set(179, 2, 0);
        Set(184, 11, 12_000);
        var delta = new NtfSyncPlayer();
        OnlineLogin.RefreshDay(player, delta, monday - 1);
        Assert.Empty(delta.Custom);
        Assert.Equal(0u, Get(179, 2));
        OnlineLogin.RefreshDay(player, delta, monday);
        Assert.NotEmpty(delta.Custom);
        Assert.Equal(3u, Get(179, 2));
        Assert.Equal(0u, Get(23, 1));
        Assert.Equal(0u, Get(23, 2));
        Assert.All(daily.Concat(weekly), id => Assert.Equal(0u, Get(7, id)));
        Assert.All(preserved, id => Assert.Equal(3u, Get(7, id)));
        Assert.Equal(12_000u, Get(184, 11));
        foreach (var id in daily.Concat(weekly)) Set(7, id, 5);
        Set(179, 2, 1);
        OnlineLogin.RefreshDay(player, null, monday);
        OnlineLogin.RefreshDay(player, null, monday - 1);
        Assert.Equal(1u, Get(179, 2));
        OnlineLogin.RefreshDay(player, null, monday + 1);
        Assert.All(daily, id => Assert.Equal(0u, Get(7, id)));
        Assert.All(weekly, id => Assert.Equal(5u, Get(7, id)));
    }

    [Fact]
    public void StaleLockedOrDuplicatedChipsAreNotEquippedGoldMilestonesAtLogin()
    {
        // Slot four contains a valid main chip. Other slots contain duplicates, a locked
        // branch, or out-of-range quality data from a stale save.
        Set(183, 134, Get(183, 134) | 5u << 10);
        Set(183, 135, 5u << 10 | 8u << 20);
        Set(183, 12, 101u << 16);
        Set(183, 13, 104u | 104u << 16);
        Set(183, 14, 105u | 101u << 16);
        Set(183, 15, 101u | 101u << 16);
        OnlineLogin.Initialize(player);
        Assert.Equal(4u, Get(7, 21112));
        Assert.Equal(2u, Get(7, 21119));
        Assert.Equal(2u, Get(7, 21120));
        Set(184, 11, 15_000);
        Set(184, 13, 10_000);
        OnlineLogin.Initialize(player);
        Assert.Equal(4u, Get(7, 21119));
        Assert.Equal(4u, Get(7, 21120));
        Assert.Equal(104u | 104u << 16, Get(183, 13));
        Assert.Equal(5u << 10 | 8u << 20, Get(183, 135));
    }

    [Fact]
    public async Task LoginRebuildsOnlyOwnedEquipmentAndKeepsHistoricPassDataOutsideTheLevelGate()
    {
        Set(183, 3, 2);
        Set(184, 1, 3);
        Set(184, 2, 3);
        Set(184, 15, 13_000);
        Set(184, 16, 0x421);
        Set(184, 11, 14_999);
        Set(184, 13, 10_000);
        Set(183, 134, Get(183, 134) | 5u << 10);
        Set(140, 105, 5 | 4u << 16);
        OnlineLogin.Initialize(player);
        var state = new OnlineState(player, null);
        Assert.Equal(1u, Get(183, 3));
        Assert.Equal(1u, Get(184, 1));
        Assert.Equal(2u, Get(184, 2));
        Assert.Equal(13_000u, Get(184, 15));
        Assert.Equal(0x421u, Get(184, 16));
        Assert.Equal(0u, OnlineItems.PassLevel(state, 3));
        Assert.Equal(24u, OnlineItems.TotalLevels(state));
        Assert.Equal(2u, Get(7, 21111));
        Assert.Equal(2u, Get(7, 15660));
        Assert.Equal(2u, Get(7, 15662));
        Assert.Equal(0u, Get(7, 21104));
        await Supply(4, 1, 43, 1, 1);
        var equip = new { nOnlineId = 106, nFormationId = 1, nPos = 10, nChipId = 104 };
        await Rejected("OnlineAssaultOps_Equip", equip);
        Set(184, 11, 15_000);
        OnlineLogin.Initialize(player);
        Assert.Equal(25u, OnlineItems.TotalLevels(state));
        Assert.Equal(30u, Get(7, 21114));
        Assert.Equal(20u, Get(7, 21116));
        Assert.Equal(40u, Get(7, 21117));
        Assert.Equal(50u, Get(7, 21118));
        await Send("OnlineAssaultOps_Equip", equip);
        Assert.Equal(104u << 16, Get(183, 15));
        NoCoopParticipation(player);
    }
}
