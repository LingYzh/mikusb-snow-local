using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_SetBirthday")]
public sealed class PlayerSetting_SetBirthday : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = ScriptRequest.Parse(param);
        // nMouth is the wire spelling used by the account widget.
        if (!BirthdayPolicy.TryPack(ScriptRequest.UInt(req?["nMouth"]), ScriptRequest.UInt(req?["nDay"]), out var birthday))
        {
            await PresentationChange.Reject(connection, nameof(PlayerSetting_SetBirthday));
            return;
        }

        var player = connection.Player!;
        var attr = player.Data.Attrs.FirstOrDefault(x =>
            x.Gid == BirthdayPolicy.StorageGroupId && x.Sid == BirthdayPolicy.StorageSid);
        var old = attr?.Val;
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
        if (old != birthday && !DatabaseHelper.TrySaveDatabaseType(player.Data))
        {
            if (old == null) player.Data.Attrs.Remove(attr);
            else attr.Val = old.Value;
            await PresentationChange.Reject(connection, nameof(PlayerSetting_SetBirthday));
            return;
        }

        var sync = new NtfSyncPlayer();
        sync.ShowAttrs.AddRange(ProfileAttributes.Build(player));
        sync.Custom[player.ToPackedAttrKey(BirthdayPolicy.StorageGroupId, BirthdayPolicy.StorageSid)] = birthday;
        sync.Custom[player.ToShiftedAttrKey(BirthdayPolicy.StorageGroupId, BirthdayPolicy.StorageSid)] = birthday;
        await CallGSRouter.SendScript(
            connection,
            "PlayerSetting_SetBirthday",
            ProfileSettingResponsePolicy.SuccessPayload,
            sync);
    }
}
