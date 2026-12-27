using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Rogue;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

internal sealed partial class Maze
{
    private const uint PartStart = 3105, ShowCapacity = 200, Capacity = 261;
    private const uint PartMask = 0x0fffffff;
    private static readonly Lazy<ILookup<uint, JsonObject>> BuffGroups =
        new(() => Rows(Root + "uav/uav_buff").ToLookup(r => r.U("GroupId")));

    private static uint GeneratePart(uint quality, uint[] types)
    {
        var options = Rows(Root + "uav/uav_part").Where(r => r.U("Quality") == quality &&
            (types.Length == 0 || types.Contains(r.U("Type")))).ToArray();
        if (options.Length == 0) return 0;
        var part = options[Random.Shared.Next(options.Length)];
        var buff = Pick(BuffGroups.Value[part.U("BuffGroupId")], b => b.U("Weight"));
        if (buff == null) return 0;
        uint value = 0;
        if (buff.U("Type") == 1)
        {
            var range = buff["ValueRange"]?.ToString().Split(['{', '}', ','], StringSplitOptions.RemoveEmptyEntries);
            if (range is not [_, var low, var high] || !int.TryParse(low, out var min) ||
                !int.TryParse(high, out var max) || min < 0 || max < min || max > 1023) return 0;
            value = (uint)Random.Shared.Next(min, max + 1);
        }
        return part.U("ID") | (buff.U("ID") << 6) | (value << 18);
    }

    private void UpdateCapacity()
    {
        uint count = 0, empty = Capacity;
        for (uint i = 0; i < Capacity; i++)
            if (Get(PartStart + i) != 0) count++;
            else empty = Math.Min(empty, i);
        Put(3103, empty);
        Put(3104, count);
    }

    private void DropParts(JsonObject[] waves, JsonArray parts)
    {
        if (Config("uav/uav", Get(3101)) == null || waves.Length == 0) return;
        // The client warns before a run at 200. The complete 261-slot range can hold the last batch.
        UpdateCapacity();
        if (Get(3104) >= ShowCapacity) return;
        var idx = Get(3103);
        foreach (var wave in waves)
        {
            if (wave["ComponentReward"] is not JsonArray { Count: 3 } rule) continue;
            var types = rule[1].Ids();
            for (var i = 0; i < rule[0].Num(); i++)
            {
                while (idx < Capacity && Get(PartStart + idx) != 0) idx++;
                if (idx == Capacity) break;
                var quality = Pick(rule[2].List().OfType<JsonArray>(), r => r.At(1).Num()).At(0).Num();
                var part = GeneratePart(quality, types);
                if (part == 0) continue;
                Put(PartStart + idx, part);
                parts.Add(idx++);
            }
        }
        UpdateCapacity();
    }

    private JsonNode Uav(string api, JsonNode? args)
    {
        if (Config("uav/uav", Get(3101)) is not { } drone) return Error("rogue3.massage_UavErrorTips4");
        var req = args as JsonObject ?? [];
        if (api.EndsWith("ChangeCore"))
        {
            var core = req.U("nCoreId");
            if (!drone["CoreList"].Ids().Contains(core) || Get(3102) == core) return Error("rogue3.massage_UavErrorTips5");
            Put(3102, core);
            return new JsonObject { ["nCoreId"] = core };
        }
        IndexGroup();
        JsonObject? Template(uint i) => i >= Capacity ? null : Config("uav/uav_part", Get(PartStart + i) & 63);
        if (api.EndsWith("Merge"))
        {
            var ids = args.List().Select(n => n.Num(uint.MaxValue)).ToArray();
            if (ids.Length != 4 || ids.Distinct().Count() != 4) return Error("rogue3.massage_UavErrorTips2");
            if (ids.Any(i => Template(i) == null)) return Error("rogue3.massage_UavErrorTips3");
            if (ids.Any(i => Get(PartStart + i) >> 28 != 0)) return Error("rogue3.massage_UavErrorTips6");
            var quality = Template(ids[0]).U("Quality");
            if (quality == 0 || ids.Any(i => Template(i).U("Quality") != quality))
                return Error("rogue3.massage_UavPartComposeQualityDiscrepancy");
            // ui.TxtTutorialRogueScore_modelTitle27_Des: four parts promote one grade, capped at High.
            var packed = GeneratePart(Math.Min(3, quality + 1), []);
            if (packed == 0) return Error();
            Put(PartStart + ids[0], packed);
            foreach (var id in ids.Skip(1)) Put(PartStart + id, 0);
            UpdateCapacity();
            return new JsonObject { ["nIdx"] = ids[0] };
        }
        var idx = req.U("nIdx", Capacity);
        var slot = req.U("nSlotIdx", 16);
        var type = Template(idx).U("Type");
        var max = drone["ComponentColumn"].List().Where(row => row.At(1).Num() == type).Sum(row => row.At(2).Num());
        if (type == 0 || slot > max || Get(PartStart + idx) >> 28 == slot) return Error("rogue3.massage_UavErrorTips7");
        uint? occupied = null;
        if (slot > 0)
            for (uint i = 0; i < Capacity; i++)
                if (Get(PartStart + i) >> 28 == slot && Template(i).U("Type") == type) { occupied = i; break; }
        if (occupied != (req["nReplaceIdx"] == null ? null : req.U("nReplaceIdx", Capacity)))
            return Error("rogue3.massage_UavErrorTips6");
        if (occupied is { } old) Put(PartStart + old, Get(PartStart + old) & PartMask);
        Put(PartStart + idx, (Get(PartStart + idx) & PartMask) | (slot << 28));
        return req.DeepClone();
    }
}
