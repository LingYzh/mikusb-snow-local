namespace MikuSB.GameServer.Game.Player;

public static class ProfileSettingResponsePolicy
{
    // Existing profile-setting callbacks consume a JSON null when the server
    // has no result object to return after syncing player state.
    public const string SuccessPayload = "null";
}
