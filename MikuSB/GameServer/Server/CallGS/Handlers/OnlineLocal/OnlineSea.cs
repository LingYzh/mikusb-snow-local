using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Reward;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;

[CallGSApi("OnlineSea_BuyMod")]
[CallGSApi("OnlineSea_Equip")]
[CallGSApi("OnlineSea_UseFormation")]
[CallGSApi("OnlineSea_SetAutoBuy")]
internal sealed class OnlineSea : OnlineAction
{
    private const string Mods = "online/Sea/onlinesea_mod";
    private static uint Bit(uint id) => 1u << (int)(id % 30);

    internal override Task<JsonNode> Apply(OnlineState p, string api, JsonObject req, JsonArray? list) =>
        Task.FromResult(Update(p, api, req));

    private static JsonNode Update(OnlineState p, string api, JsonObject req)
    {
        // BuyMod's Lua callback marks every truthy object as purchased, including an error object.
        JsonNode Invalid() => api == "OnlineSea_BuyMod" ? JsonValue.Create(false)! : Error();

        var online = req.Number("nOnlineId");
        if (Mode(online) is not { } mode || mode.Number("Type") != 10 ||
            Row("online/Sea/onlinesea_modlist", mode["CustomData"].At(2)) is not { } config)
            return Invalid();
        var currency = mode["CustomData"].At(3);
        if (currency == 0) return Invalid();
        p.Index(171);
        var available = Numbers(config["Description"]).ToHashSet();
        bool Purchased(uint id) => (p.Get(171, 11 + id / 30) & Bit(id)) != 0;
        void Unlock(uint id)
        {
            var sid = 11 + id / 30;
            p.Set(171, sid, p.Get(171, sid) | Bit(id));
        }

        var reply = new JsonObject { ["nOnlineId"] = online };
        if (api == "OnlineSea_BuyMod")
        {
            var id = req.Number("nModId");
            if (!available.Contains(id) || Row(Mods, id) is not { } mod || Purchased(id) ||
                mod["UnlockType"].At(0) != 3 || mod["UnlockType"].At(1) == 0 ||
                !RewardGrant.TryConsumeCash(p.Player, p.Sync, currency, mod["UnlockType"].At(1))) return Invalid();
            Unlock(id);
            reply["nModId"] = id;
            return reply;
        }

        var formation = req.Number("nFormationId");
        if (formation is < 1 or > 3) return Error();
        reply["nFormationId"] = formation;
        var flag = Bit(formation);
        if (api == "OnlineSea_SetAutoBuy")
        {
            if (req.Flag("bAutoBuy") is not { } enabled) return Error();
            p.Set(171, 5, enabled ? p.Get(171, 5) | flag : p.Get(171, 5) & ~flag);
            reply["bAutoBuy"] = enabled;
            return reply;
        }

        var system = -1;
        if (req["nSysModIndx"] != null && (req["nSysModIndx"] is not JsonValue value ||
            !value.TryGetValue(out system) || system is < -1 or > 4)) return Error();
        reply["nSysModIndx"] = system;
        if (api == "OnlineSea_UseFormation")
        {
            if (system > 0 || system != 0 && req.Flag("bUse") != true) return Error();
            if (req.Flag("bUse") == true) p.Set(171, 3, formation);
            reply["bUse"] = req.Flag("bUse") == true;
        }
        else
        {
            var ids = req["tbEquipList"] switch
            {
                JsonArray { Count: <= 64 } array => Numbers(array),
                JsonObject { Count: 0 } => Array.Empty<uint>(),
                _ => null
            };
            if (ids == null || ids.Distinct().Count() != ids.Length) return Error();
            var pass = Row(OnlineLogin.CombinedPass, p.Get(138, 101));
            var step = pass.Number("ExpStep");
            if (step == 0 || pass.Number("Type") != 10) return Error();
            var limits = Numbers(config["BPLevelCost"]);
            if (limits.Length == 0) return Error();
            var level = Math.Min((uint)limits.Length - 1, p.Get(138, 102) / step);
            var budget = limits[level];
            var preset = Numbers(config[$"SysMod{system}List"]).ToHashSet();
            var auto = system > 0 && (p.Get(171, 5) & flag) != 0;
            var buy = new List<uint>();
            var masks = new uint[5];
            ulong total = 0;
            foreach (var id in ids)
            {
                if (!available.Contains(id) || id >= 150 || system > 0 && !preset.Contains(id) ||
                    Row(Mods, id) is not { } mod || mod.Number("Cost") > budget ||
                    Numbers(mod["MutexModId"]).Any(ids.Contains)) return Error();
                budget -= mod.Number("Cost");
                var unlock = mod["UnlockType"].At(0);
                var amount = mod["UnlockType"].At(1);
                if (unlock is not (2 or 3) || unlock == 2 && level < amount) return Error();
                if (unlock == 3 && !Purchased(id))
                {
                    if (!auto || amount == 0) return Error();
                    buy.Add(id);
                    total += amount;
                }
                masks[id / 30] |= Bit(id);
            }
            // Commit only after every cost, conflict and ownership check has passed.
            if (total > uint.MaxValue || total > 0 &&
                !RewardGrant.TryConsumeCash(p.Player, p.Sync, currency, (uint)total)) return Error();
            foreach (var id in buy) Unlock(id);
            var start = 21 + (formation - 1) * 5;
            for (uint i = 0; i < masks.Length; i++) p.Set(171, start + i, masks[i]);
            reply["bFormation"] = req.Flag("bFormation") == true;
            reply["tbEquipList"] = req["tbEquipList"]!.DeepClone();
        }

        if (system >= 0)
        {
            var shift = (int)((formation - 1) * 8);
            p.Set(171, 2, (p.Get(171, 2) & ~(255u << shift)) | (uint)system << shift);
        }
        return reply;
    }
}
