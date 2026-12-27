using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Server.CallGS.Handlers.Preview.PresentationScene;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Preview;

[CallGSApi("RandomShowGirl_SetMainBg")]
public class RandomShowGirl_SetMainBg : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = ScriptRequest.Parse(param);
        var player = connection.Player!;
        if (request?["b3D"] is not JsonValue mode || !mode.TryGetValue<bool>(out var is3D) ||
            request["tbId"] is not (JsonArray or JsonObject { Count: 0 })) return Reject();

        // Empty Lua tables can arrive as {}. 2D selections are Riki.Extension8 numbers, not CG IDs.
        var ids = Numbers(request["tbId"]);
        if (ids.Length > (is3D ? 100 : 1001) || ids.Contains(0u)) return Reject();
        var selected = ids.Distinct().ToArray();
        if (is3D)
        {
            if (selected.Any(id => !Available(player, id))) return Reject();
        }
        else
        {
            var cg = Rows("riki/Riki").Where(row => Value(row, "Type") == 10)
                .Select(row => Value(row, "Extension8")).ToHashSet();
            if (selected.Any(id => !cg.Contains(id))) return Reject();
        }
        var start = is3D ? 401u : 1000u;
        var updates = selected.Select((id, i) => (RandomGroup, start + (uint)i, id))
            .Append((RandomGroup, Mode, is3D ? 0u : 1u)).ToArray();
        var sync = new NtfSyncPlayer();
        return Save(player, sync, true, updates)
            ? connection.SendPacket(CmdIds.NtfSyncAttr, sync) : Reject();

        Task Reject()
        {
            // Only the updated Lua registers this error callback. Original senders do not wait.
            var revision = Value(request, "nLocalRequest");
            if (revision == 0) return Task.CompletedTask;
            var oldMode = player.Data.Attrs.FirstOrDefault(a => a.Gid == RandomGroup && a.Sid == Mode)?.Val ?? 0;
            return CallGSRouter.SendScript(connection, nameof(RandomShowGirl_SetMainBg),
                JsonSerializer.Serialize(new { nLocalRequest = revision, nMode = oldMode, sErr = "error.BadParam" }));
        }
    }
}
