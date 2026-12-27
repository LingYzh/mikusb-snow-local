using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Reward;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DonoDuel;

[CallGSApi("DonoDuel_ClientCheck")]
[CallGSApi("DonoDuel_ChangeFormation")]
[CallGSApi("DonoDuel_SetLock")]
[CallGSApi("DonoDuel_LockSkill")]
[CallGSApi("DonoDuel_Recycle")]
[CallGSApi("DonoDuel_UpgradeStar")]
[CallGSApi("DonoDuel_UpgradeQuality")]
[CallGSApi("DonoDuel_UpgradeAttr")]
[CallGSApi("DonoDuel_UpgradeSkill")]
[CallGSApi("DonoDuel_UpgradeLeaderSkill")]
[CallGSApi("DonoDuel_StudySkillTree")]
[CallGSApi("DonoDuelTask_Accept")]
[CallGSApi("DonoDuelTask_DoSomething")]
[CallGSApi("DonoDuelTask_GetReward")]
[CallGSApi("DonoDuelTask_QuickGetReward")]
[CallGSApi("DonoDuelArena_EnterLevel")]
[CallGSApi("DonoDuelArena_LevelFail")]
[CallGSApi("DonoDuelArena_LevelSettlement", Settlement = true)]
[CallGSApi("DonoDuelRogue_EnterLevel")]
[CallGSApi("DonoDuelRogue_SelectBondTag")]
[CallGSApi("DonoDuelRogue_RoomSettlement", Settlement = true)]
[CallGSApi("DonoDuelRogue_LevelSettlement", Settlement = true)]
[CallGSApi("DonoDuelRogue_MiniGameSettlement")]
internal sealed class DuelActions : FestivalAction
{
    internal override Task<JsonNode> Apply(FestivalPlayer p, string api, JsonObject req, JsonArray? list) =>
        new Duel(p).Apply(api, req);
}

// A request reads the inventory once. Protocol slots are kept in sync as each card changes.
internal sealed partial class Duel(FestivalPlayer p)
{
    private const string Root = "dlc/DonoDuel/donoduel_";
    private readonly Dictionary<uint, uint> bag = p.Values(185);
    private readonly Dictionary<uint, uint> tasks = p.Values(186);
    private static JsonNode? Param(uint id) => Row(Root + "config", id, "ConfigID")?["Parameter"];
    private static JsonObject? Hero(uint template) => Row(Root + "herocard", template);
    private static JsonObject Bad() => Error("sError");
    private static uint Sid(uint id) => 1001 + 10 * (id - 1);
    private uint Read(uint sid) => bag.GetValueOrDefault(sid);
    private uint Template(uint id) => id is >= 1 and <= 350 ? Read(Sid(id)) >> 16 : 0;
    private uint Star(uint id) => Read(Sid(id)) & 65535;
    private uint Quality(uint id) => Read(Sid(id) + 1) >> 16;
    private uint Cash => Row(Root + "season", Read(1), "SeasonID").U("Currency");
    private bool Pay(uint amount) => amount > 0 && Cash != 0 && RewardGrant.TryConsumeCash(p.Player, p.Sync, Cash, amount);
    private bool Unlocked(uint kind, uint id) => kind switch
    {
        36 => Received(id),
        37 => p.Get(22, id) > 0,
        _ => false
    };
    private void Set(uint sid, uint value)
    {
        if (Read(sid) == value) return;
        bag[sid] = value;
        p.Set(185, sid, value);
    }
    private bool Has(uint start, uint id) => id > 0 && (Read(start + (id - 1) / 30) & (1u << (int)((id - 1) % 30))) != 0;
    private void Unlock(uint start, uint id)
    {
        if (id == 0) return;
        var sid = start + (id - 1) / 30;
        Set(sid, Read(sid) | (1u << (int)((id - 1) % 30)));
    }
    private bool InTeam(uint id)
    {
        for (uint i = 10; i <= 23; i++)
            if (Read(i) >> 16 == id || (Read(i) & 65535) == id) return true;
        return false;
    }
    private IEnumerable<uint> Cards => bag.Where(pair => pair.Key is >= 1001 and <= 4500 &&
        (pair.Key - 1001) % 10 == 0 && pair.Value >> 16 > 0).Select(pair => 1 + (pair.Key - 1001) / 10);

    private uint Add(uint template, uint star, uint quality)
    {
        var cfg = Hero(template)!;
        var id = 1u;
        while (id <= 350 && Template(id) > 0) id++;
        if (id > 350) return 0;
        var sid = Sid(id);
        Set(sid, (template << 16) | star);
        Set(sid + 1, quality << 16);
        Set(sid + 2, cfg.U("AttackInitial"));
        Set(sid + 3, cfg.U("DefenseInitial"));
        Set(sid + 4, cfg.U("HealthInitial"));
        Set(2, Math.Max(Read(2), id));
        Set(3, Read(3) + 1);
        Unlock(41, template);
        return id;
    }

    private void RemoveCards(uint[] ids)
    {
        foreach (var id in ids)
            for (uint i = 0; i < 10; i++) Set(Sid(id) + i, 0);
        Set(3, Read(3) - Math.Min(Read(3), (uint)ids.Length));
        ForgetUsedCards(ids);
    }

    internal async Task<JsonNode> Apply(string api, JsonObject req)
    {
        if (api == "DonoDuel_ClientCheck")
        {
            var current = Latest(Root + "season", "OpenTime");
            if (current == null) return Bad();
            Set(1, current.U("SeasonID"));
            Set(3, (uint)Cards.Count());
            return new JsonObject { ["nActId"] = Read(1), ["nOpenTime"] = Timestamp(current["OpenTime"]), ["nCloseTime"] = int.MaxValue };
        }
        if (api.StartsWith("DonoDuelTask_", StringComparison.Ordinal)) return await Mission(api, req);
        if (api.StartsWith("DonoDuelArena_", StringComparison.Ordinal)) return await Arena(api, req);
        if (api.StartsWith("DonoDuelRogue_", StringComparison.Ordinal)) return await Rogue(api, req);
        switch (api)
        {
            case "DonoDuel_ChangeFormation":
                var type = req.U("nType");
                if (type is < 1 or > 3 || req["tbFormation"] is not (JsonArray or JsonObject { Count: 0 })) return Bad();
                var ids = req["tbFormation"].Ids();
                if (ids.Length > Param(type == 1 ? 6u : 9 + type).At(0) ||
                    ids.Any(id => Template(id) == 0) || ids.Distinct().Count() != ids.Length) return Bad();
                var start = 6 + 4 * type;
                for (var i = 0; i < (type == 3 ? 6 : 4); i++)
                    Set(start + (uint)i, (ids.ElementAtOrDefault(2*i) << 16) | ids.ElementAtOrDefault(2*i + 1));
                return new JsonObject { ["nType"] = type, ["bNotRefresh"] = req["bNotRefresh"]?.DeepClone() };
            case "DonoDuel_Recycle": return Recycle(req);
            case "DonoDuel_StudySkillTree":
                var node = req.U("nSkillId");
                var tree = Row(Root + "skilltree", node);
                if (tree == null || Has(91, node) || tree.U("Prerequisite") is > 0 and var parent && !Has(91, parent) ||
                    tree["Consume"].Ids() is not [var currency, var amount] || currency != Cash || !Pay(amount)) return Bad();
                Unlock(91, node);
                Progress(8);
                return new JsonObject { ["nSkillId"] = node };
            case "DonoDuel_UpgradeLeaderSkill":
                var leader = req.U("nSkillId");
                if (Row(Root + "leaderskill", leader, "LeaderskillID") is not { } cfg ||
                    cfg["Condition"] is not JsonObject condition ||
                    !condition.All(entry => uint.TryParse(entry.Key, out var kind) && Unlocked(kind, entry.Value.Num()))) return Bad();
                if (Read(4) == leader) return new JsonObject { ["nSkillId"] = leader };
                Set(4, leader);
                Progress(5);
                return new JsonObject { ["nSkillId"] = leader };
            default: return Upgrade(api, req);
        }
    }

    private JsonObject Recycle(JsonObject req)
    {
        var ids = req["tbRecycle"].Ids();
        if (ids.Length is 0 or > 350 || ids.Distinct().Count() != ids.Length || Cash == 0 ||
            Param(15).Ids() is not [> 0 and var step, var multiplier]) return Bad();
        ulong total = 0;
        foreach (var id in ids)
        {
            if (Template(id) == 0 || (Read(Sid(id) + 1) & 1) != 0 || InTeam(id)) return Bad();
            var sid = Sid(id);
            var attrs = (ulong)Read(sid + 2) + Read(sid + 3) + Read(sid + 4);
            total += Param(13).U(Star(id).ToString()) + Param(14).U(Quality(id).ToString()) + attrs / step * multiplier;
        }
        if (total is 0 or > uint.MaxValue) return Bad();
        RemoveCards(ids);
        RewardGrant.GrantCash(p.Player, p.Sync, Cash, (uint)total);
        return new JsonObject { ["tbRecycle"] = req["tbRecycle"]?.DeepClone(),
            ["tbRecycleAward"] = new JsonObject { ["nCashType"] = Cash, ["nNum"] = (uint)total } };
    }

    private JsonObject Upgrade(string api, JsonObject req)
    {
        var id = req.U("nUniqueId");
        var template = Template(id);
        if (Hero(template) is not { } cfg) return Bad();
        var sid = Sid(id);
        var quality = Quality(id);
        var pos = req.U("nPos");
        var flags = Read(sid + 1);
        var skills = new[] { Read(sid + 5) >> 16, Read(sid + 5) & 65535, Read(sid + 6) >> 16 };
        switch (api)
        {
            case "DonoDuel_SetLock":
            case "DonoDuel_LockSkill":
                var bit = api == "DonoDuel_SetLock" ? 0u : req.U("nLockSkillPos");
                if (bit > 3 || api == "DonoDuel_LockSkill" && (bit == 0 || skills[bit - 1] == 0) ||
                    req["bLock"] is not JsonValue value || !value.TryGetValue<bool>(out var locked)) return Bad();
                Set(sid + 1, locked ? flags | (1u << (int)bit) : flags & ~(1u << (int)bit));
                break;
            case "DonoDuel_UpgradeQuality":
                var next = (quality + 1).ToString();
                if (quality == 0 || quality >= Param(16).At(0) ||
                    Param(3)?[next].Arrays().Any(rule => !Unlocked(rule.At(0), rule.At(1))) == true ||
                    !Pay(Param(2).U(next))) return Bad();
                Set(sid + 1, flags + 65536);
                Progress(4, template, 1);
                CheckCards();
                break;
            case "DonoDuel_UpgradeAttr":
                if (pos is < 1 or > 3) return Bad();
                var cap = cfg[new[] { "Attack", "Defense", "Health" }[pos - 1]].U(quality.ToString());
                var current = Read(sid + 1 + pos);
                var range = Param(pos == 1 ? 1u : 21 + pos).Arrays().FirstOrDefault(x => x.At(0) == quality);
                if (current >= cap || range.Ids() is not [_, var cost, > 0 and var min, var max] || min > max || !Pay(cost)) return Bad();
                Set(sid + 1 + pos, (uint)Math.Min(cap, current + Random.Shared.NextInt64(min, (long)max + 1)));
                break;
            case "DonoDuel_UpgradeStar":
                var target = req.U("nSourStar");
                var materials = req["tbMaterial"].Ids();
                if (target is < 2 or > 5 || Star(id) == 0 || target <= Star(id) || materials.Length is 0 or > 350 ||
                    materials.Distinct().Count() != materials.Length) return Bad();
                int[] units = [0, 1, 3, 9, 27, 81];
                var needed = units[target] - units[Star(id)];
                foreach (var other in materials)
                {
                    if (id == other || Template(other) != template || Star(other) == 0 || Star(other) >= target || InTeam(other) ||
                        (Read(Sid(other) + 1) & 1) != 0) return Bad();
                    needed -= units[Star(other)];
                }
                if (needed != 0) return Bad();
                RemoveCards(materials);
                Set(sid, (template << 16) | target);
                Progress(4, template, 2);
                CheckCards();
                break;
            case "DonoDuel_UpgradeSkill":
                var skill = req.U("nSkillId");
                if (pos == 0 && skill == 0 && req["bResetAll"]?.GetValueKind() == JsonValueKind.True)
                {
                    var locks = BitOperations.PopCount(flags & 14);
                    if (skills.Count(x => x != 0) <= locks || !Pay(Param(5).At(locks))) return Bad();
                    for (var i = 0; i < skills.Length; i++) if ((flags & (2 << i)) == 0) skills[i] = 0;
                }
                else
                {
                    if (pos is < 1 or > 3 || (flags & (1u << (int)pos)) != 0 || skills[pos - 1] != 0 || skills.Contains(skill) ||
                        Row(Root + "herocard_skill", skill, "SkillID") == null || cfg["SkillUnloked"].At((int)pos - 1) > Star(id)) return Bad();
                    skills[pos - 1] = skill;
                    Progress(7);
                }
                Set(sid + 5, skills[0] << 16 | skills[1]);
                Set(sid + 6, skills[2] << 16);
                break;
            default: return Bad();
        }
        return new JsonObject { ["nUniqueId"] = id };
    }
}
