using System.Text.Json;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("GuideLogic_WriteGuideLog")]
public sealed class GuideLogic_WriteGuideLog : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        CallGSRouter.SendScript(connection, "GuideLogic_WriteGuideLog", Acknowledge(param));

    // Guide.lua immediately resends the head of its queue until the exact string or "error" comes back.
    internal static string Acknowledge(string param) =>
        ScriptRequest.Text(ScriptRequest.Parse(param)?["logstr"]) is { } logstr
            ? JsonSerializer.Serialize(new { logstr })
            : """{"error":true}""";
}
