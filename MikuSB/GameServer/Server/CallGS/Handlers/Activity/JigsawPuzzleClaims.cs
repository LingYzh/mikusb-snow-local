using MikuSB.GameServer.Game.Activity;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

public abstract class JigsawPuzzleAction : ICallGSHandler
{
    protected abstract string Action { get; }

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = ActivityRequestParser.ReadRequest(param);
        var sync = new NtfSyncPlayer();
        var response = await OfflineJigsawPuzzle.Handle(connection.Player!, sync, Action, request);
        await CallGSRouter.SendScript(connection, $"JigsawPuzzle_{Action}", response.ToJsonString(), sync);
    }
}

[CallGSApi("JigsawPuzzle_GetGirl")]
public sealed class JigsawPuzzle_GetGirl : JigsawPuzzleAction
{
    protected override string Action => "GetGirl";
}

[CallGSApi("JigsawPuzzle_GetPiece")]
public sealed class JigsawPuzzle_GetPiece : JigsawPuzzleAction
{
    protected override string Action => "GetPiece";
}

[CallGSApi("JigsawPuzzle_PutPiece")]
public sealed class JigsawPuzzle_PutPiece : JigsawPuzzleAction
{
    protected override string Action => "PutPiece";
}

[CallGSApi("JigsawPuzzle_UseHelp")]
public sealed class JigsawPuzzle_UseHelp : JigsawPuzzleAction
{
    protected override string Action => "UseHelp";
}

[CallGSApi("JigsawPuzzle_SetActive")]
public sealed class JigsawPuzzle_SetActive : JigsawPuzzleAction
{
    protected override string Action => "SetActive";
}

[CallGSApi("JigsawPuzzle_GetReward")]
public sealed class JigsawPuzzle_GetReward : JigsawPuzzleAction
{
    protected override string Action => "GetReward";
}

[CallGSApi("JigsawPuzzle_EnterLog")]
public sealed class JigsawPuzzle_EnterLog : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        OfflineJigsawPuzzle.RecordEntry(connection.Player!, ActivityRequestParser.ReadRequest(param));
        return Task.CompletedTask;
    }
}
