namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

[CallGSApi("Rogue3D_EnterSeasonLevel")]
[CallGSApi("Rogue3D_SeasonLevelReset")]
[CallGSApi("Rogue3D_SeasonLevelSettlement", Settlement = true)]
internal sealed class Rogue3D_EnterSeasonLevel : Rogue3DActionHandler;
