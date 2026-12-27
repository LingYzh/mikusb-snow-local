using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

// Client syncs completed guide level data to the server. No response required.
// param: {tbData = [{nLevelID, passTime}, ...]}
[CallGSApi("Chapter_SyncGuideLevelPassData")]
public class Chapter_SyncGuideLevelPassData : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        if (ScriptRequest.Parse(param)?["tbData"] is not JsonArray rows)
            return;
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        foreach (var row in rows.OfType<JsonArray>())
        {
            if (row.Count != 2)
                continue;
            var level = ScriptRequest.UInt(row[0]);
            var count = ScriptRequest.UInt(row[1]);
            if (!GameData.PrologueLevels.Contains(level) || count is 0 or > int.MaxValue)
                continue;
            // The client uploads its local counts, including the full-unlock markers.
            // Only a real settlement can mark a first clear or issue a reward.
            var attr = RewardGrant.GetOrCreateAttr(player, 22, level);
            if (attr.Val >= count)
                continue;
            attr.Val = count;
            RewardGrant.SyncAttr(player, sync, attr);
        }
        if (sync.Custom.Count == 0)
            return;
        DatabaseHelper.SaveDatabaseType(player.Data);
        await player.SendPacket(CmdIds.NtfSyncAttr, sync);
    }
}
