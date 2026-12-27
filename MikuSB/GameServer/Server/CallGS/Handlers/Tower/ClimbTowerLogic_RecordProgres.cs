using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("ClimbTowerLogic_RecordProgres")]
public class ClimbTowerLogic_RecordProgres : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var req = JsonSerializer.Deserialize<ClimbTowerRecordProgressParam>(param);
        if (req == null || req.LevelId <= 0 || req.Area is < 1 or > 2 || req.StarMask is < 0 or > 7)
        {
            await CallGSRouter.SendScript(connection, "ClimbTowerLogic_RecordProgres", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var towerType = TowerProgress.Section(TowerProgress.CurrentCycle, (uint)req.LevelId);
        var order = (uint)req.LevelId;
        var checkpoint = player.Data.Attrs.FirstOrDefault(a => a.Gid == TowerProgress.Group &&
            a.Sid == TowerProgress.CheckpointSid(towerType))?.Val ?? 0;
        if (towerType == 0 || !TowerProgress.Playing(player, order) ||
            req.Seed.HasValue && !TowerProgress.MatchesSeed(player, req.Seed.Value) ||
            (checkpoint & 0x00ff_ffff) == order && (checkpoint >> 24) > req.Area + 1)
        {
            await CallGSRouter.SendScript(connection, "ClimbTowerLogic_RecordProgres", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var sync = new NtfSyncPlayer();

        var levelStateSid = TowerProgress.LevelStateBase + (uint)req.LevelId;
        var levelState = RewardGrant.GetOrCreateAttr(player, TowerProgress.Group, levelStateSid);
        var previousStars = levelState.Val;
        levelState.Val = TowerProgress.MergeStars(levelState.Val, req.Area, req.StarMask);
        RewardGrant.SyncAttr(player, sync, levelState);
        OfflineActivityQuests.RecordPurgeProgress(player, sync, (uint)towerType, previousStars, levelState.Val, false);

        var progressSid = TowerProgress.CheckpointSid(towerType);
        var progressAttr = RewardGrant.GetOrCreateAttr(player, TowerProgress.Group, progressSid);
        progressAttr.Val = ((uint)(req.Area + 1) << 24) | (uint)req.LevelId;
        RewardGrant.SyncAttr(player, sync, progressAttr);

        if (req.RoleHP is { Count: > 0 } || req.TeamEnergy.HasValue)
        {
            SaveRoleState(player, sync, towerType, req.RoleHP ?? [], req.TeamEnergy.GetValueOrDefault());
        }

        DatabaseHelper.SaveDatabaseType(player.Data);
        await CallGSRouter.SendScript(connection, "ClimbTowerLogic_RecordProgres", "{}", sync);
    }

    private static void SaveRoleState(
        PlayerInstance player,
        NtfSyncPlayer sync,
        int towerType,
        List<List<int>> roleHp,
        int teamEnergy)
    {
        var slotStart = TowerProgress.FirstSlot(towerType);

        for (var i = 0; i < 3; i++)
        {
            var row = i < roleHp.Count ? roleHp[i] : null;
            var slot = slotStart + (uint)i;
            var templateAttr = RewardGrant.GetOrCreateAttr(player, TowerProgress.Group, slot * 10);
            var hpAttr = RewardGrant.GetOrCreateAttr(player, TowerProgress.Group, slot * 10 + 1);
            templateAttr.Val = row is { Count: >= 2 } ? (uint)Math.Max(0, row[0]) : 0;
            hpAttr.Val = row is { Count: >= 2 } ? (uint)Math.Max(0, row[1]) : 0;
            RewardGrant.SyncAttr(player, sync, templateAttr);
            RewardGrant.SyncAttr(player, sync, hpAttr);
        }

        var energyAttr = RewardGrant.GetOrCreateAttr(player, TowerProgress.Group, slotStart * 10 + 2);
        energyAttr.Val = (uint)Math.Max(0, teamEnergy);
        RewardGrant.SyncAttr(player, sync, energyAttr);
    }
}

internal sealed class ClimbTowerRecordProgressParam
{
    [JsonPropertyName("nID")]
    public int LevelId { get; set; }

    [JsonPropertyName("nArea")]
    public int Area { get; set; }

    [JsonPropertyName("nSeed")]
    public uint? Seed { get; set; }

    [JsonPropertyName("nStar")]
    public int StarMask { get; set; }

    [JsonPropertyName("tbRoleHP")]
    public List<List<int>> RoleHP { get; set; } = [];

    [JsonPropertyName("nTeamEnergy")]
    public int? TeamEnergy { get; set; }
}
