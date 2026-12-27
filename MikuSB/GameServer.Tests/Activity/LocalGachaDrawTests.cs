using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Lineup;
using MikuSB.GameServer.Server.CallGS.Handlers.Gacha;
using System.Text.Json;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class LocalGachaDrawTests(OfflineProgressData fixture)
{
    // 2026-12-28 04:00:00 UTC+8
    private static readonly long Reset = new DateTimeOffset(2026, 12, 28, 4, 0, 0, TimeSpan.FromHours(8))
        .ToUnixTimeSeconds();

    [Fact]
    public void Fresh_player_and_undated_legacy_counts_preserve_total_without_a_phantom_daily_limit()
    {
        var p = fixture.NewPlayer();
        var history = LocalDrawHistory.Read(p);
        Assert.Equal(0u, Gacha_Launch.ReadCounts(p, history, Reset).Today);
        // Full-unlock attributes for group 4 can share the old decimal key with group 5.
        p.Data.Attrs.Add(new PlayerAttr { Gid = 4, Sid = 10001, Val = 999 });
        p.Data.Attrs.Add(new PlayerAttr { Gid = 4, Sid = 10002, Val = 999 });
        Assert.Equal(0u, Gacha_Launch.ReadCounts(p, history, Reset).Total);
        p.Data.Attrs.Add(new PlayerAttr { Gid = 5, Sid = 1, Val = 331 });
        p.Data.Attrs.Add(new PlayerAttr { Gid = 5, Sid = 2, Val = 331 });
        var before = JsonSerializer.Serialize(p.Data.Attrs);
        var counts = Gacha_Launch.ReadCounts(p, history, Reset);
        Assert.Equal(331u, counts.Total);
        Assert.Equal(0u, counts.Today);
        Assert.Equal(before, JsonSerializer.Serialize(p.Data.Attrs));
        Assert.Equal(0u, history.Day);
    }

    [Fact]
    public void Unstamped_history_counts_only_timestamped_pulls_on_this_game_day_across_all_groups()
    {
        var old = JsonSerializer.Deserialize<LocalDrawHistory>("""{"Groups":{}}""")!;
        old.Groups[3] = [new(19, Reset - 1, []), new(19, Reset, [])];
        old.Groups[4] = [new(35, Reset + 60, []), new(35, Reset - 86400, [])];
        var snapshot = old.Counts(10000, 9999, Reset + 90);
        Assert.Equal(2u, snapshot.Today);
        Assert.Equal(10000u, snapshot.Total);
        Assert.Equal(0u, old.Day);
        Assert.Equal(0u, old.Counts(10000, 9999, Reset + 86400).Today);
    }

    [Fact]
    public void Day_stamp_keeps_the_counter_even_when_the_journal_window_is_shorter_than_usage()
    {
        var ledger = new LocalDrawHistory { Day = OfflineActivityState.SignDay(Reset - 1) };
        var snapshot = ledger.Counts(12345, 9990, Reset - 1);
        Assert.Equal(9990u, snapshot.Today);
        Assert.Equal(Reset, snapshot.ToJson()["nReset"]!.GetValue<long>());
        Assert.Equal(9999u, snapshot.Add(9).Today);
        var next = ledger.Counts(12345, 9990, Reset);
        Assert.Equal(0u, next.Today);
        Assert.Equal(12345u, next.Total);
        Assert.Equal(Reset + 86400, next.ToJson()["nReset"]!.GetValue<long>());
        var wire = next.Add(1).Add(10).ToJson();
        Assert.Equal(12356u, wire["nTotal"]!.GetValue<uint>());
        Assert.Equal(11u, wire["nToday"]!.GetValue<uint>());
    }

    [Fact]
    public void Successful_draw_stamps_and_persists_day_without_exposing_the_private_history_on_login()
    {
        var p = fixture.NewPlayer();
        p.LineupManager = new LineupManager(p);
        var history = LocalDrawHistory.Read(p);
        history.Append(p, new MikuSB.Data.Excel.GachaExcel { ID = 37 }, [[1, 1, 2, 1]], Reset);
        var restored = LocalDrawHistory.Read(p);
        Assert.Equal(OfflineActivityState.SignDay(Reset), restored.Day);
        Assert.Equal(11u, restored.Counts(42, 11, Reset + 86399).Today);
        Assert.Equal(0u, restored.Counts(42, 11, Reset + 86400).Today);
        Assert.DoesNotContain(p.ToShiftedAttrKey(10020, 523), p.ToPlayerProto().StrAttrs.Keys);
    }
}
