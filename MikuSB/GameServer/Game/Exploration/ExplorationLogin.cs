using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Server.CallGS.Handlers.AlienDefense;
using MikuSB.GameServer.Server.CallGS.Handlers.DarkZone;
using MikuSB.GameServer.Server.CallGS.Handlers.Defend;
using MikuSB.GameServer.Server.CallGS.Handlers.Element;
using MikuSB.GameServer.Server.CallGS.Handlers.Repression;
using MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

namespace MikuSB.GameServer.Game.Exploration;

internal static class ExplorationLogin
{
    internal static void OnFishing(PlayerInstance player, NtfSyncPlayer sync, uint mapId)
    {
        var e = new Expedition(player, sync);
        DarkZoneActions.OnFishing(e, mapId);
        if (e.Get(128, 1) == 0 || Find("dlc/vircapture/captureregion", mapId, "MapId") is not { } region) return;
        ExplorationMissions.Record(e, 212, 1);
        if (region.U("Id") != CaptureBusiness.Island) return;
        ExplorationMissions.Record(e, 314, 1, CaptureBusiness.Island);
        CaptureTasks.Event(e, 21, 1, 1);
    }

    internal static bool RefreshDay(PlayerInstance player, NtfSyncPlayer sync)
    {
        var e = new Expedition(player, sync);
        ElementActions.Open(e);
        e.Index();
        RepressionActions.RefreshTickets(e);
        ExplorationMissions.Refresh(e);
        return e.Changed;
    }

    internal static bool Initialize(PlayerInstance player)
    {
        var e = new Expedition(player);
        var changed = false;
        var bag = player.InventoryManager.InventoryData.Items.Values.Where(i => i.ItemType == ItemTypeEnum.TYPE_MONSTER_CARD).ToArray();
        foreach (var item in bag) changed |= InitializeMonster(item);
        e.Set(128, 5, (uint)bag.Length);
        if (Latest("dlc/vircapture/timelist") is { } capture)
        {
            e.Set(128, 1, capture.U("Id"));
            e.Max(128, 3, 1);
        }
        if (Latest("dlc/vircapture/trial_timelist") is { } trial) e.Set(128, 6, trial.U("Id"));
        OfflineDlcHistory.Initialize(e);
        ElementActions.Open(e);
        AlienDefenseActions.Open(e);
        DefendActions.Open(e);
        if (e.Get(164, 1) == 0) e.Set(164, 1, Latest("farmwar/farmwarout").U("ID"));
        if (e.Get(31, 1) == 0) e.Set(31, 1, RepressionActions.Season(e));
        e.Index();
        RepressionActions.RefreshTickets(e);
        ExplorationMissions.Refresh(e);
        // Re-entering after choosing history is a login. Merely switching tabs is not.
        ExplorationMissions.Record(e, 11, 1, maximum: true);
        ExplorationMissions.Record(e, 204, e.Get(128, 3), maximum: true);
        ExplorationMissions.Record(e, 203, e.Get(128, 7), maximum: true);
        if (CaptureBusiness.MapSlot(e) is > 0 and var slot && e.Get(128, slot + 1) == CaptureBusiness.Island)
            CaptureTasks.Refresh(e);
        return changed || e.Changed;
    }

    private static readonly string[] AttributePools = ["AttackRandomId", "DefenseRandomId", "HealthRandomId"];

    // GMCommandRegister's three monster attributes are ID/Pos pairs. The positions index
    // AttributeList and LevelList together. In particular, pool 2 has one position, displaying rank 4.
    private static bool FillAttributes(JsonObject monster, uint[] affixes)
    {
        var changed = false;
        for (var i = 0; i < AttributePools.Length; i++)
        {
            if (affixes[2 * i] != 0 || affixes[2 * i + 1] != 0) continue;
            var id = monster[AttributePools[i]].At(0).U();
            var pool = Find("dlc/vircapture/attributepool", id, "Id");
            if (pool?["AttributeList"] is not JsonObject weights || pool["LevelList"] is not JsonArray levels ||
                weights.Count != levels.Count) continue;
            var pos = Weighted(weights.Select((entry, index) => ((uint)index + 1, entry.Value.U())));
            if (pos == 0) continue;
            affixes[i * 2] = id;
            affixes[i * 2 + 1] = pos;
            changed = true;
        }
        return changed;
    }

    internal static bool InitializeMonster(BaseGameItemInfo item)
    {
        var previous = item.MonsterAffixes;
        if (previous is { Count: > 0 and not 18 } ||
            previous is { Count: 18 } && previous[0] != 0 && previous[2] != 0 && previous[4] != 0 ||
            !GameData.MonsterCardData.TryGetValue(item.TemplateId, out var template))
            return false;
        var monster = Find("item/templates/monster_card", template.RikiId, "RikiId");
        if (monster == null) return false;
        var affixes = previous is { Count: 18 } ? previous.ToArray() : new uint[18];
        var filled = FillAttributes(monster, affixes);
        if (previous is { Count: 18 })
        {
            // Upgrade old 18-slot saves without changing paid skills, chips or existing rolls.
            if (filled) item.MonsterAffixes = [.. affixes];
            return filled;
        }
        var skillPool = Find("dlc/vircapture/skillpool", monster["SkillRandomId"].At(0).U(), "Id");
        var chipPool = Find("dlc/vircapture/chippool", monster["ChipRandomId"].At(0).U(), "Id");
        HashSet<uint> excluded = [];
        for (var i = 0; i < 3; i++)
        {
            var field = "RandomId" + (i + 1);
            var group = PoolKey(skillPool?[field]);
            if (group != 0)
            {
                var skills = Rows("dlc/vircapture/skilllist").Where(s => s["Group"].Numbers().Contains(group) &&
                    !excluded.Contains(s.U("MutexID"))).ToArray();
                if (skills.Length > 0)
                {
                    var skill = skills[Random.Shared.Next(skills.Length)];
                    excluded.Add(skill.U("MutexID"));
                    affixes[6 + 2 * i] = skill.U("Id");
                    affixes[7 + 2 * i] = 1;
                }
            }
            var chip = PoolKey(chipPool?[field]);
            if (chip == 0) continue;
            affixes[12 + 2 * i] = chip;
            affixes[13 + 2 * i] = 1;
        }
        item.MonsterAffixes = [.. affixes];
        return true;
    }

    private static uint PoolKey(JsonNode? pool) => pool is JsonObject map
        ? Weighted(map.Select(kv => (uint.TryParse(kv.Key, out var id) ? id : 0u, kv.Value.U()))) : 0;
}
