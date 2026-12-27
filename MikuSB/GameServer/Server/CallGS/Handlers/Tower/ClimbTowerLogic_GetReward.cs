using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("ClimbTowerLogic_GetReward")]
public class ClimbTowerLogic_GetReward : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        Respond(connection, param, quick: false);

    internal static async Task Respond(Connection connection, string param, bool quick)
    {
        const string reply = "ClimbTowerLogic_GetReward";
        var player = connection.Player!;
        var req = JsonSerializer.Deserialize<ClimbTowerGetRewardParam>(param);
        var cycle = TowerProgress.CurrentCycle;
        var sync = new NtfSyncPlayer();
        var awards = req != null && cycle != null ? Claim(player, sync, cycle, req, quick) : null;
        if (awards == null)
        {
            await CallGSRouter.SendScript(connection, reply, """{"sErr":"error.BadParam"}""");
            return;
        }
        if (awards.Count != 0)
        {
            await RewardGrant.GrantManyAsync(player, sync, awards);
            RewardGrant.Save(player);
        }
        var data = new JsonObject { ["tbRewards"] = RewardGrant.ToAwardArray(awards) };
        await CallGSRouter.SendScript(connection, reply, data.ToJsonString(), sync);
    }

    internal static List<IReadOnlyList<uint>>? Claim(PlayerInstance player, NtfSyncPlayer sync,
        ClimbTowerTimeExcel cycle, ClimbTowerGetRewardParam request, bool quick)
    {
        if (request.Type is not (null or 1 or 2) ||
            (quick ? request.Group is not (1 or 2) : request.Group is < 0 or > 3))
            return null;

        var basic = cycle.GetLevelGroups(1);
        var advanced = cycle.GetLevelGroups(2);
        var first = request.Type == 2 ? basic.Count + 1 : 1;
        var last = request.Type == 1 ? basic.Count : basic.Count + advanced.Count;
        if (!quick)
        {
            if (request.Layer < 1 || request.Layer > last - first + 1)
                return null;
            first = last = first + request.Layer - 1;
        }

        // Index the small subset used by the tower once, even for a full batch.
        var state = player.Data.Attrs.Where(a => a.Gid == TowerProgress.Group).ToDictionary(a => a.Sid);
        uint Read(uint sid) => state.GetValueOrDefault(sid)?.Val ?? 0;
        var passed = player.Data.Attrs.Where(a => a.Gid == TowerProgress.PassGroup && a.Val != 0)
            .Select(a => a.Sid).ToHashSet();
        var awards = new List<IReadOnlyList<uint>>();
        for (var layer = first; layer <= last; layer++)
        {
            var isBasic = layer <= basic.Count;
            var rooms = isBasic ? basic[layer - 1] : advanced[layer - basic.Count - 1];
            var difficulty = isBasic ? 1 : (int)Read(4);
            if (rooms.Count == 0 || !GameData.ClimbTowerAwardData.TryGetValue((uint)layer, out var row) ||
                !row.TryGetValue(difficulty, out var cfg))
            {
                if (!quick) return null;
                continue;
            }

            var sid = TowerProgress.RewardBase + (uint)layer;
            var flags = Read(sid);
            var stars = rooms.Sum(id => BitOperations.PopCount(Read(TowerProgress.LevelStateBase + id) & 0x1ff));
            for (var group = 0; group <= 3; group++)
            {
                if (quick ? request.Group != (group == 0 ? 1 : 2) : request.Group.HasValue && request.Group != group)
                    continue;
                var shift = group * 4;
                if (((flags >> shift) & 15) != 0)
                    continue;
                if (group == 0)
                {
                    if (rooms.Any(id => !GameData.ClimbTowerLevelOrderData.TryGetValue(id, out var room) ||
                                        !passed.Contains(room.LevelID)))
                        continue;
                }
                else if (cfg.GetStarCount(group) <= 0 || cfg.GetStarCount(group) > stars)
                    continue;

                var rewards = cfg.GetRewards(group);
                if (rewards.Count == 0 || rewards.Any(item => item.Count != 5))
                    continue;
                awards.AddRange(rewards);
                flags |= 1u << shift;
            }
            if (flags == Read(sid))
                continue;
            var attr = state.GetValueOrDefault(sid) ?? RewardGrant.GetOrCreateAttr(player, TowerProgress.Group, sid);
            attr.Val = flags;
            RewardGrant.SyncAttr(player, sync, attr);
        }
        return awards;
    }
}

[CallGSApi("ClimbTowerLogic_OneClicReward")]
public sealed class ClimbTowerLogic_OneClicReward : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        ClimbTowerLogic_GetReward.Respond(connection, param, quick: true);
}

internal sealed class ClimbTowerGetRewardParam
{
    [JsonPropertyName("nType")]
    public int? Type { get; set; }

    [JsonPropertyName("nLayer")]
    public int Layer { get; set; }

    [JsonPropertyName("nGroup")]
    public int? Group { get; set; }
}
