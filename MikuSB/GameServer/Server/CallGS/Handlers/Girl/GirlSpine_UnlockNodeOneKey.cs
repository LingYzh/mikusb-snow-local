namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlSpine_UnlockNodeOneKey")]
internal sealed class GirlSpine_UnlockNodeOneKey : GirlSpine_ChildUnLock
{
    internal override string ResponseApi(string api) => "GirlSpine_ChildUnLock";
}
