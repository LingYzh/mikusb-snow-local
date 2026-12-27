using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.Database.Lineup;
using MikuSB.GameServer.Server.Packet.Send.Lineup;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Lineup;

[CallGSApi("Lineup_Update")]
public class Lineup_Update : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        Save(connection, new JsonArray(ScriptRequest.Parse(param)));

    // Formation.lua defines indices through CLIMB_TOWER_INDEX (30). Zero is an empty or trial member.
    internal static async Task Save(Connection connection, JsonArray? rows)
    {
        const int maxIndex = 30;
        var player = connection.Player!;
        var data = player.LineupManager.LineupData;
        var updates = new Dictionary<int, LineupDataInfo>();
        if (rows is not { Count: > 0 and <= maxIndex })
        {
            await Reject();
            return;
        }
        foreach (var entry in rows)
        {
            var index = entry is JsonObject item ? (int)ScriptRequest.UInt(item["index"]) : 0;
            if (entry is not JsonObject row || index is < 1 or > maxIndex || updates.ContainsKey(index) ||
                row["name"] != null && ScriptRequest.Text(row["name"]) == null)
            {
                await Reject();
                return;
            }
            var members = new uint[3];
            for (int i = 0; i < members.Length; i++)
            {
                if (row[$"member{i + 1}"] is not JsonValue value || !value.TryGetValue(out members[i]) ||
                    members[i] != 0 && (Array.IndexOf(members, members[i]) != i ||
                        PresentationChange.Card(player, members[i]) == null))
                {
                    await Reject();
                    return;
                }
            }
            updates[index] = new LineupDataInfo
            {
                Index = (uint)index,
                Name = ScriptRequest.Text(row["name"]) ?? data.LineupInfo.GetValueOrDefault(index)?.Name ?? index.ToString(),
                Member1 = members[0], Member2 = members[1], Member3 = members[2]
            };
        }

        var original = data.LineupInfo;
        data.LineupInfo = new(original);
        foreach (var (index, lineup) in updates) data.LineupInfo[index] = lineup;
        if (!DatabaseHelper.TrySaveDatabaseType(data))
        {
            data.LineupInfo = original;
            await Reject();
            return;
        }
        foreach (var lineup in updates.Values) await player.SendPacket(new PacketNtfSyncLineup(lineup));
        await CallGSRouter.SendScript(connection, "UpdateLineup", "{}");

        Task Reject() => CallGSRouter.SendScript(connection, "UpdateLineup", """{"sErr":"error.BadParam"}""");
    }
}
