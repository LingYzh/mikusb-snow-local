using MikuSB.GameServer.Game.OnlineLocal;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineItems;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;

[CallGSApi("OnlineAssaultOps_Equip")]
[CallGSApi("OnlineAssaultOps_ChangeFormation")]
[CallGSApi("OnlineAssaultOps_SystemEquip")]
[CallGSApi("OnlineSpeedScore_Equip")]
[CallGSApi("OnlineSpeedScore_ChangeFormation")]
[CallGSApi("OnlineSpeedScore_QuickEquip")]
internal sealed class OnlineFormations : OnlineAction
{
    internal override Task<JsonNode> Apply(OnlineState p, string api, JsonObject req, JsonArray? list) =>
        Task.FromResult<JsonNode>(Update(p, api, req));

    private static JsonObject Update(OnlineState p, string api, JsonObject req)
    {
        var assault = api.StartsWith("OnlineAssaultOps", StringComparison.Ordinal);
        var formation = req.Number("nFormationId");
        var id = req.Number("nOnlineId");
        if (formation is < 1 or > 3 || Mode(id) is not { } mode ||
            mode.Number("Type") != (assault ? 13 : 12)) return Error();
        var period = mode["CustomData"].At(0);
        var config = assault ? Row(OnlineLogin.Seasons, period) : Row(SpeedPeriods, period, "ID");
        if (config == null || assault && p.Get(183, 3) != period) return Error();
        var group = assault ? 183u : 176u;
        var reply = new JsonObject { ["nOnlineId"] = id, ["nFormationId"] = formation };
        p.Index(group);
        if (api.EndsWith("_ChangeFormation", StringComparison.Ordinal))
        {
            p.Set(group, 2, formation);
            if (assault) CheckProgress(p);
            return reply;
        }

        // Plan changes in memory. A rejected list must leave the formation untouched.
        var start = 11 + (formation - 1) * (assault ? 10u : 20u);
        var slots = new uint[assault ? 10 : 40];
        for (uint i = 0; i < slots.Length; i++)
            slots[i] = p.Get(group, start + i / 2) >> (int)(i % 2 * 16) & 0xffff;
        var total = assault ? TotalLevels(p) : 0;
        var board = config["BoardList"].At((int)formation - 1);
        uint system = 0;

        bool Equip(uint pos, uint item)
        {
            if (pos == 0 || pos > slots.Length || item is 0 or > ushort.MaxValue) return false;
            if (assault)
            {
                var type = pos < 4 ? 1u : pos == 4 ? 2u : 3u;
                if (ChipLevel(p, item) == 0 || Row(Chips, item).Number("SlotType") != type ||
                    type == 3 && !BranchUnlocked(total, pos)) return false;
            }
            else
            {
                if (p.Get(176, 100 + item) == 0 || !Numbers(config["AvailableBuffList"]).Contains(item) ||
                    Row(Buffs, item, "ID") is not { } buff || buff.Number("Type") == 0) return false;
                var slot = Rows("online/SpeedScore/buffboard").FirstOrDefault(r =>
                    r.Number("BoardID") == board && r.Number("Position") == pos);
                if (slot?["BuffTypeCondition"] is not JsonValue raw ||
                    !raw.TryGetValue<double>(out var required) || required != -1 && required != buff.Number("Type"))
                    return false;
            }
            var previous = Array.IndexOf(slots, item);
            if (previous >= 0) slots[previous] = 0;
            slots[pos - 1] = item;
            return true;
        }

        if (api == "OnlineAssaultOps_SystemEquip")
        {
            system = req.Number("nSysModIndx");
            if (!Numbers(config["SystemAutoEquip"]).Contains(system) ||
                Row("online/AssaultOps/assaultops_system_auto_equip", system) is not { } preset) return Error();
            // Recompute from the season and owned chips, ignoring stale client suggestions.
            Array.Clear(slots);
            IEnumerable<uint> Owned(string column) => Numbers(preset[column]).Where(v => ChipLevel(p, v) > 0);
            uint pos = 1;
            foreach (var item in Owned("ChipsSkill").Take(3))
                if (!Equip(pos++, item)) return Error();
            if (Owned("ChipsMain").FirstOrDefault() is > 0 and var main && !Equip(4, main)) return Error();
            pos = 5;
            foreach (var item in Owned("ChipsBranch").OrderByDescending(v => ChipLevel(p, v)).Take(6))
            {
                if (!BranchUnlocked(total, pos)) break;
                if (!Equip(pos++, item)) return Error();
            }
            if (slots.All(v => v == 0)) return Error();
            reply["nSysModIndx"] = system;
        }
        else if (api == "OnlineSpeedScore_QuickEquip")
        {
            if (req.Flag("bAllUnEquip") == true)
            {
                Array.Clear(slots);
                reply["bAllUnEquip"] = true;
            }
            else
            {
                if (req["tbEquipList"] is not JsonArray { Count: > 0 and <= 40 } changes) return Error();
                var used = new HashSet<uint>();
                var positions = new HashSet<uint>();
                foreach (var change in changes)
                {
                    if (change is not JsonArray { Count: 2 } || !used.Add(change.At(0)) ||
                        !positions.Add(change.At(1)) || !Equip(change.At(1), change.At(0))) return Error();
                }
                reply["tbEquipList"] = changes.DeepClone();
            }
        }
        else
        {
            var name = assault ? "nChipId" : "nBuffId";
            var item = req.Number(name);
            var pos = req.Number("nPos");
            if (req.Flag("bUnEquip") == true)
            {
                if (pos == 0 || pos > slots.Length || item == 0 || slots[pos - 1] != item) return Error();
                slots[pos - 1] = 0;
                reply["bUnEquip"] = true;
            }
            else if (!Equip(pos, item)) return Error();
            reply[name] = item;
            reply["nPos"] = pos;
        }

        for (uint i = 0; i < slots.Length; i += 2)
            p.Set(group, start + i / 2, slots[i] | slots[i + 1] << 16);
        if (assault)
        {
            var shift = (int)((formation - 1) * 8);
            p.Set(183, 5, (p.Get(183, 5) & ~(255u << shift)) | system << shift);
            CheckProgress(p);
        }
        return reply;
    }
}
