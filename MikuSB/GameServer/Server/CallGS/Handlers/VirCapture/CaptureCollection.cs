using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;
using MikuSB.Enums.Item;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCapture_ChangeBagRedFlag")]
[CallGSApi("VirCapture_GachaMonster")]
[CallGSApi("VirCapture_GetRikiAward")]
[CallGSApi("VirCapture_SetLock")]
[CallGSApi("VirCapture_SwitchDayNight")]
[CallGSApi("VirCapture_UpgradeLevel")]
internal sealed class CaptureCollection : ExplorationAction
{
    private const uint Group = 128;
    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        switch (api)
        {
            case "VirCapture_ChangeBagRedFlag":
                if (!p.ContainsKey("bFlag")) return Bad();
                e.Set(Group, 4, p["bFlag"].Yes() ? 1u : 0);
                return new JsonObject();
            case "VirCapture_SwitchDayNight":
                var map = p.U("nMapId");
                var row = Find("dlc/vircapture/captureregion", map, "Id");
                var slot = VirCaptureStateHelper.FindOrAllocateMapSlot(e.Player, map);
                if (row?["LightSwitchCondition"] is not JsonObject gate || gate.U("20") > e.Get(Group, 3) || slot == 0)
                    return Bad("error.condition_limit");
                VirCaptureStateHelper.EnsureBaseMapState(e.Player, map, e.Sync);
                e.Set(Group, slot + 7, e.Get(Group, slot + 7) == 1 ? 2u : 1);
                return new JsonObject { ["nMapId"] = map };
            case "VirCapture_GetRikiAward":
                if (e.Get(Group, 1) == 0 || p.U("nId") != e.Get(Group, 1)) return Bad();
                e.Index();
                var count = GameData.MonsterCardData.Values.Count(x => e.Get(135, x.RikiId) != 0);
                var result = new JsonArray();
                foreach (var id in p["tbIdList"].Numbers().Distinct())
                {
                    var cfg = Find("dlc/vircapture/rikiawardlist", id, "Id");
                    var sid = 121 + id / 30;
                    var bit = 1u << (int)(id % 30);
                    if (cfg == null || sid > 140 || cfg.U("Point") > count || (e.Get(Group, sid) & bit) != 0) continue;
                    var awards = cfg["Rewards"].Items();
                    if (awards.Length == 0) continue;
                    e.Set(Group, sid, e.Get(Group, sid) | bit);
                    result.Add(await e.Grant(awards));
                }
                return new JsonObject { ["tbAwardList"] = result };
            case "VirCapture_GachaMonster": return await Draw(e, p["bTen"].Yes() ? 10u : 1);
        }

        var locking = api == "VirCapture_SetLock";
        var item = e.Player.InventoryManager.GetNormalItem(p.U(locking ? "MonsterId" : "nId"));
        if (item == null || item.ItemType != ItemTypeEnum.TYPE_MONSTER_CARD) return Bad();
        if (locking)
        {
            if (!p.ContainsKey("bLock")) return Bad();
            if (p["bLock"].Yes()) item.Flag |= ItemFlagEnum.FLAG_LOCK;
            else item.Flag &= ~ItemFlagEnum.FLAG_LOCK;
        }
        else
        {
            var id = p.U("nSkillId");
            var skill = Find("dlc/vircapture/skilllist", id, "Id");
            if (skill == null || item.MonsterAffixes is not { Count: 18 } affixes) return Bad();
            var i = Array.FindIndex(new[] { 6, 8, 10 }, n => affixes[n] == id);
            if (i < 0) return Bad();
            var offset = 7 + i * 2;
            var level = affixes[offset];
            var costs = Find("dlc/vircapture/skillcost", skill.U("CostId"), "Id");
            if (level == 0 || level >= skill.U("MaxLevel") || costs == null) return Bad();
            if (!e.SpendItems(costs["Level" + level].Items())) return Bad("tip.not_material");
            affixes[offset]++;
            ExplorationMissions.Record(e, 213, 1);
        }
        e.Sync.Items.Add(item.ToProto());
        return new JsonObject { ["nId"] = item.UniqueId, ["nSkillId"] = p.U("nSkillId") };
    }

    private static async Task<JsonObject> Draw(Expedition e, uint number)
    {
        var act = Find("dlc/vircapture/timelist", e.Get(Group, 1), "Id");
        var pool = Latest("dlc/vircapture/gachapool");
        var level = Find("dlc/vircapture/levellist", e.Get(Group, 3), "Level");
        var inventory = e.Player.InventoryManager.InventoryData;
        var owned = inventory.Items.Values.Count(i => i.ItemType == ItemTypeEnum.TYPE_MONSTER_CARD);
        if (pool == null || pool["PoolFile"]?.ToString() != "pool01" || level == null ||
            level.U("Level") < pool["Condition"].U("20") || act == null) return Bad("error.condition_limit");
        if (owned + number > act.U("BagLimit")) return Bad("vircapture.vircapture_base22");
        var cost = pool["Cost"].Numbers();
        if (cost.Length != 5) return Bad();
        cost[4] *= number;
        var options = Rows("dlc/vircapture/pool/pool01").Select(r =>
            (Card: GameData.MonsterCardData.GetValueOrDefault(GameResourceTemplateId.FromGdpl(r["GDPL"].Numbers())),
             Weight: r.U("Weight"))).Where(x => x.Card != null && x.Weight > 0).ToArray();
        var chosen = new List<uint[]>();
        e.Index();
        var unlocked = options.Where(x => e.Get(135, x.Card!.RikiId) > 0).Select(x => x.Card!.RikiId).ToHashSet();
        for (int i = 0; i < number; i++)
        {
            var color = Weighted([(3, level.U("BlueRate")), (4, level.U("PurpleRate")), (5, level.U("GoldRate"))]);
            var sameColor = options.Where(x => x.Card!.Color == color).ToArray();
            if (sameColor.Length == 0) return Bad();
            var known = Weighted([(1, pool.U("UnlockWeight")), (0, pool.U("LockWeight"))]) != 0;
            var candidates = sameColor.Where(x => unlocked.Contains(x.Card!.RikiId) == known).ToArray();
            if (candidates.Length == 0) candidates = sameColor;
            var riki = Weighted(candidates.Select(x => (x.Card!.RikiId, x.Weight)));
            var card = candidates.First(x => x.Card!.RikiId == riki).Card!;
            unlocked.Add(riki);
            chosen.Add([card.Genre, card.Detail, card.Particular, card.Level, 1]);
        }
        if (!e.SpendItems([cost])) return Bad("tip.not_material");
        foreach (var item in chosen)
        {
            var monster = await e.Player.InventoryManager.AddMonsterCardItem(item[1], item[2], item[3], sendPacket: false);
            ExplorationLogin.InitializeMonster(monster!);
            e.Sync.Items.Add(monster!.ToProto());
            e.Add(135, GameData.MonsterCardData[monster.TemplateId].RikiId, 1);
        }
        ExplorationMissions.Record(e, 215, number);
        e.Set(Group, 4, 1);
        e.Set(Group, 5, (uint)owned + number);
        return new JsonObject { ["tbAwardList"] = RewardGrant.ToAwardArray(chosen) };
    }
}
