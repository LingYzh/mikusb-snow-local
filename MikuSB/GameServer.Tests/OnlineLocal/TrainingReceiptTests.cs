using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

public sealed partial class OnlineContracts
{
    private async Task CheckTrainingError(string api, object request, string reason = "ui.TxtNotOpen")
    {
        var reply = await Send(api, request);
        Assert.Null(sync);
        Assert.Equal(reason, reply["sErr"]!.ToString());
        Assert.Equal(reason, reply["sError"]!.ToString());
        Assert.True(reply["bLocalTrainingError"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData(78, 9502, 1)]
    [InlineData(106, 60208, 9)]
    public async Task Training_commits_pending_run_cash_counters_and_receipt_together(int mode, int level, int team)
    {
        const string enter = "OnlineTraining_EnterLevel", settle = "OnlineTraining_LevelSettlement";
        var entry = new { nOnlineId = mode, nID = level, nTeamID = team };
        AdvertisePractice(player);
        Set(10009, 96, OfflineActivityState.SignDayNow() - 7);
        Set(10013, 2405, 1234);
        Set(25, 5, 650);
        Set(OfflineActivityQuests.LoginDayGroup, 2, OfflineActivityState.SignDayNow() - 7);
        await WithPersonalStorage(async db =>
        {
            PlayerGameData Cold() => db.Queryable<PlayerGameData>().Single();
            static string State(PlayerGameData owner) => JsonSerializer.Serialize(new { owner.Attrs, owner.StrAttrs });
            void Reject() => db.Ado.ExecuteCommand(
                "CREATE TRIGGER reject_training BEFORE UPDATE ON Player BEGIN SELECT RAISE(IGNORE); END");
            void Allow() => db.Ado.ExecuteCommand("DROP TRIGGER reject_training");
            var before = State(Cold());
            Reject();
            await CheckTrainingError(enter, entry);
            Assert.Equal(before, State(player.Data));
            Assert.Equal(before, State(Cold()));
            Allow();
            var token = (await Send(enter, entry)).Number("nSeed");
            Assert.NotEqual(0u, token);
            var report = new { entry.nID, nSeed = token, nDestructibleNum = 1 };
            var pending = State(Cold());
            Assert.Equal(pending, State(player.Data));
            Assert.NotEqual(before, pending);
            Reject();
            await Rejected("OnlineTraining_LevelFail", new { entry.nID });
            await CheckTrainingError(enter, entry);
            await CheckTrainingError(settle, report);
            var invalid = await Send(settle, report with { nSeed = token + 1 });
            Assert.NotNull(invalid["sErr"]);
            Assert.Null(invalid["bLocalTrainingError"]);
            Assert.Null(sync);
            Assert.Equal(pending, State(Cold()));
            Assert.Equal(pending, State(player.Data));
            Assert.Equal(0u, Get(24, (uint)level));
            Assert.Equal(0u, Get(1, 5));
            Assert.Equal(0u, Get(1, 7));
            Assert.Equal(650u, Get(25, 5));
            Assert.Equal(1234u, Get(10013, 2405));
            Allow();
            var result = await Send(settle, report);
            Assert.Equal(2, result[0]!.AsArray().Count);
            Assert.NotNull(sync);
            Assert.Equal(20u, Get(1, 5));
            Assert.Equal(2000u, Get(1, 7));
            Assert.Equal(1u, Get(24, (uint)level));
            Assert.Equal(1u, OfflineTrainingQuests.Read(player)!.Weekly);
            Assert.Equal(State(player.Data), State(Cold()));
            Assert.True(JsonNode.DeepEquals(result, await Send(settle, report)));
            Assert.Null(sync);
            Assert.Equal(1u, Get(24, (uint)level));
            Assert.Equal(1u, OfflineTrainingQuests.Read(player)!.Weekly);

            var next = report with { nSeed = (await Send(enter, entry)).Number("nSeed") };
            var repeated = State(Cold());
            Reject();
            await CheckTrainingError(settle, next);
            Assert.Equal(repeated, State(player.Data));
            Assert.Equal(repeated, State(Cold()));
            Allow();
            Assert.Empty((await Send(settle, next))[0]!.AsArray());
            Assert.Equal(2u, Get(24, (uint)level));
            Assert.Equal(2u, OfflineTrainingQuests.Read(player)!.Weekly);
            Assert.Equal(20u, Get(1, 5));
            Assert.Equal(2000u, Get(1, 7));
            Assert.Equal(State(player.Data), State(Cold()));
            NoCoopParticipation(player);
        });
    }

    [Fact]
    public async Task Training_preserves_the_original_attempt_at_the_gold_cap_or_with_unreadable_history()
    {
        const string settle = "OnlineTraining_LevelSettlement";
        var entry = new { nOnlineId = 78, nID = 9502, nTeamID = 1 };
        await WithPersonalStorage(async db =>
        {
            var token = (await Send("OnlineTraining_EnterLevel", entry)).Number("nSeed");
            var report = new { entry.nID, nSeed = token };
            Set(1, 5, uint.MaxValue - 19);
            await CheckTrainingError(settle, report, "tip.congif_err");
            Assert.Equal(0u, Get(1, 7));
            Assert.Equal(0u, Get(24, 9502));
            Set(1, 5, uint.MaxValue - 20);
            player.SetStrAttr(OfflineState.ServerGroup, OfflineTrainingQuests.Slot, "invalid");
            await Rejected(settle, report);
            Assert.Equal(0u, Get(24, 9502));
            Assert.Equal("invalid", player.Data.StrAttrs.Single(a =>
                a.Gid == OfflineState.ServerGroup && a.Sid == OfflineTrainingQuests.Slot).Val);
            OfflineState.Clear(player, OfflineTrainingQuests.Slot);
            Assert.Equal(2, (await Send(settle, report))[0]!.AsArray().Count);
            Assert.Equal(uint.MaxValue, Get(1, 5));
            Assert.Equal(2000u, Get(1, 7));
            Assert.Equal(1u, Get(24, 9502));
        });
    }
}
