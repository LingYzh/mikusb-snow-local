using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

internal sealed partial class Maze
{
    private const uint PeriodSlot = 522;
    private sealed class SeasonStore
    {
        public uint Default { get; set; }
        public Dictionary<uint, SeasonBoard> Stored { get; set; } = [];
    }
    private sealed class SeasonBoard
    {
        public Dictionary<uint, uint> Values { get; set; } = [];
        public Dictionary<uint, string> Texts { get; set; } = [];
        public Dictionary<uint, string> Runs { get; set; } = [];
    }

    // The daily limits, actual item/currency balances, unique reward flags,
    // permanent tech, collection, UAV and the normal run stay on the account.
    // Journey 2 and 3 reuse node/line numbers. Seasons 4–7 reuse score levels.
    private static bool Seasonal(uint sid) => sid is 1004 or 1006 or 1007 or 1008 or 1010
        or >= 2001 and <= 2311 or >= 2401 and <= 2410;
    private static readonly uint[] BoardStrings = [2, 3, 5, 6];
    private static readonly uint[] BoardRuns = [101, 103, 104];

    private JsonObject? ChoosePeriod(JsonObject request)
    {
        if (!request.ContainsKey("nOfflineSeason")) return null;
        if (request["nOfflineSeason"] is not JsonValue choice || !choice.TryGetValue<uint>(out var id))
            return Error(Invalid);
        var current = Get(1001);
        if (current == 0) current = Rows(Root + "server_10_season").Last().U("SeasonID");
        var store = OfflineState.ReadLedger<SeasonStore>(Player, PeriodSlot);
        if (id == 0) id = store.Default == 0 ? current : store.Default;
        if (Config("server_10_season", id, "SeasonID") == null ||
            Config("server_10_season", current, "SeasonID") == null) return Error(Invalid);

        if (id != current)
        {
            // Normal runs also use the season's drops and energy. Finish or
            // abandon that run before switching so the same run cannot pay twice.
            if (Get(8) != 0) return new JsonObject { ["bFinishNormal"] = true };
            var prior = new SeasonBoard();
            foreach (var attr in Player.Data.Attrs)
                if (attr.Gid == 124 && Seasonal(attr.Sid) && attr.Val != 0) prior.Values.Add(attr.Sid, attr.Val);
            foreach (var row in Player.Data.StrAttrs)
            {
                if (row.Gid == 56 && BoardStrings.Contains(row.Sid)) prior.Texts.Add(row.Sid, row.Val);
                if (row.Gid == OfflineState.ServerGroup && BoardRuns.Contains(row.Sid)) prior.Runs.Add(row.Sid, row.Val);
            }
            var next = store.Stored.GetValueOrDefault(id) ?? new SeasonBoard();
            if (next.Values.Keys.Any(k => !Seasonal(k)) || next.Texts.Keys.Except(BoardStrings).Any() ||
                next.Runs.Keys.Except(BoardRuns).Any()) return Error(Invalid);
            if (store.Default == 0) store.Default = current;
            store.Stored[current] = prior;
            store.Stored.Remove(id);
            IndexGroup();
            foreach (var key in prior.Values.Keys.Union(next.Values.Keys))
                Put(key, next.Values.GetValueOrDefault(key));
            foreach (var key in BoardStrings)
                if (prior.Texts.ContainsKey(key) || next.Texts.ContainsKey(key))
                    SaveString(key, next.Texts.GetValueOrDefault(key) ?? (key == 2 ? "{}" : "[]"));
            foreach (var key in BoardRuns)
            {
                if (next.Runs.TryGetValue(key, out var value)) Player.SetStrAttr(OfflineState.ServerGroup, key, value);
                else OfflineState.Clear(Player, key);
            }
            Put(1001, id);
            OfflineState.Write(Player, PeriodSlot, store);
        }

        // Explicit retries must also restore the UI after a lost acknowledgement.
        foreach (var attr in Player.Data.Attrs)
            if (attr.Gid == 124 && (attr.Sid == 1001 || Seasonal(attr.Sid)))
                RewardGrant.SyncAttr(Player, Sync, attr);
        foreach (var row in Player.Data.StrAttrs)
            if (row.Gid == 56 && BoardStrings.Contains(row.Sid))
                Sync.CustomStr[Player.ToShiftedAttrKey(56, row.Sid)] = row.Val;
        return null;
    }
}
