using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_SetBitthdayShow")]
internal sealed class BirthdayVisibility : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "PlayerSetting_SetBitthdayShow";
        if (ScriptRequest.Parse(param)?["bShow"] is not JsonValue flag || !flag.TryGetValue<bool>(out var show))
        {
            await CallGSRouter.SendScript(connection, api, "\"error.BadParam\"");
            return;
        }
        var player = connection.Player!;
        var attr = RewardGrant.GetOrCreateAttr(player, BirthdayPolicy.StorageGroupId, ProfileAttributes.BirthdayVisibilitySid);
        attr.Val = show ? 1u : 2u;
        var sync = new NtfSyncPlayer();
        sync.ShowAttrs.AddRange(ProfileAttributes.Build(player));
        DatabaseHelper.SaveDatabaseType(player.Data);
        await CallGSRouter.SendScript(connection, api, ProfileSettingResponsePolicy.SuccessPayload, sync);
    }
}

[CallGSApi("PlayerSetting_GetPlayTime")]
[CallGSApi("PlayerSetting_ReportPlayTime")]
internal sealed class PlayTime : OfflineImmediateAction
{
    private const uint Group = 44, Sid = 51;
    internal override string ResponseApi(string api) => api == "PlayerSetting_ReportPlayTime" ? "" : api;

    internal static uint Current(string? stored, uint day)
    {
        if (stored == null || ScriptRequest.ParseNode(stored) is not JsonArray { Count: >= 2 } row ||
            ScriptRequest.UInt(row[1]) != day) return 0;
        return Math.Min(ScriptRequest.UInt(row[0]), 86400u);
    }

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(
        PlayerInstance player, string api, JsonNode? args)
    {
        var day = OfflineActivityState.SignDayNow();
        var stored = player.Data.StrAttrs.FirstOrDefault(x => x.Gid == Group && x.Sid == Sid);
        var total = Current(stored?.Val, day);
        if (api == "PlayerSetting_ReportPlayTime")
        {
            // HealthTip.SavePlayTime sends one interval per minute.
            var increment = LocalTables.Value(args, "nTime");
            if (increment is 0 or > 60) return (LocalTables.Error(), null);
            total = Math.Min(total + increment, 86400u);
            var value = JsonSerializer.Serialize(new[] { total, day });
            player.SetStrAttr(Group, Sid, value);
            DatabaseHelper.MarkDirty(player.Uid);
            return (new JsonObject(), null);
        }
        // HealthTip performs a second json.decode on the script argument.
        return (JsonValue.Create(JsonSerializer.Serialize(new[] { total, day }))!, null);
    }
}
