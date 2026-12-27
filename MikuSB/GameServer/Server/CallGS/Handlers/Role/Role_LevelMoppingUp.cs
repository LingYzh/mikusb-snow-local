using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Server.CallGS.Handlers.Chapter;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Role;

[CallGSApi("Role_LevelMoppingUp")]
public sealed class Role_LevelMoppingUp : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "Role_LevelMoppingUp";
        if (StageSweep.Parse(param, daily: false) is not { } request ||
            !GameData.RoleLevelData.TryGetValue(request.LevelId, out var level) || !OfflineRoleStory.IsReplay(level))
        {
            await CallGSRouter.SendScript(connection, api, """{"sErr":"error.BadParam"}""");
            return;
        }

        // Role levels are opened on login. The configured replay stage can be swept immediately.
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var error = OfflineRoleStory.ConsumeReplay(player, sync, level, request.Multiple);
        if (error != null)
        {
            await CallGSRouter.SendScript(connection, api, JsonSerializer.Serialize(new { sErr = error }), sync);
            return;
        }

        var (awards, _) = await StageSettlement.GrantMoppingUpAsync(player,
            new JsonObject { ["nID"] = request.LevelId }, request.Multiple, sync);
        await CallGSRouter.SendScript(connection, api, JsonSerializer.Serialize(new
        {
            nLevelID = request.LevelId,
            nMultiple = request.Multiple,
            tbAward = awards
        }), sync);
    }
}

[CallGSApi("Role_LevelFail")]
public sealed class Role_LevelFail : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        StageAttempt.Fail(connection.Player!, ScriptRequest.ParseNode(param), "Role_LevelFail");
        return CallGSRouter.SendScript(connection, "Role_LevelFail", "{}");
    }
}
