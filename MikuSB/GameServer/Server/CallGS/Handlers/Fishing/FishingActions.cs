using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.DarkZone;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using static MikuSB.GameServer.Server.CallGS.Handlers.VirCapture.VirCaptureStateHelper;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Fishing;

[CallGSApi("FishingServer_BeginFishing")]
[CallGSApi("FishingServer_EndFishing")]
[CallGSApi("FishingServer_GetCollectAward")]
[CallGSApi("FishingServer_GetLevelAward")]
[CallGSApi("FishingServer_ReadFishRecord")]
internal sealed class FishingActions : FestivalAction
{
    private const string Root = "dlc/fishing/";
    private const uint Slot = 301;
    private sealed record RecentCast(Connection? Connection, uint Id, uint Fish, long Finished);
    private static readonly ConditionalWeakTable<PlayerInstance, RecentCast> Recent = new();
    private sealed class Cast
    {
        public uint Id { get; set; }
        public uint Node { get; set; }
        public uint Bait { get; set; }
        public uint Fish { get; set; }
        public DarkZoneActions.FishingTrip? Trip { get; set; }
        public JsonObject? Result { get; set; }
        public HashSet<uint>? Attributes { get; set; }
        public uint[]? Items { get; set; }
    }

    internal override async Task<JsonNode> Apply(FestivalPlayer p, string api, JsonObject req, JsonArray? list)
    {
        switch (api)
        {
            case "FishingServer_BeginFishing": return Begin(p, req);
            case "FishingServer_EndFishing": return await End(p, req);
            case "FishingServer_ReadFishRecord":
                var fish = req.U("nFishID");
                if (Row(Root + "fish", fish) == null || p.Get(32, 20001 + fish * 10) == 0) return Error("sError");
                p.Set(32, 20004 + fish * 10, 0);
                p.Set(32, 20005 + fish * 10, 0);
                if (Recent.TryGetValue(p.Player, out var recent) && recent.Fish == fish) Recent.Remove(p.Player);
                return new JsonObject();
            default: return await Claim(p, req, api == "FishingServer_GetLevelAward");
        }
    }

    internal static uint Level(FestivalPlayer p)
    {
        var exp = p.Get(32, 1);
        uint level = 1;
        foreach (var row in Rows(Root + "fishinglevel"))
        {
            level = row.U("Level");
            if (exp < row.U("UpperExp")) break;
            exp -= row.U("UpperExp");
        }
        return level;
    }

    private static JsonObject Begin(FestivalPlayer p, JsonObject req)
    {
        var node = req.U("nNodeID");
        var bait = req.U("nSelectBait");
        var cfg = Row(Root + "fishingnode", node);
        if (cfg == null || bait is 0 or > 65535 || cfg.U("FishingLevel") > Level(p) ||
            cfg["Bait"].At(0) is not (> 0 and var cost) || p.Get(1, bait * 2 + 1) < cost ||
            cfg.U("Times") is > 0 and var limit && p.Get(32, 10001 + node * 10) >= limit) return Error("sError");
        uint fish = 0;
        var total = 0;
        var map = Row("dlc/vircapture/captureregion", cfg.U("mapID"), "MapId").U("Id");
        var daylight = 1u;
        if (map != 0)
            for (var slot = MapDataStart; slot < MapDataEnd; slot += MaxMapDataLen)
                if (p.Get(GroupId, slot + OffMapId) == map)
                {
                    if (p.Get(GroupId, slot + OffDayNight) == 2) daylight = 2;
                    break;
                }
        foreach (var entry in cfg["FishWeight"].Arrays())
        {
            var candidate = Row(Root + "fish", entry.At(0));
            if (candidate == null || candidate.U("RefreshTime") is > 0 and var refresh && refresh != daylight ||
                !candidate["Bait"].Arrays().Any(b => b.At(0) == bait)) continue;
            var weight = (int)entry.At(1);
            if (weight > 0 && Random.Shared.Next(total += weight) < weight) fish = entry.At(0);
        }
        if (fish == 0) return Error("sError");
        // The client can abandon a cast locally. Charge the configured bait only for a landed fish.
        var previous = OfflineState.Read<Cast>(p.Player, Slot).Id;
        var id = previous is 0 or >= int.MaxValue ? NewSeed() : previous + 1;
        var trip = DarkZoneActions.OutsideTrip(p.Player, cfg.U("mapID"));
        Recent.Remove(p.Player);
        OfflineState.Write(p.Player, Slot, new Cast { Id = id, Node = node, Bait = bait, Fish = fish, Trip = trip });
        return new JsonObject { ["nfishid"] = fish, ["nCastId"] = id };
    }

    private static async Task<JsonObject> End(FestivalPlayer p, JsonObject req)
    {
        var cast = OfflineState.Read<Cast>(p.Player, Slot);
        var tagged = req.ContainsKey("nCastId");
        if (req["nState"] is not JsonValue state || !state.TryGetValue<uint>(out var success) || success > 1 ||
            tagged && (req["nCastId"] is not JsonValue token || !token.TryGetValue<uint>(out var id) ||
                id == 0 || id != cast.Id)) return Error("sError");
        if (cast.Result != null)
        {
            // The original client only sends nState. Limit bare retries to the same connection
            // before acknowledgement or a new cast. Tagged retries survive a saved-game reload.
            if (success != 1 || !tagged && (req.Count != 1 || !Recent.TryGetValue(p.Player, out var last) ||
                last.Connection != p.Player.Connection || last.Id != cast.Id || Environment.TickCount64 - last.Finished > 30000))
                return Error("sError");
            if (cast.Attributes is { } changed)
                p.Resend((g, s) => changed.Contains(p.Player.ToShiftedAttrKey(g, s)) && changed.Contains(p.Player.ToPackedAttrKey(g, s)));
            foreach (var item in cast.Items ?? [])
                if (p.Player.InventoryManager.InventoryData.Items.TryGetValue(item, out var current)) p.Sync.Items.Add(current.ToProto());
            return cast.Result;
        }
        var cfg = Row(Root + "fishingnode", cast.Node);
        var fish = Row(Root + "fish", cast.Fish);
        if (cfg == null || fish == null) return Error("sError");
        OfflineState.Clear(p.Player, Slot);
        if (success == 0) return new JsonObject();
        var bait = fish["Bait"].Arrays().FirstOrDefault(row => row.At(0) == cast.Bait);
        var meat = fish["ConvertFishMeat"]?["1"].Awards() ?? [];
        if (bait == null || meat.Length == 0) return Error("sError");
        if (!RewardGrant.TryConsumeCash(p.Player, p.Sync, cast.Bait, cfg["Bait"].At(0))) return Error("sError");
        var sid = 20000 + 10 * cast.Fish;
        p.Inc(32, 10001 + 10 * cast.Node);
        p.Inc(32, sid + 1);
        MikuSB.GameServer.Game.Exploration.ExplorationLogin.OnFishing(p.Player, p.Sync, cfg.U("mapID"));
        if (cast.Trip != null) DarkZoneActions.LandOutside(p.Player, p.Sync, cfg.U("mapID"), cast.Trip);
        var caught = p.Get(32, sid + 1);
        uint Measure(string field, int precision, uint record, uint flag)
        {
            var exact = fish["ExactValue"].At(precision);
            if (exact == 0) exact = precision == 0 ? 100u : 10u;
            var range = fish[field].Arrays().LastOrDefault(row => row.At(0) <= caught);
            // Bait entries are [cash ID, length factor, weight factor]. Keep fractional
            // coefficients until the final conversion to the client's integer units.
            var factor = bait.Count > precision + 1 && bait[precision + 1] is JsonValue v &&
                v.TryGetValue<decimal>(out var multiplier) && multiplier > 0 ? multiplier : 1m;
            long Bound(int i) => (long)(range.At(i) * factor * exact);
            var value = (uint)Random.Shared.NextInt64(Bound(1), Bound(2) + 1);
            var best = p.Get(32, sid + record);
            p.Set(32, sid + flag, value > best ? 1u : 0u);
            if (value > best) p.Set(32, sid + record, value);
            return value;
        }
        var length = Measure("Length", 0, 2, 5);
        var weight = Measure("Weight", 1, 3, 4);
        // FishFinish unpacks tbMeatInfo[2][1] itself and displays tbDrops separately.
        // The current fish table has no Exp entries and the active period has LimitExp = 0.
        var meatInfo = new JsonArray(1, await p.Give(meat));
        var drops = await p.Give(FestivalDrops.Items(cfg["Bait"].At(1)));
        cast.Result = new JsonObject { ["tbFishInfo"] = new JsonObject {
            ["nID"] = cast.Fish, ["nLength"] = length, ["nWeight"] = weight, ["nCaughtNum"] = caught,
            ["tbMeatInfo"] = meatInfo, ["tbDrops"] = drops } };
        cast.Attributes = [.. p.Sync.Custom.Keys];
        cast.Items = p.Sync.Items.Select(item => (uint)item.Id).Distinct().ToArray();
        OfflineState.Write(p.Player, Slot, cast);
        if (!tagged && req.Count == 1)
            Recent.AddOrUpdate(p.Player, new RecentCast(p.Player.Connection, cast.Id, cast.Fish, Environment.TickCount64));
        return cast.Result;
    }

    private static async Task<JsonObject> Claim(FestivalPlayer p, JsonObject req, bool byLevel)
    {
        var flags = p.Values(32);
        var ids = byLevel ? [req.U("nLevel")] : req["tbIdList"].Ids();
        if (ids.Length is 0 or > 299 || !byLevel && (req.U("nId") != p.Get(32, 3) || Row(Root + "activities", req.U("nId")) == null))
            return Error("sError");
        var points = byLevel ? Level(p) : Rows(Root + "fish").Sum(f =>
            (long)Math.Min(f.U("rikiMaxStar"), flags.GetValueOrDefault(20001 + 10 * f.U("ID"))));
        var items = new List<uint[]>();
        foreach (var id in ids.Distinct())
        {
            if (id is 0 or >= 300) continue;
            var row = byLevel ? Row(Root + "fishinglevel", id, "Level") : Row(Root + "rikiawardlist", id, "Id");
            var sid = (byLevel ? 10u : 20u) + id / 30;
            var mask = 1u << (int)(id % 30);
            if (row == null || points < row.U(byLevel ? "Level" : "Point") || (flags.GetValueOrDefault(sid) & mask) != 0 ||
                row[byLevel ? "Award" : "Rewards"].Awards() is not { Length: > 0 } rewards) continue;
            items.AddRange(rewards);
            flags[sid] = flags.GetValueOrDefault(sid) | mask;
            p.Set(32, sid, flags[sid]);
        }
        return new JsonObject { ["tbRewards"] = await p.Give(items) };
    }
}
