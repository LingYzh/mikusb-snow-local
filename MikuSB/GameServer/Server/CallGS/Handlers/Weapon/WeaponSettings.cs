using MikuSB.Data;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Weapon;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Weapon;

[CallGSApi("Weapon_SetAssignShowDefaultPart")]
[CallGSApi("Weapon_Exchange")]
internal sealed class WeaponSettings : OfflineActionHandler
{
    internal override Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(PlayerInstance player, string api, JsonNode? args)
    {
        var sync = new NtfSyncPlayer();
        var success = api == "Weapon_Exchange" ? Swap(player, args, sync) : SetPart(player, args, sync);
        if (!success) return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((Error(), null));
        var reply = new JsonObject();
        if (api == "Weapon_SetAssignShowDefaultPart") reply["nType"] = Value(args, "nType");
        return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((reply, sync));
    }

    private static bool Swap(PlayerInstance player, JsonNode? args, NtfSyncPlayer sync)
    {
        var a = player.CharacterManager.GetCharacterByGUID(Value(args, "CardIdA"));
        var b = player.CharacterManager.GetCharacterByGUID(Value(args, "CardIdB"));
        if (a == null || b == null || a == b || a.WeaponUniqueId == b.WeaponUniqueId ||
            player.InventoryManager.GetWeaponItem(a.WeaponUniqueId) is not { } first ||
            player.InventoryManager.GetWeaponItem(b.WeaponUniqueId) is not { } second ||
            (first.TemplateId & uint.MaxValue) != (second.TemplateId & uint.MaxValue))
            return false;

        (a.WeaponUniqueId, b.WeaponUniqueId) = (b.WeaponUniqueId, a.WeaponUniqueId);
        first.EquipAvatarId = b.Guid;
        second.EquipAvatarId = a.Guid;
        sync.Items.Add(a.ToProto());
        sync.Items.Add(b.ToProto());
        return true;
    }

    private static bool SetPart(PlayerInstance player, JsonNode? args, NtfSyncPlayer sync)
    {
        var type = Value(args, "nType");
        var flag = Value(args, "nFlag");
        var weapon = player.InventoryManager.GetWeaponItem(Value(args, "Id"));
        if (weapon == null || type is 0 or > 9 || flag is not (1 or 2) ||
            !weapon.Flag.HasFlag(ItemFlagEnum.FLAG_WEAPON_DEFAULT)) return false;
        var limits = Template(weapon)?.WeaponPartsLimit;
        if (limits == null || type > limits.Count || limits[(int)type - 1] == 0) return false;
        var bit = 1u << (int)type;
        weapon.ProjectedParts = flag == 1 ? weapon.ProjectedParts | bit : weapon.ProjectedParts & ~bit;
        sync.Items.Add(player.InventoryManager.InventoryData.VisibleWeapon(weapon));
        return true;
    }

    internal static MikuSB.Data.Excel.WeaponExcel? Template(GameWeaponInfo weapon) =>
        GameData.WeaponData.Values.FirstOrDefault(x =>
            GameResourceTemplateId.FromGdpl(x.Genre, x.Detail, x.Particular, x.Level) == weapon.TemplateId);
}

[CallGSApi("Weapon_SetDefaultAudio")]
internal sealed class WeaponAudio : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var p = ScriptRequest.Parse(param);
        var weapon = connection.Player!.InventoryManager.GetWeaponItem(Value(p, "Id"));
        var flag = Value(p, "nFlag");
        if (weapon == null || flag is not (1 or 2))
            return CallGSRouter.SendScript(connection, "Weapon_SetDefaultAudio", "\"error.BadParam\"");
        weapon.Flag = flag == 1 ? weapon.Flag | ItemFlagEnum.FLAG_WEAPON_AUDIO :
            weapon.Flag & ~ItemFlagEnum.FLAG_WEAPON_AUDIO;
        return CallGSRouter.SendScript(connection, "Weapon_SetDefaultAudio", "null",
            new NtfSyncPlayer { Items = { connection.Player.InventoryManager.InventoryData.VisibleWeapon(weapon) } });
    }
}

[CallGSApi("Weapon_GetUpgradePartUnlock")]
internal sealed class WeaponClaimPart : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "Weapon_GetUpgradePartUnlock";
        var p = ScriptRequest.Parse(param);
        var player = connection.Player!;
        var weapon = player.InventoryManager.GetWeaponItem(Value(p, "nWeaponId"));
        var template = weapon == null ? null : WeaponSettings.Template(weapon);
        var part = Numbers(p?["gdpl"]);
        if (weapon == null || weapon.Level < 50 || template == null ||
            !template.TryGetWeaponPartsAward(out var g, out var d, out var id, out var l) || g != 6 ||
            !part.SequenceEqual(new[] { g, d, id, l }) ||
            ScriptRequest.Text(p?["weapon"]) != $"{template.Genre}-{template.Detail}-{template.Particular}-{template.Level}")
        {
            await CallGSRouter.SendScript(connection, api, "\"error.BadParam\"");
            return;
        }

        var tid = GameResourceTemplateId.FromGdpl(part);
        var item = GameData.WeaponParts.CanGrant(tid)
            ? player.InventoryManager.GetNormalItemByTemplateId(tid) ??
              await WeaponPartUnlockService.GrantForWeaponAsync(player, weapon)
            : null;
        if (item == null)
        {
            await CallGSRouter.SendScript(connection, api, "\"error.BadParam\"");
            return;
        }
        var sync = new NtfSyncPlayer { Items = { item.ToProto() } };
        WeaponPartUnlockService.RecordOwned(player, tid, sync);
        await CallGSRouter.SendScript(connection, api, "null", sync);
    }
}
