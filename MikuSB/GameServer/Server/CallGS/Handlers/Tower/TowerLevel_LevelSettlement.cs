using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using MikuSB.Util;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("TowerLevel_LevelSettlement")]
public class TowerLevel_LevelSettlement : ICallGSHandler
{
    private static readonly Logger Logger = new("Tower");
    private const int FinalArea = 3;

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var (response, sync) = HandleSettlement(connection.Player!, JsonNode.Parse(param));
        await CallGSRouter.SendScript(connection, "TowerLevel_LevelSettlement", response.ToJsonString(), sync);
    }

    public static (JsonNode Response, NtfSyncPlayer Sync) HandleSettlement(PlayerInstance player, JsonNode? tbParam)
    {
        TowerLevelSettlementParam? req;
        try
        {
            req = tbParam?.Deserialize<TowerLevelSettlementParam>();
        }
        catch (JsonException)
        {
            req = null;
        }
        var status = req == null ? TowerProgress.AttemptStatus.Invalid :
            TowerProgress.CheckAttempt(player, req.TowerId, req.LevelId, req.Seed);
        if (req == null || req.StarMask is < 0 or > 7 || status == TowerProgress.AttemptStatus.Invalid)
        {
            Logger.Warn("Invalid tower settlement level or stars.");
            return (new JsonObject { ["sErr"] = "error.BadParam" }, new NtfSyncPlayer());
        }

        if (status == TowerProgress.AttemptStatus.Finished)
            return (new JsonObject(), new NtfSyncPlayer());
        var cycle = TowerProgress.CurrentCycle;
        var towerType = TowerProgress.Section(cycle, (uint)req.TowerId);
        if (towerType == 0)
            return (new JsonObject { ["sErr"] = "error.BadParam" }, new NtfSyncPlayer());

        var sync = new NtfSyncPlayer();
        var levelStateSid = TowerProgress.LevelStateBase + (uint)req.TowerId;
        var levelState = RewardGrant.GetOrCreateAttr(player, TowerProgress.Group, levelStateSid);
        var previousStars = levelState.Val;
        levelState.Val = TowerProgress.MergeStars(levelState.Val, FinalArea, req.StarMask);
        RewardGrant.SyncAttr(player, sync, levelState);
        OfflineActivityQuests.RecordPurgeProgress(player, sync, (uint)towerType, previousStars, levelState.Val, true);
        OfflineActivityQuests.RecordEvent(player, sync, 14, (uint)req.LevelId, 1);

        TowerProgress.ClearCheckpoint(player, sync, towerType, (uint)req.TowerId);
        TowerProgress.Finish(player);

        var passAttr = RewardGrant.GetOrCreateAttr(player, TowerProgress.PassGroup, (uint)req.LevelId);
        passAttr.Val = passAttr.Val == uint.MaxValue ? uint.MaxValue : passAttr.Val + 1;
        RewardGrant.SyncAttr(player, sync, passAttr);
        var floor = 0u;
        foreach (var rooms in cycle!.GetLevelGroups(1).Concat(cycle.GetLevelGroups(2)))
        {
            floor++;
            if (!rooms.Contains((uint)req.TowerId))
                continue;
            if (rooms.All(room => GameData.ClimbTowerLevelOrderData.TryGetValue(room, out var order) &&
                    player.Data.Attrs.Any(a => a.Gid == TowerProgress.PassGroup && a.Sid == order.LevelID && a.Val > 0)))
                OfflineAchievements.Record(player, sync, 130, floor, 1);
            break;
        }
        if (towerType == 2)
            TowerProgress.UpdateHistory(player, sync, cycle!);

        Logger.Info(
            $"Tower settlement saved. uid={player.Uid} towerId={req.TowerId} levelId={req.LevelId} starMask={req.StarMask} " +
            $"towerStateSid={levelStateSid} towerStateVal={levelState.Val} passVal={passAttr.Val}");

        DatabaseHelper.SaveDatabaseType(player.Data);
        return (new JsonObject(), sync);
    }
}

internal sealed class TowerLevelSettlementParam
{
    [JsonPropertyName("nID")]
    public int LevelId { get; set; }

    [JsonPropertyName("nTowerID")]
    public int TowerId { get; set; }

    [JsonPropertyName("nStar")]
    public int StarMask { get; set; }

    [JsonPropertyName("nSeed")]
    public int? Seed { get; set; }
}
