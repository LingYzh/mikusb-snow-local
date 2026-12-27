using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;
using static MikuSB.GameServer.Server.CallGS.Handlers.VirCapture.CaptureBusiness;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCaptureTask_DoCheckCostTask")]
[CallGSApi("VirCaptureTask_DoRandom")]
[CallGSApi("VirCaptureTask_DoGiveUp")]
[CallGSApi("VirCaptureTask_DoSomething")]
[CallGSApi("VirCaptureTask_GetReward")]
internal sealed class CaptureTasks : ExplorationAction
{
    private const string File = Dir + "vircapture_task";
    private static readonly ExplorationCache<ILookup<uint, JsonObject>> ByType = new(() =>
        Rows(File).ToLookup(x => x.U("Type")));
    private static readonly ExplorationCache<ILookup<(uint, uint), JsonObject>> Points = new(() => ByType.Value[18]
        .ToLookup(x => (x["Param"].At(0).U(), x["Param"].At(1).U())));
    private static bool Paid(Expedition e, uint id) => (e.Get(Tasks, id) & 1) != 0;
    private static uint Wish(JsonObject task) => task["Condition"].U("34");
    private static bool Eligible(Expedition e, JsonObject task) =>
        !Paid(e, task.U("ID")) && task["PreID"].Numbers().All(id => Paid(e, id)) &&
        (task.U("BigType") != 6 || Slot(e, task.U("ID")) != 0) &&
        (Wish(task) is not (> 0 and var id) || e.Get(HouseStoryProgress.Wish, 1) != 0 &&
            new HouseStoryProgress(e.Player, e.Sync, HouseStoryProgress.Wish).CanAdvanceWish(id));

    internal static JsonObject? WishPoint(uint map, uint point) =>
        Points.Value[(map, point)].FirstOrDefault(task => Wish(task) != 0);

    internal static bool CanSavePoint(Expedition e, uint map, uint point) =>
        WishPoint(map, point) is not { } task || Eligible(e, task);

    // Older saves may have set a map bit before the corresponding wish task was available.
    // Restore only its progress. The house owns the story completion and reward flags.
    internal static bool RestoreWish(Expedition e, uint id)
    {
        if (id == 0 || !new HouseStoryProgress(e.Player, e.Sync, HouseStoryProgress.Wish).CanAdvanceWish(id))
            return false;
        foreach (var task in ByType.Value[18])
        {
            if (Wish(task) != id) continue;
            if (Paid(e, task.U("ID")))
            {
                if (task["ActivityFinish"].Numbers() is [1, var finish] && finish == id) return true;
                continue;
            }
            if (task["Param"].Numbers() is not [var map, var point] ||
                point is <= VirCaptureStateHelper.MaxPatrolPoint or > VirCaptureStateHelper.MaxOtherPoint) continue;
            var slot = VirCaptureStateHelper.FindOrAllocateMapSlot(e.Player, map);
            if (slot == 0 || e.Get(128, slot + VirCaptureStateHelper.OffMapId) != map) continue;
            var relative = point - VirCaptureStateHelper.MaxPatrolPoint;
            var word = e.Get(128, slot + VirCaptureStateHelper.OffOtherStart + relative / 30);
            if ((word & (1u << (int)(relative % 30))) != 0) Progress(e, task, 1);
        }
        foreach (var task in ByType.Value[15])
            if (Wish(task) == id) Progress(e, task, (uint)task["Param"].Numbers().Count(n => Paid(e, n)));
        return false;
    }

    private static uint Slot(Expedition e, uint id)
    {
        if (id != 0)
            for (uint i = 10; i < 20; i++)
                if (e.Get(Tasks, i) == id) return i;
        return 0;
    }

    private static void Progress(Expedition e, JsonObject task, uint n, bool add = false)
    {
        var id = task.U("ID");
        if (n == 0 || !Eligible(e, task)) return;
        var value = Math.Min(task.U("CheckValue"), (ulong)n + (add ? e.Get(Tasks, id) >> 1 : 0));
        e.Max(Tasks, id, (uint)value << 1);
    }

    internal static void Point(Expedition e, uint map, uint point)
    {
        foreach (var task in Points.Value[(map, point)]) Progress(e, task, 1);
    }

    internal static void Event(Expedition e, uint type, uint key, uint n)
    {
        foreach (var task in ByType.Value[type])
            if (task["Param"].At(0).U() == key) Progress(e, task, n, true);
    }

    internal static void Operated(Expedition e, IReadOnlyDictionary<uint, uint> quality)
    {
        Event(e, 12, Island, 1);
        foreach (var task in ByType.Value[19])
        {
            var parameters = task["Param"].Numbers();
            if (parameters is [var building, var level, var required] &&
                e.Get(Build, B(building) + 1) >= Math.Max(level, 1u) && quality.GetValueOrDefault(building) >= required)
                Progress(e, task, 1, true);
        }
    }

    internal static void Refresh(Expedition e)
    {
        var staff = Rows(Dir + "vircapture_staff").Select(x => e.Get(Staff, S(x.U("Id")) + 1)).ToArray();
        var buildings = Rows(Dir + "building");
        ExplorationMissions.Buildings(e, Island, buildings);
        var count = (uint)staff.Count(rank => rank > 0);
        ExplorationMissions.Record(e, 310, count, maximum: true);
        foreach (var type in new uint[] { 2, 5, 6, 7, 15, 16, 26, 29, 30 })
        foreach (var task in ByType.Value[type])
        {
            if (!Eligible(e, task)) continue;
            var a = task["Param"].Numbers();
            var key = a.FirstOrDefault();
            uint value = type switch
            {
                2 or 16 => e.Get(Build, B(key) + 1),
                5 => IslandLevel(e),
                6 => count,
                7 or 15 => (uint)a.Count(id => Paid(e, id)),
                26 when a.Length == 3 => (uint)buildings.Count(x => x.U("MapID") == key &&
                    x.U("Area") == a[1] && e.Get(Build, B(x.U("ID")) + 1) >= a[2]),
                // BluePrintIsland/Subtask4_4_1 and TxtBuildAreaComplete refer to every building
                // in this area reaching its own max level (#BuildLevel in PalConfig).
                29 when a.Length == 2 => (uint)buildings.Count(x => x.U("MapID") == key &&
                    x.U("Area") == a[1] && x["BuildLevel"] is JsonArray { Count: > 0 } levels &&
                    e.Get(Build, B(x.U("ID")) + 1) >= levels.Count),
                30 => (uint)staff.Count(rank => rank >= key),
                _ => 0
            };
            Progress(e, task, value);
        }
    }

    private static JsonObject Error() => new() { ["sError"] = "error.condition_limit", ["sErr"] = "error.condition_limit" };

    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        e.Index();
        var map = p.U("nMapId");
        if (api is "VirCaptureTask_DoRandom" or "VirCaptureTask_DoCheckCostTask")
        {
            if (map != Island || IslandLevel(e) == 0 || Find(Dir + "operating_data", map, "Mapid") is not { } op) return Error();
            var level = IslandLevel(e);
            uint slot = 10, quest;
            if (api == "VirCaptureTask_DoCheckCostTask")
            {
                if (e.Get(Tasks, slot) != 0 || Revenue(e, op) > 0) return Error();
                quest = op["TaskID"].At((int)level - 1).U();
            }
            else
            {
                var settings = Find("dlc/vircapture/captureregion", map, "Id")?["RandomQuestMax"];
                var max = Math.Min(settings.At(1).U(), 9);
                for (slot = 11; slot <= 10 + max && e.Get(Tasks, slot) != 0; slot++) { }
                if (slot > 10 + max) return Error();
                quest = Weighted(Rows(Dir + "questpool").Where(x => x.U("PoolID") == settings.At(0).U() &&
                    x.U("MapID") == map && Slot(e, x.U("RandomQuest")) == 0)
                    .Select(x => (x.U("RandomQuest"), x.U("Level" + level))));
            }
            if (Find(File, quest) is not { } cfg || !cfg["PreID"].Numbers().All(id => Paid(e, id))) return Error();
            e.Set(Tasks, slot, quest);
            e.Set(Tasks, quest, 0);
            return new JsonObject { ["nMapId"] = map, ["nMissionId"] = quest };
        }

        var id = p.U(api switch
        {
            "VirCaptureTask_DoGiveUp" => "nMissionId",
            "VirCaptureTask_DoSomething" => "nCheckTaskId",
            _ => "nId"
        });
        var row = Find(File, id);
        if (row == null || !Eligible(e, row)) return Error();
        var pos = Slot(e, id);
        var result = new JsonObject { ["nId"] = id, ["nMapId"] = map, ["nTaskId"] = id };
        if (api == "VirCaptureTask_DoGiveUp")
        {
            if (map != Island || pos < 11 || row.U("GiveUp") != 1) return Error();
            e.Set(Tasks, pos, 0);
            e.Set(Tasks, id, 0);
            return result;
        }
        if (api == "VirCaptureTask_DoSomething")
        {
            var type = p.U("nType");
            var a = row["Param"].Numbers();
            if (type is not (8 or 9 or 10 or 23 or 24) || row.U("Type") != type ||
                a.Length < 2 || a[0] != map || type is 9 or 23 or 24 && p.U("nTaskId") != a[1] ||
                (e.Get(Tasks, id) >> 1) >= row.U("CheckValue")) return Error();
            if (type == 23)
            {
                if (a.Length < 4 || !RewardGrant.TryConsumeCash(e.Player, e.Sync, a[2], a[3])) return Error();
                Event(e, 20, a[2], a[3]);
            }
            Progress(e, row, 1, true);
            return result;
        }
        if (row.U("CheckValue") == 0 || (e.Get(Tasks, id) >> 1) < row.U("CheckValue")) return Error();
        if (row["ActivityFinish"].Numbers() is [1, var wish])
        {
            var story = new HouseStoryProgress(e.Player, e.Sync, HouseStoryProgress.Wish);
            if (wish == 0 || Wish(row) != wish || await story.Advance(wish, false) == null) return Error();
        }
        var awards = row["Rewards"] is JsonObject obj
            ? obj.Select(kv => new uint[] { uint.TryParse(kv.Key, out var k) ? k : 0, kv.Value.U() }).ToArray()
            : row["Rewards"].Values().Select(x => x.Numbers()).ToArray();
        foreach (var a in awards)
        {
            switch (a)
            {
                case [1, _, _, _, _, _]:
                    result["tbRewards"] = await e.Grant([a[1..]]);
                    break;
                case [2, Island, var buff]:
                    if (Buff(buff).U("Buff_object") != 3) return Error();
                    uint slot = 0;
                    for (uint index = 1011; index <= 1030; index++)
                    {
                        var current = e.Get(Build, index) & 65535;
                        if (current == buff) { slot = index; break; }
                        if (slot == 0 && current == 0) slot = index;
                    }
                    if (slot == 0) return Error();
                    e.Set(Build, slot, buff); // High half counts operations used, starting at zero.
                    break;
                case [3, Island, var add]:
                    if (IslandLevel(e) == 0 || IslandLevel(e) + add > 5) return Error();
                    e.Add(128, MapSlot(e) + 8, add);
                    e.Set(Build, 1003, 0);
                    ExplorationMissions.Record(e, 309, IslandLevel(e), Island, true);
                    break;
                case [4, var staff]:
                    if (Find(Dir + "vircapture_staff", staff, "Id") == null) return Error();
                    e.Max(Staff, S(staff) + 1, 1);
                    break;
                default: return Error();
            }
        }
        e.Set(Tasks, id, e.Get(Tasks, id) | 1);
        if (row.U("Type") == 15 && Wish(row) is > 0 and var groupWish)
            RestoreWish(e, groupWish);
        if (pos != 0) e.Set(Tasks, pos, 0);
        Event(e, 27, row.U("BigType"), 1);
        Refresh(e);
        return result;
    }
}
