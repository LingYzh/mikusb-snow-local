using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Reward;
using static MikuSB.GameServer.Game.Rogue.RogueData;
using MikuSB.GameServer.Game.Rogue;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

internal sealed partial class Maze
{
    private static readonly Lazy<Dictionary<string, JsonObject>> Cards = new(() =>
        Rows("item/templates/card").GroupBy(r => $"{r.U("Genre")}-{r.U("Detail")}-{r.U("Particular")}-{r.U("Level")}")
            .ToDictionary(g => g.Key, g => g.First()));

    // The client's manual uses the raw item/buff id in group 137, independently of score-mode flags.
    private void RecordCollection(JsonObject data)
    {
        var buffs = Field(data, "tbBuffs").List();
        var items = Field(data, "tbItems").List();
        if (buffs.Count + items.Count == 0) return;
        var collected = Player.Data.Attrs.Where(a => a.Gid == 137 && a.Val > 0).Select(a => a.Sid).ToHashSet();
        var newBuffs = new List<JsonObject>();
        void Discover(uint id)
        {
            var attr = RewardGrant.GetOrCreateAttr(Player, 137, id);
            attr.Val = 1;
            RewardGrant.SyncAttr(Player, Sync, attr);
        }
        foreach (var pair in items)
        {
            var id = SavedNumber(pair.At(0));
            if (Config("03_items", id, "Id").U("ManualType") == 2 && collected.Add(id)) Discover(id);
        }
        foreach (var pair in buffs)
        {
            var id = SavedNumber(pair.At(0));
            if (!collected.Add(id) || Config("server_09_buff", id, "Buffid") is not { } cfg || cfg.U("ManualType") != 1)
                continue;
            Discover(id);
            newBuffs.Add(cfg);
        }
        if (newBuffs.Count == 0) return;
        Progress(Activity, (type, p) => type switch
        {
            209 => (uint)newBuffs.Count,
            210 => (uint)newBuffs.Count(r => r["CardLimit"] is JsonArray { Count: > 0 }),
            211 when p.Length > 0 => (uint)newBuffs.Count(r => r.U("SuitType") == p[0]),
            _ => 0
        });
    }
}
