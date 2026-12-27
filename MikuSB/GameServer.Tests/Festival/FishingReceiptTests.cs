using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server;
using Xunit;

namespace MikuSB.GameServer.Tests.Festival;

public sealed partial class FestivalContracts
{
    private sealed class FishingConnection() : Connection(null!, null!)
    {
        public override void Start() { }
    }

    [Fact]
    public async Task Fishing_retry_restores_the_lost_reply_for_this_connection_and_current_balances_only()
    {
        const string begin = "FishingServer_BeginFishing", end = "FishingServer_EndFishing";
        var cast = new { nNodeID = 140, nSelectBait = 46 };
        p.Set(1, 93, 3);
        p.Player.Connection = new FishingConnection { Player = p.Player };
        var id = (await Send(begin, cast)).U("nCastId");
        Assert.NotEqual(0u, id);
        var request = JsonNode.Parse("""{"nState":1}""");
        var first = await Handlers[end].Execute(p.Player, end, request);
        Assert.Equal(31u, first.Payload["tbFishInfo"].U("nID"));
        Assert.NotNull((await Send(end, new { nState = 0 }))["sError"]);
        Assert.NotNull((await Send(end, new { nState = 1, nCastId = 0 }))["sError"]);
        Assert.NotNull((await Send(end, new { nState = 1, other = 1 }))["sError"]);
        Assert.NotNull((await Send(begin, new { nNodeID = 0, nSelectBait = 46 }))["sError"]);
        var retry = await Handlers[end].Execute(p.Player, end, request);
        Assert.True(JsonNode.DeepEquals(first.Payload, retry.Payload));
        Assert.Equal(first.Sync!.Custom, retry.Sync!.Custom);
        Assert.Equal(first.Sync.Items, retry.Sync.Items);
        Assert.Equal(2u, p.Get(1, 93));
        Assert.Equal(1u, p.Get(32, 11401));
        Assert.Equal(1u, p.Get(32, 20311));
        // A subsequent use of a bait cannot be undone by delivering a stale sync.
        p.Set(1, 93, 1);
        var current = await Handlers[end].Execute(p.Player, end, request);
        Assert.Equal(1u, current.Sync!.Custom[p.Player.ToShiftedAttrKey(1, 93)]);
        p.Player.Connection = new FishingConnection { Player = p.Player };
        Assert.NotNull((await Send(end, new { nState = 1 }))["sError"]);
        Assert.True(JsonNode.DeepEquals(first.Payload, await Send(end, new { nState = 1, nCastId = id })));
        Assert.Equal(1u, p.Get(1, 93));
    }

    [Fact]
    public async Task Fishing_cast_tokens_isolate_reconnects_cancellations_and_the_next_cast()
    {
        const string begin = "FishingServer_BeginFishing", end = "FishingServer_EndFishing";
        var cast = new { nNodeID = 140, nSelectBait = 46 };
        p.Set(1, 93, 4);
        var id = (await Send(begin, cast)).U("nCastId");
        var request = new { nState = 1, nCastId = id };
        var first = await Send(end, request);
        Assert.Equal(1u, first["tbFishInfo"].U("nCaughtNum"));
        Assert.NotNull((await Send(end, new { nState = 1 }))["sError"]);
        var saved = NewPlayer(p);
        Assert.True(JsonNode.DeepEquals(first, await SendAs(saved, end, request)));
        Assert.Equal(3u, saved.Get(1, 93));
        Assert.Equal(1u, saved.Get(32, 20311));
        Assert.NotNull((await SendAs(NewPlayer(), end, request))["sError"]);
        var next = (await Send(begin, cast)).U("nCastId");
        Assert.NotEqual(id, next);
        Assert.NotNull((await Send(end, request))["sError"]);
        Assert.NotNull((await Send(end, request with { nState = 0 }))["sError"]);
        Assert.NotNull((await Send(end, new { nState = 1, nCastId = (uint?)null }))["sError"]);
        Assert.Equal(3u, p.Get(1, 93));
        Assert.Equal(2u, (await Send(end, request with { nCastId = next }))["tbFishInfo"].U("nCaughtNum"));
        Assert.Equal(2u, p.Get(1, 93));
        var last = (await Send(begin, cast)).U("nCastId");
        Assert.Empty((await Send(end, new { nCastId = last, nState = 0 })).AsObject());
        Assert.NotNull((await Send(end, request with { nCastId = last }))["sError"]);
        Assert.NotNull((await Send(end, request with { nCastId = next }))["sError"]);
        Assert.Equal(2u, p.Get(1, 93));
        Assert.Equal(2u, p.Get(32, 20311));
    }

    [Fact]
    public async Task Fishing_accepts_a_legacy_cast_without_a_token_once()
    {
        p.Set(1, 93, 2);
        OfflineState.Write(p.Player, 301, new { Node = 140, Bait = 46, Fish = 31 });
        var first = await Send("FishingServer_EndFishing", new { nState = 1 });
        Assert.Equal(1u, first["tbFishInfo"].U("nCaughtNum"));
        Assert.True(JsonNode.DeepEquals(first, await Send("FishingServer_EndFishing", new { nState = 1 })));
        Assert.Equal(1u, p.Get(1, 93));
    }
}
