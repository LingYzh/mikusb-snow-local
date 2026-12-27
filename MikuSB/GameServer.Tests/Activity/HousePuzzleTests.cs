using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using MikuSB.GameServer.Server.CallGS.Handlers.House;
using System.Text.Json.Nodes;
using Xunit;
using Placement = MikuSB.GameServer.Game.House.OfflineHouse.Placement;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class HousePuzzleTests(OfflineProgressData data)
{
    private const uint Monday = 21004;
    private readonly PlayerInstance player = data.NewPlayer();
    private readonly NtfSyncPlayer sync = new();
    private uint Value(uint sid, uint gid = 101) =>
        player.Data.Attrs.SingleOrDefault(a => a.Gid == gid && a.Sid == sid)?.Val ?? 0;

    private uint[] Positions() => player.Data.Attrs
        .Where(a => a.Gid == 101 && a.Sid is > 3000 and <= 3028 && a.Val > 0).Select(a => a.Val).ToArray();

    private OfflineHouse Open(uint day = Monday)
    {
        var house = new OfflineHouse(player, sync);
        house.RefreshPuzzle(day);
        return house;
    }

    [Fact]
    public void Drops_refresh_on_monday_wednesday_and_friday_but_not_on_login_or_retries()
    {
        var house = Open();
        Assert.Equal(4u, Value(3031));
        Assert.Equal(0u, Value(1402, 7));
        var initial = Positions();
        Assert.Equal(5, initial.Distinct().Count());
        Assert.Empty(house.CollectClips([0, 999]));
        Assert.Single(house.CollectClips([initial[0], initial[0]]));
        Assert.Equal(4, house.CollectClips(initial).Count);
        Assert.Empty(house.CollectClips(initial));
        Assert.Equal(10u, Value(1402, 7));
        Assert.Equal(9u, Value(3031));
        Open(Monday + 1);
        Assert.Empty(Positions());
        house = Open(Monday + 2);
        Assert.Equal(5, house.CollectClips(Positions()).Count);
        Assert.Equal(20u, Value(1407, 7));
        Open(Monday + 3);
        Assert.Empty(Positions());
        Open(Monday + 4);
        var friday = Positions();
        Open(Monday + 6);
        Assert.Equal(friday, Positions());
        RewardGrant.GetOrCreateAttr(player, 101, 3031).Val = 199;
        Assert.Empty(Open(Monday + 6).CollectClips(friday));
        Assert.Equal(friday, Positions());
    }

    [Fact]
    public void Missed_drops_accumulate_only_up_to_capacity_and_clock_rollback_gives_no_extra_batch()
    {
        var house = Open();
        Assert.Equal(5, house.CollectClips(Positions()).Count);
        Open(Monday + 4);
        Assert.Equal(10, Positions().Distinct().Count());
        house = Open(Monday + 35);
        var full = Positions();
        Assert.Equal(15, full.Distinct().Count());
        Assert.Equal(15, house.CollectClips(full).Count);
        Open(Monday + 7);
        Open(Monday + 35);
        Assert.Empty(Positions());
        Open(Monday + 37);
        Assert.Equal(5, Positions().Length);
    }

    [Fact]
    public async Task Confirmed_layout_is_consumed_once_and_invalid_edits_do_not_destroy_the_save()
    {
        var house = Open();
        Placement[] full = [new(0, 1, 1), new(21, 1, 2), new(13, 1, 3), new(32, 1, 4)];
        Assert.Empty(await house.CompletePuzzle(full));
        Assert.True(house.SaveLayout(full));
        var saved = sync.CustomStr[player.ToShiftedAttrKey(101, 3061)];
        Assert.False(house.SaveLayout([new(0, 1, 3)]));
        Assert.False(house.SaveLayout([new(0, 1, 1), new(11, 1, 1)]));
        Assert.False(house.SaveLayout([new(0, 9, 1), new(11, 9, 1)]));
        Assert.False(house.SaveLayout([new(0, 1, 5)]));
        Assert.False(house.SaveLayout([new(33, 1, 1)]));
        Assert.Equal(saved, sync.CustomStr[player.ToShiftedAttrKey(101, 3061)]);
        Assert.Empty(await house.CompletePuzzle([new(0, 1, 1)]));
        Assert.Equal(4u, Value(3031));
        Assert.Equal(120u, Assert.Single(await Open().CompletePuzzle(full.Reverse().ToArray()))[4]);
        Assert.Equal(120u, Value(7, 1));
        Assert.Equal(0u, Value(3031));
        Assert.Equal(2u, Value(1408, 7));
        Assert.Equal("[]", sync.CustomStr[player.ToShiftedAttrKey(101, 3061)]);
        Assert.Empty(await Open().CompletePuzzle(full));
        Assert.Equal(120u, Value(7, 1));
    }

    [Fact]
    public async Task Partial_coverage_rounds_up_excludes_holes_and_preserves_the_weekly_limit()
    {
        var house = Open();
        Assert.True(house.RedrawPuzzle());
        Assert.True(house.RedrawPuzzle());
        Assert.False(house.RedrawPuzzle());
        Assert.False(house.SaveLayout([new(0, 9, 1)]));
        Placement[] partial = [new(1, 1, 1)];
        for (var i = 0; i < 2; i++)
        {
            Assert.True(house.SaveLayout(partial));
            Assert.Equal(22u, Assert.Single(await house.CompletePuzzle(partial))[4]);
            Assert.Empty(await house.CompletePuzzle(partial));
        }
        Assert.Equal(0u, Value(1408, 7));
        Assert.Equal(0u, Value(3062));
        Assert.Equal(44u, Value(7, 1));
        Assert.False(Open(Monday + 6).SaveLayout(partial));
        Assert.True(Open(Monday + 7).SaveLayout(partial));
        Assert.Equal(1u, Value(3063));
        Assert.Equal(2u, Value(3031));
    }

    [Theory]
    [InlineData("ExchangeClip", "ExchangeClipSuccess")]
    [InlineData("GiveClipToFriend", "GiveClipSuccess")]
    [InlineData("GetClipsFromFriend", "GetClipSuccess")]
    [InlineData("SetWishClipId", "SetWishClipIdSuccess")]
    public void Piece_replies_dispatch_only_successful_actions_to_the_client(string action, string callback)
    {
        var success = JsonNode.Parse(HouseRequestScript.Reply(action, true));
        var failure = JsonNode.Parse(HouseRequestScript.Reply(action, false));
        Assert.Equal(callback, success!["FuncName"]!.GetValue<string>());
        Assert.Equal("CompleteAchievementRsp", failure!["FuncName"]!.GetValue<string>());
        Assert.False(failure["bSuccess"]!.GetValue<bool>());
    }

    [Fact]
    public void Friend_reply_survives_reopen_and_respects_capacity_expiration_and_duplicate_indices()
    {
        var friend = (uint)OfflineFriendVigor.Profile().Pid;
        var house = Open();
        Assert.True(house.SetWish(1));
        Assert.Equal(0u, Value(3167));
        RewardGrant.GetOrCreateAttr(player, 101, 3039).Val = 3;
        Assert.Equal((true, true, 0u), house.SendClip(friend, 9, Monday));
        var piece = Assert.Single(sync.Pieces);
        var index = (uint)piece.Index;
        Assert.Equal(1u, piece.Shape);
        Assert.False(piece.Deleted);
        Assert.Equal(piece, OfflineHouse.PendingPiece(player, Monday));
        Assert.Null(OfflineHouse.PendingPiece(player, Monday + 1));
        house = Open();
        Assert.Equal(0u, house.ReceiveClip([index + 1], Monday));
        RewardGrant.GetOrCreateAttr(player, 101, 3031).Val = 198;
        Assert.Equal(0u, house.ReceiveClip([index], Monday));
        RewardGrant.GetOrCreateAttr(player, 101, 3031).Val = 4;
        Assert.Equal(1u, house.ReceiveClip([index, index], Monday));
        Assert.True(sync.Pieces.Last().Deleted);
        Assert.Equal(4u + (1u << 15), Value(3031));
        Assert.Equal(0u, house.ReceiveClip([index], Monday));
        Assert.True(house.SendClip(friend, 9, Monday).Sent);
        Assert.Null(OfflineHouse.PendingPiece(player, Monday));
        Assert.Equal(1u, Value(3170));
    }

    [Fact]
    public void Local_reply_shares_the_weekly_immediate_bonus_limit()
    {
        var friend = (uint)OfflineFriendVigor.Profile().Pid;
        var house = Open();
        Assert.True(house.SetWish(1));
        RewardGrant.GetOrCreateAttr(player, 101, 3170).Val = 4;
        house = Open();
        Assert.Equal((true, true, 9u), house.SendClip(friend, 1, Monday));
        Assert.Equal((true, true, 0u), house.SendClip(friend, 9, Monday));
        Assert.Equal(5u, Value(3170));
        Assert.Empty(sync.Pieces);
    }

    [Fact]
    public void Gifting_protects_reserved_and_received_pieces_and_never_targets_a_real_player()
    {
        var friend = (uint)OfflineFriendVigor.Profile().Pid;
        var house = Open();
        Assert.False(house.SendClip((uint)player.Uid, 1).Sent);
        Assert.True(house.SetWish(9));
        Assert.False(house.SetWish(9));
        Assert.True(house.SaveLayout([new(0, 1, 1)]));
        for (var i = 0; i < 3; i++)
            Assert.Equal((true, true, 9u), house.SendClip(friend, 1));
        Assert.False(house.SendClip(friend, 1).Sent);
        Assert.Equal(1u, Value(3031));
        Assert.Equal(3000u, Value(7, 1));
        Assert.Equal(2u, Value(1409, 7));
        Assert.Equal(9u, house.ClaimSentClips(1));
        Assert.Equal(0u, house.ClaimSentClips(1));
        Assert.True(house.SendClip(friend, 9).Sent);
        Assert.False(house.SendClip(friend, 9).Sent);
        Assert.Equal(4u << 15, Value(3039));
        Assert.True(Open(Monday + 1).SetWish(9));
        Open(Monday + 7);
        Assert.Equal(0u, Value(3171));
        Assert.Equal(0u, Value(3172));
        Assert.Equal(10u, Value(3066));
    }
}
