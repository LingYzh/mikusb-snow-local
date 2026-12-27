namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

// Client notifies the server of its language setting. No response required.
// param: {nType, sLan, sEx}

[CallGSApi("LanguageChange")]
internal sealed class LanguageChange : LocalDiagnostics;
