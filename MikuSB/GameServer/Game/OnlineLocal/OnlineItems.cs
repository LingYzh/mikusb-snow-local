using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Game.OnlineLocal;

internal static class OnlineItems
{
    internal const string Chips = "online/AssaultOps/assaultops_chips";
    internal const string Buffs = "online/SpeedScore/buff";
    internal const string SpeedPeriods = "online/SpeedScore/timelist";

    internal static uint ChipLevel(OnlineState p, uint id) =>
        id == 0 ? 0 : p.Get(183, 101 + (id - 1) / 3) >> (int)((id - 1) % 3 * 10) & 1023;

    private static void SetChip(OnlineState p, uint id, uint quality)
    {
        var sid = 101 + (id - 1) / 3;
        var shift = (int)((id - 1) % 3 * 10);
        p.Set(183, sid, (p.Get(183, sid) & ~(1023u << shift)) | quality << shift);
    }

    internal static void Initialize(OnlineState p)
    {
        var season = Row(OnlineLogin.Seasons, p.Get(183, 3));
        if (season != null)
            foreach (var id in Numbers(season["NewChips"]))
                if (Row(Chips, id).Number("SlotType") is >= 1 and <= 3 && ChipLevel(p, id) == 0)
                    SetChip(p, id, 1);

        var latest = Rows("online/online").Where(r => r.Number("Type") == 12)
            .MaxBy(r => r["CustomData"].At(0));
        if (latest != null && Row(SpeedPeriods, latest["CustomData"].At(0), "ID") is { } period)
        {
            p.Index(176);
            foreach (var id in Numbers(period["DefaultBuffList"]))
                if (Row(Buffs, id, "ID").Number("Type") > 0) p.Fill(176, 100 + id, 1);
        }
    }

    private static int Pick(uint[] weights)
    {
        var weight = weights.Sum(v => (long)v);
        if (weight <= 0) return -1;
        var roll = Random.Shared.NextInt64(weight);
        for (var i = 0; i < weights.Length; i++)
            if ((roll -= weights[i]) < 0) return i;
        return -1;
    }

    internal static bool CanOpen(OtherItemExcel item) => item.LuaType switch
    {
        "assaultops_chip_item" => item.UseMode == 1 && item.Param2 > 0 &&
            Row(Chips, item.Param1).Number("MaxQuality") >= item.Param2,
        "assaultops_chip_box" => item.UseMode == 1 && item.Param1 > 0 &&
            Rows("online/AssaultOps/assaultops_chipsrandom").Any(r => r.Number("Id") == item.Param2 &&
                r.Number("ChipsWeight") > 0 && Numbers(r["QualityWeight"]) is { Length: > 0 } weights &&
                weights.Any(w => w > 0) && weights.Length <= Row(Chips, r.Number("ChipsId")).Number("MaxQuality")),
        "speedscore_buff_box" => item.UseMode == 1 &&
            Row("online/SpeedScore/buffbox", item.Param1, "ID") is { } box && box.Number("BuffAmount") > 0 &&
            Rows("online/SpeedScore/buffgroup").Any(r => r.Number("ID") == box.Number("BuffGroupID") &&
                r.Number("Weight") > 0 && Row(Buffs, r.Number("BuffID"), "ID").Number("MaxLevel") > 0),
        _ => true
    };

    internal static bool TryGrant(PlayerInstance player, NtfSyncPlayer sync, OtherItemExcel template, uint count)
    {
        if (template.UseMode != 1 || count == 0 ||
            template.LuaType is not ("assaultops_chip_item" or "assaultops_chip_box" or "speedscore_buff_box"))
            return false;
        var p = new OnlineState(player, sync);
        if (template.LuaType == "speedscore_buff_box")
        {
            if (Row("online/SpeedScore/buffbox", template.Param1, "ID") is not { } box ||
                box.Number("BuffAmount") == 0) return false;
            var options = Rows("online/SpeedScore/buffgroup").Where(r =>
                r.Number("ID") == box.Number("BuffGroupID") && r.Number("Weight") > 0 &&
                Row(Buffs, r.Number("BuffID"), "ID").Number("MaxLevel") > 0).ToArray();
            if (options.Length == 0) return false;
            var weights = options.Select(r => r.Number("Weight")).ToArray();
            p.Index(176);
            for (ulong i = 0; i < (ulong)count * box.Number("BuffAmount"); i++)
            {
                var id = options[Pick(weights)].Number("BuffID");
                var cap = Row(Buffs, id, "ID").Number("MaxLevel");
                if (p.Get(176, 100 + id) < cap) p.Add(176, 100 + id);
            }
        }
        else
        {
            p.Index(183);
            if (template.LuaType == "assaultops_chip_item")
            {
                if (Row(Chips, template.Param1) is not { } chip || template.Param2 == 0 ||
                    template.Param2 > chip.Number("MaxQuality")) return false;
                GrantChip(p, chip, template.Param2, count);
            }
            else
            {
                var pool = Rows("online/AssaultOps/assaultops_chipsrandom")
                    .Where(r => r.Number("Id") == template.Param2 && r.Number("ChipsWeight") > 0)
                    .Select(r => (Chip: Row(Chips, r.Number("ChipsId")), Weight: r.Number("ChipsWeight"),
                        Quality: Numbers(r["QualityWeight"])))
                    .Where(r => r.Chip != null && r.Quality.Length <= r.Chip.Number("MaxQuality")
                        && r.Quality.Any(w => w != 0)).ToArray();
                if (pool.Length == 0 || template.Param1 == 0) return false;
                var weights = pool.Select(r => r.Weight).ToArray();
                for (ulong i = 0; i < (ulong)count * template.Param1; i++)
                {
                    var option = pool[Pick(weights)];
                    GrantChip(p, option.Chip!, (uint)(1 + Pick(option.Quality)), 1);
                }
            }
            CheckProgress(p);
        }
        // The enclosing grant or shop transaction owns persistence.
        return true;
    }

    private static void GrantChip(OnlineState p, JsonObject chip, uint quality, uint count)
    {
        var id = chip.Number("Id");
        if (ChipLevel(p, id) < quality)
        {
            SetChip(p, id, quality);
            count--;
        }
        if (count == 0 || chip["DecomposeCoin"] is not JsonArray { Count: 2 } coin) return;
        var price = coin[1].At((int)quality - 1);
        RewardGrant.GrantCash(p.Player, p.Sync, coin.At(0), (uint)Math.Min(uint.MaxValue, (ulong)price * count));
    }

    internal static uint PassLevel(OnlineState p, uint id)
    {
        if (id == 0 || id > p.Get(184, 2) || Row(OnlineLogin.AssaultPass, id) is not { } pass ||
            pass.Number("ExpStep") == 0 || (p.Get(184, 12 + (id - 1) * 2) & 1) == 0) return 0;
        return Math.Min(pass.Number("MaxLevel"), p.Get(184, 11 + (id - 1) * 2) / pass.Number("ExpStep"));
    }

    internal static uint TotalLevels(OnlineState p) =>
        (uint)Rows(OnlineLogin.AssaultPass).Sum(row => (long)PassLevel(p, row.Number("Id")));

    internal static bool BranchUnlocked(uint level, uint pos) =>
        Row("online/AssaultOps/assaultops_parameter", 1)?["ParameterValue"].At((int)pos - 5)
            is > 0 and var needed && level >= needed;

    internal static void RecordSpend(PlayerInstance player, NtfSyncPlayer sync, uint amount)
    {
        var p = new OnlineState(player, sync);
        if (amount == 0 || Row(OnlineLogin.Seasons, p.Get(183, 3)) is not { } season) return;
        p.Index(7);
        foreach (var id in Tasks(season, "AccumulateQuest"))
            if (OnlineRewards.Quest(id) is { } quest && quest.Number("Type") == 4 && quest["Param"].At(0) == 62)
                OnlineRewards.Progress(p, quest, (uint)Math.Min(uint.MaxValue, (p.Get(7, id) >> 1) + (ulong)amount));
    }

    internal static void WeaponProgress(OnlineState p)
    {
        if (Row(OnlineLogin.CombinedPass, p.Get(138, 41)) is not { } period || period.Number("Type") != 8) return;
        uint owned = 0, maxed = 0;
        p.Index(140);
        foreach (var weapon in Rows("dlc/ForbidZone/forbidzone_weapon_list"))
        {
            var id = weapon.Number("Id");
            var packed = p.Get(140, 100 + id);
            var level = packed >> 16;
            if ((packed & 0xffff) != id || level == 0 || level > weapon.Number("MaxLevel")) continue;
            owned++;
            // Level three and its alternative branch both count as fully upgraded.
            if (level >= Math.Min(3, weapon.Number("MaxLevel"))) maxed++;
        }
        p.Index(7);
        foreach (var id in Tasks(period, "Weekly", "Daily", "Normal"))
        {
            if (OnlineRewards.Quest(id) is not { } quest) continue;
            if (quest.Number("Type") == 233) OnlineRewards.Progress(p, quest, owned);
            if (quest.Number("Type") == 234) OnlineRewards.Progress(p, quest, maxed);
        }
    }

    internal static void CheckProgress(OnlineState p)
    {
        if (Row(OnlineLogin.Seasons, p.Get(183, 3)) is not { } season) return;
        p.Index(183);
        p.Index(7);
        var formation = p.Get(183, 2);
        var levels = TotalLevels(p);
        // Old saves may contain obsolete slots or impossible qualities. Count exactly
        // the distinct chips this formation could equip, without modifying the save.
        uint Quality(JsonObject chip)
        {
            var value = ChipLevel(p, chip.Number("Id"));
            return value <= chip.Number("MaxQuality") ? value : 0;
        }
        var equipped = new Dictionary<uint, uint>(7);
        if (formation is >= 1 and <= 3)
        {
            for (uint pos = 4; pos <= 10; pos++)
            {
                if (pos > 4 && !BranchUnlocked(levels, pos)) continue;
                var packed = p.Get(183, 11 + (formation - 1) * 10 + (pos - 1) / 2);
                var item = packed >> (int)((pos - 1) % 2 * 16) & 0xffff;
                if (Row(Chips, item) is { } chip && chip.Number("SlotType") == (pos == 4 ? 2 : 3))
                    equipped[item] = Quality(chip);
            }
        }
        foreach (var id in Tasks(season, "AccumulateQuest"))
        {
            if (OnlineRewards.Quest(id) is not { } quest) continue;
            var param = quest["Param"].At(0);
            uint progress = quest.Number("Type") switch
            {
                407 => (uint)Rows(Chips).Count(r => Quality(r) >= param),
                408 => PassLevel(p, param),
                409 => levels,
                410 => (uint)equipped.Values.Count(value => value >= param),
                _ => 0
            };
            if (progress > 0) OnlineRewards.Progress(p, quest, progress);
        }
    }
}
