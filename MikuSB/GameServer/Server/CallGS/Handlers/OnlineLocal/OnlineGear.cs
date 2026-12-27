using MikuSB.Data;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Reward;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;

[CallGSApi("OnlineForbidzone_Equip")]
[CallGSApi("OnlineForbidzone_LevelUp")]
[CallGSApi("OnlineTowerRush_Equip")]
internal sealed class OnlineGear : OnlineAction
{
    internal override Task<JsonNode> Apply(OnlineState p, string api, JsonObject req, JsonArray? list) =>
        Task.FromResult<JsonNode>(api == "OnlineTowerRush_Equip" ? Tower(p, req) : Weapon(p, req, api.EndsWith("_LevelUp")));

    private static JsonObject Tower(OnlineState p, JsonObject req)
    {
        var id = req.Number("nId");
        var online = req.Number("nOnlineId");
        if (Row("dlc/TowerRush/towerrush_riki", id, "Riki_Id") is not { } riki ||
            riki.Number("Type") != 2 || riki.Number("Id") != 0 ||
            Mode(online) is not { } mode || mode.Number("Type") != 9 ||
            riki["Unlock"] is JsonArray { Count: > 0 } && (p.Get(166, 11 + id / 30) & 1u << (int)(id % 30)) == 0)
            return Error();
        var count = Math.Min(5, mode["CustomData"].At(3));
        if (!Toggle(p, 23, Sid(online, 3), count, id)) return Error();
        return new JsonObject { ["nId"] = id, ["nOnlineId"] = online };
    }

    private static JsonObject Weapon(OnlineState p, JsonObject req, bool upgrade)
    {
        var id = req.Number("nId");
        if (Row("dlc/ForbidZone/forbidzone_weapon_list", id) is not { } weapon || id > 900) return Error();
        var max = weapon.Number("MaxLevel");
        var packed = p.Get(140, 100 + id);
        var old = packed >> 16;
        if (packed != 0 && (packed & 0xffff) != id || old > max) return Error();
        if (!upgrade)
        {
            if (old == 0 || !Toggle(p, 140, 11, 3, packed)) return Error();
            return new JsonObject { ["nId"] = id };
        }

        if (!req.TryUInt("nOldLevel", out var client) || old != client || max is < 1 or > 4) return Error();
        var next = max == 4 && old >= 2 ? req.Number("nSelectLevel") : old + 1;
        if (next == old || next > max || max == 4 && old >= 2 && next < 3) return Error();
        if (old < 3)
        {
            var cost = Row("dlc/ForbidZone/forbidzone_weapon_cost", weapon.Number("CostId"));
            if (cost?[$"Level{old + 1}"] is not JsonArray { Count: > 0 } raw) return Error();
            var rows = Rewards(raw);
            if (rows.Length != raw.Count || rows.Any(item => item[0] != 5)) return Error();
            var required = rows.GroupBy(item => GameResourceTemplateId.FromGdpl(item))
                .ToDictionary(g => g.Key, g => g.Sum(item => (long)item[4]));
            var bag = p.Player.InventoryManager.InventoryData.Items.Values;
            if (required.Any(pair => !bag.Any(x => x.TemplateId == pair.Key && x.ItemCount >= pair.Value)))
                return Error();
            foreach (var (template, count) in required)
                if (!RewardGrant.TryConsumeItem(p.Player, p.Sync, template, (uint)count)) return Error();
        }

        var updated = id | next << 16;
        p.Set(140, 100 + id, updated);
        for (uint slot = 11; slot <= 13; slot++)
            if ((p.Get(140, slot) & 0xffff) == id) p.Set(140, slot, updated);
        OnlineItems.WeaponProgress(p);
        return new JsonObject { ["nId"] = id, ["nOldLevel"] = old, ["nSelectLevel"] = next };
    }

    private static bool Toggle(OnlineState p, uint group, uint start, uint count, uint value)
    {
        uint empty = 0;
        for (var i = start; i < start + count; i++)
        {
            var current = p.Get(group, i);
            if ((current & 0xffff) == (value & 0xffff))
            {
                p.Set(group, i, 0);
                return true;
            }
            if (current == 0 && empty == 0) empty = i;
        }
        if (empty == 0) return false;
        p.Set(group, empty, value);
        return true;
    }
}
