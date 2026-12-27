namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

[CallGSApi("Rogue3DScoreModel_EnterScoreLevel")]
[CallGSApi("Rogue3DScoreModel_EnterBuffLevel")]
[CallGSApi("Rogue3DScoreModel_ScoreLevelSettlement", Settlement = true)]
[CallGSApi("Rogue3DScoreModel_BuffLevelSettlement", Settlement = true)]
[CallGSApi("Rogue3DScoreModel_LevelScoreAward")]
[CallGSApi("Rogue3DScoreModel_BuyBuff")]
[CallGSApi("Rogue3DScoreModel_SaveBuffPlan")]
[CallGSApi("Rogue3DUav_Equip")]
[CallGSApi("Rogue3DUav_ChangeCore")]
[CallGSApi("Rogue3DUav_Merge")]
internal sealed class Rogue3D_Score : Rogue3DActionHandler;
