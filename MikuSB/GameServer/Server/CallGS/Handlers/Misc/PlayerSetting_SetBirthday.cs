using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_SetBirthday")]
public sealed class PlayerSetting_SetBirthday : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = JsonSerializer.Deserialize<SetBirthdayParam>(param);
        if (req == null || !BirthdayPolicy.TryPack(req.Month, req.Day, out var birthday))
        {
            await CallGSRouter.SendScript(connection, "PlayerSetting_SetBirthday", "{}");
            return;
        }

        var player = connection.Player!;
        var attr = player.Data.Attrs.FirstOrDefault(x =>
            x.Gid == BirthdayPolicy.StorageGroupId && x.Sid == BirthdayPolicy.StorageSid);
        if (attr == null)
        {
            attr = new PlayerAttr
            {
                Gid = BirthdayPolicy.StorageGroupId,
                Sid = BirthdayPolicy.StorageSid
            };
            player.Data.Attrs.Add(attr);
        }

        attr.Val = birthday;
        DatabaseHelper.SaveDatabaseType(player.Data);

        var sync = new NtfSyncPlayer();
        sync.Custom[player.ToPackedAttrKey(BirthdayPolicy.StorageGroupId, BirthdayPolicy.StorageSid)] = birthday;
        sync.Custom[player.ToShiftedAttrKey(BirthdayPolicy.StorageGroupId, BirthdayPolicy.StorageSid)] = birthday;
        await CallGSRouter.SendScript(
            connection,
            "PlayerSetting_SetBirthday",
            ProfileSettingResponsePolicy.SuccessPayload,
            sync);
    }
}

internal sealed class SetBirthdayParam
{
    // The client protocol spells this field nMouth; retain that wire spelling.
    [JsonPropertyName("nMouth")]
    public uint Month { get; set; }

    [JsonPropertyName("nDay")]
    public uint Day { get; set; }
}
