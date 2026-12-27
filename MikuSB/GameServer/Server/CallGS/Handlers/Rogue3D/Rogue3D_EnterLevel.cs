namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

[CallGSApi("Rogue3D_EnterLevel")]
[CallGSApi("Rogue3D_LevelReset")]
[CallGSApi("Rogue3D_LevelSettlement", Settlement = true)]
internal sealed class Rogue3D_EnterLevel : Rogue3DActionHandler;
