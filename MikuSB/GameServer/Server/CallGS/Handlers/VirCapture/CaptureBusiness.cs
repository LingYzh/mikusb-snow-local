using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCaptureBuild_AssignWorker")]
[CallGSApi("VirCaptureBuild_OperateBuilding")]
[CallGSApi("VirCaptureBuild_UpgradeAttribute")]
[CallGSApi("VirCaptureBuild_UpgradeBuild")]
[CallGSApi("VirCaptureStaff_Recruit")]
[CallGSApi("VirCaptureStaff_Upgrade")]
internal sealed class CaptureBusiness : ExplorationAction
{
    internal const string Dir = "dlc/vircapture/build/";
    internal const uint Island = 326, Build = 161, Staff = 162, Tasks = 163;
    internal static uint B(uint id) => 10000 + id * 30;
    internal static uint S(uint id) => 100 + id * 20;
    internal static uint MapSlot(Expedition e) => VirCaptureStateHelper.FindOrAllocateMapSlot(e.Player, Island);
    internal static uint IslandLevel(Expedition e) => e.Get(128, MapSlot(e) + 8);
    private static (uint Value, uint Cost)[] Attrs(JsonObject cfg, uint i)
    {
        var attr = cfg["Attr" + i];
        return attr is JsonObject obj
            ? obj.Select(kv => (uint.TryParse(kv.Key, out var n) ? n : 0, kv.Value.U())).ToArray()
            : attr.Values().Select(a => (a.At(0).U(), a.At(1).U())).ToArray();
    }

    internal override Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        var id = p.U("nId");
        var staff = p.U("nStaffId");
        var attr = p.U("nAttrIndx");
        var op = Find(Dir + "operating_data", Island, "Mapid");
        var result = new JsonObject { ["nId"] = id, ["nStaffId"] = staff, ["nAttrIndx"] = attr, ["nMapId"] = Island };
        e.Index();
        if (op == null || IslandLevel(e) == 0 || p.ContainsKey("nMapId") && p.U("nMapId") != Island ||
            !Apply(e, api, p, op, result, id, staff, attr))
            result["sErr"] = "error.condition_limit";
        return Task.FromResult<JsonNode>(result);
    }

    private static bool Apply(Expedition e, string api, JsonObject p, JsonObject op, JsonObject result, uint id, uint staff, uint attr)
    {
        var cash = op.U("Cashid");
        bool Spend(uint amount)
        {
            if (cash == 0 || !RewardGrant.TryConsumeCash(e.Player, e.Sync, cash, amount)) return false;
            CaptureTasks.Event(e, 20, cash, amount);
            return true;
        }
        var sid = S(staff);
        var staffLevel = e.Get(Staff, sid + 1);
        var member = Find(Dir + "vircapture_staff", staff, "Id");
        var building = Find(Dir + "building", id);
        var start = B(id);
        var level = e.Get(Build, start + 1);
        switch (api)
        {
            case "VirCaptureStaff_Recruit":
                var recruit = Find(Dir + "recruitment_staff", staff, "StaffID");
                if (member == null || recruit == null || staffLevel != 0) return false;
                var prerequisite = recruit.U("Finishtaskid");
                var task = prerequisite == 0 || (e.Get(Tasks, prerequisite) & 1) != 0;
                var times = recruit["Num"].At(0).U();
                var required = recruit["Num"].At(1).U();
                var done = times == 0 || IslandLevel(e) > required || IslandLevel(e) == required && e.Get(Build, 1003) >= times;
                if (!(recruit.U("Allor") == 2 ? task || done : task && done) || !Spend(recruit.U("Money"))) return false;
                e.Set(Staff, sid + 1, 1);
                break;
            case "VirCaptureStaff_Upgrade":
                if (member == null || staffLevel == 0 || staffLevel >= member.U("MaxLevel") ||
                    member["Consume"].At((int)staffLevel - 1) is not { } price || !Spend(price.U())) return false;
                e.Set(Staff, sid + 1, staffLevel + 1);
                break;
            case "VirCaptureBuild_UpgradeBuild":
                if (building == null || building["BuildLevel"].At((int)level) is not { } cost) return false;
                if (level == 0 && building["Condition"].Numbers().Any(key =>
                    Find(Dir + "buildingcondition", key, "ConditionID") is not { } gate || gate.U("Type") != 2 ||
                    (e.Get(Tasks, gate["Data"].At(0).U()) & 1) == 0)) return false;
                if (!Spend(cost.U())) return false;
                e.Add(Build, start + 1, 1);
                if (level == 0)
                    for (uint a = 1; a <= 3; a++) e.Max(Build, start + 5 + a, 1);
                break;
            case "VirCaptureBuild_UpgradeAttribute":
                if (building == null || level == 0 || attr is < 1 or > 3) return false;
                var tiers = Attrs(building, attr);
                var current = e.Get(Build, start + 5 + attr);
                if (current >= tiers.Length || !Spend(tiers[current].Cost)) return false;
                e.Add(Build, start + 5 + attr, 1);
                break;
            case "VirCaptureBuild_AssignWorker":
                if (level == 0 || building == null || member == null || staffLevel == 0) return false;
                var state = p.U("nStaffState");
                var old = e.Get(Staff, sid + 3);
                if (state is < 1 or > 3 || state == 1 && old != 0 || state == 2 && old != id || state == 3 && old == id)
                    return false;
                var slots = Math.Min(5, (int)building.U("MonsNum"));
                var pos = Enumerable.Range(1, slots).FirstOrDefault(n => e.Get(Build, start + 10 + (uint)n) == 0);
                if (state != 2 && pos == 0) return false;
                if (old != 0)
                    for (uint n = 11; n <= 15; n++)
                        if (e.Get(Build, B(old) + n) == staff) e.Set(Build, B(old) + n, 0);
                if (state != 2) e.Set(Build, start + 10 + (uint)pos, staff);
                e.Set(Staff, sid + 3, state == 2 ? 0 : id);
                result["nStaffState"] = state;
                break;
            case "VirCaptureBuild_OperateBuilding":
                if (p.U("nMapId") != Island || !Rows(Dir + "building").Any(x => e.Get(Build, B(x.U("ID")) + 1) > 0))
                    return false;
                HashSet<uint> usedBuffs = [];
                Dictionary<uint, uint> quality = [];
                var net = Revenue(e, op, usedBuffs, quality);
                if (net < 0 && !Spend((uint)-net)) return false;
                if (net > 0) RewardGrant.GrantCash(e.Player, e.Sync, cash, (uint)Math.Min(net,
                    Math.Max(0L, (long)op.U("Max") - e.Get(1, cash * 2 + 1))));
                foreach (var slot in usedBuffs)
                {
                    var packed = e.Get(Build, slot);
                    var remaining = Buff(packed & 65535).U("Buff_nub");
                    if (remaining > 0)
                        e.Set(Build, slot, (packed >> 16) + 1 >= remaining ? 0 : packed + 65536);
                }
                for (uint off = 1; off <= 3; off++) e.Add(Build, 1000 + off, 1);
                result["nRevenue"] = net;
                if (net > 0) ExplorationMissions.Record(e, 12, (uint)net, cash);
                CaptureTasks.Operated(e, quality);
                break;
            default: return false;
        }
        CaptureTasks.Refresh(e);
        return true;
    }

    internal static JsonObject? Buff(uint id) => Find(Dir + "vircapturebuff", id, "Id");

    // VirCaptureConfig.CalcPercent adds a percentage of the absolute base, then rounds down.
    private static long Percent(long amount, long perTenThousand) =>
        amount + (long)Math.Floor(Math.Abs(amount) * perTenThousand / 10000d);

    internal static long Revenue(Expedition e, JsonObject op, HashSet<uint>? usedBuffs = null,
        Dictionary<uint, uint>? quality = null)
    {
        long net = -(long)op["Cost"].At((int)IslandLevel(e) - 1).U();
        var global = new List<(uint Slot, JsonObject Buff)>();
        for (uint slot = 1011; slot <= 1030; slot++)
        {
            var value = e.Get(Build, slot);
            if (Buff(value & 65535) is { } buff && buff.U("Buff_object") == 3 &&
                (buff["Buff_nub"].Number() == -1 || buff.U("Buff_nub") > value >> 16))
                global.Add((slot, buff));
        }
        foreach (var cfg in Rows(Dir + "building"))
        {
            var id = cfg.U("ID");
            var start = B(id);
            var level = (int)e.Get(Build, start + 1) - 1;
            if (level < 0 || cfg["OrginNeed"].At(level) is not JsonArray need) continue;
            var attributes = new long[3];
            List<uint> staffIds = [];
            List<JsonObject> local = [];
            for (uint i = 0; i < 3; i++)
                attributes[i] = Attrs(cfg, i + 1).ElementAtOrDefault((int)e.Get(Build, start + 6 + i) - 1).Value;
            long costs = cfg["OpeCost"].At(level).U();
            for (uint pos = 11; pos <= 15; pos++)
            {
                var worker = e.Get(Build, start + pos);
                var staff = Find(Dir + "vircapture_staff", worker, "Id");
                if (staff == null || e.Get(Staff, S(worker) + 3) != id) continue;
                staffIds.Add(worker);
                if (Buff(staff.U("Buff")) is { } bonus) local.Add(bonus);
                var rank = (int)e.Get(Staff, S(worker) + 1);
                costs += staff["Salary"].At(rank - 1).U();
                for (var i = 0; i < 3; i++)
                {
                    var values = staff["Property0" + (i + 1)]?.ToString().Split(',');
                    if (values != null && uint.TryParse(values.ElementAtOrDefault(rank * 2 - 1), out var value))
                        attributes[i] += value;
                }
            }
            if (cfg["BuildBuff"] is JsonArray unlock && unlock.At(0).U() <= level + 1 &&
                Buff(unlock.At(1).U()) is { } buildBuff) local.Add(buildBuff);

            // All extracted effects target a building (object 1) or all buildings (object 3).
            long[] flat = new long[6], rates = new long[6];
            void Include(JsonObject buff, uint slot)
            {
                if (buff["Buff_condition"] is JsonObject conditions)
                {
                    foreach (var (key, value) in conditions)
                        if (!(key switch
                        {
                            "5" => staffIds.Contains(value.U()),
                            "6" => value.Number() == -1 || value.U() == cfg.U("BuildType"),
                            _ => false
                        })) return;
                }
                if (buff["Buff_value"] is not JsonObject effects) return;
                var target = buff.U("Buff_effect") == 1 ? flat : rates;
                foreach (var (k, v) in effects)
                    if (uint.TryParse(k, out var key) && key is >= 1 and <= 5) target[key] += (long)v.Number();
                if (slot > 0) usedBuffs?.Add(slot);
            }
            foreach (var (slot, buff) in global) Include(buff, slot);
            foreach (var bonus in local)
                if (bonus.U("Buff_object") == 1) Include(bonus, 0);
            for (var i = 0; i < 3; i++) attributes[i] += flat[i + 1];
            costs = Math.Max(0, Percent(costs + flat[4], rates[4]));
            var met = need.Select((n, i) => i < 3 && attributes[i] >= n.U()).Count(b => b);
            if (quality != null) quality[id] = (uint)met;
            long income = cfg["OrginInCome"].At(level).U();
            if (met == 3) income = Percent(income, op.U("EarningsBonus"));
            net += Percent(income + met * (long)cfg["AttributeEarnings"].At(level).U() - costs + flat[5], rates[5]);
        }
        return net;
    }
}
