using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.House;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class OfflineHouse
{
    private const uint ArcadeSeed = 18001;
    private const uint ArcadeExp = 18002;
    private const uint ArcadeClaim = 18003;
    private const uint ArcadeScore = 18004;
    private const uint EndlessMask = 18005;
    private const uint ArcadeSolo = 18010;
    private const uint ArcadeCondition = 18036;

    public void RestoreMiniGameProgress()
    {
        // Older saves already contain game stats, even when the separate achievement flags are missing.
        RecordWaterGunAchievements();
        RecordArcadeAchievements(null);
    }

    public uint BeginArcade()
    {
        var seed = (uint)Random.Shared.Next(1, 1_000_000_000);
        if (seed == (Read(ArcadeSeed) & 0x7fffffff))
            seed++;
        Set(ArcadeSeed, seed);
        return seed;
    }

    public uint? FinishArcade(JsonObject request)
    {
        var seed = HouseJson.UInt(request["nSeed"]);
        var previous = Read(ArcadeSeed);
        if (sync == null || seed is 0 or >= 0x80000000 || (previous & 0x7fffffff) != seed)
            return null;
        // The client resends the same request after reconnect. Return the original XP without applying it again.
        if (previous != seed)
            return player.Data.Attrs.FirstOrDefault(a => a.Gid == GameReceipts && a.Sid == 10)?.Val ?? 0;

        var mode = HouseJson.UInt(request["nModeType"]);
        var rounds = HouseJson.UInt(request["nFinishRound"], uint.MaxValue);
        var score = HouseJson.UInt(request["nMaxScore"]);
        var girls = (request["tbGirlDataList"] as JsonArray)?.Select(x => HouseJson.UInt(x)).Distinct().ToArray() ?? [];
        if (!GameData.ArcadeExperience.TryGetValue(mode, out var xp) || rounds > ushort.MaxValue ||
            girls.Any(girl => !GameData.ArcadeGirls.ContainsKey(girl)) || mode != 3 && girls.Length == 0 ||
            mode == 1 && (girls.Length != 1 || rounds > GameData.ArcadeGirls[girls[0]].Turns))
            return null;

        var selected = girls.FirstOrDefault();
        if (mode == 1)
        {
            var best = Math.Max(Read(ArcadeSolo + selected), rounds);
            Set(ArcadeSolo + selected, best);
            if (best >= GameData.ArcadeGirls[selected].ChallengeUnlock)
                Set(EndlessMask, Read(EndlessMask) | (1u << (int)selected));
        }
        if (mode == 2)
        {
            Set(ArcadeScore, Math.Max(Read(ArcadeScore), score));
            foreach (var girl in girls)
                Set(EndlessMask, Read(EndlessMask) | (1u << (int)girl));
        }
        if (request["tbConditionVal"] is JsonArray conditions)
        {
            foreach (var row in conditions.OfType<JsonArray>())
            {
                if (row.Count < 2 || HouseJson.UInt(row[0]) is not (> 0 and <= 9))
                    continue;
                var id = HouseJson.UInt(row[0]);
                var value = HouseJson.UInt(row[1]);
                var old = Read(ArcadeCondition + id);
                Set(ArcadeCondition + id, id == 2 ? Math.Max(old, value) : (uint)Math.Min(uint.MaxValue, (ulong)old + value));
            }
        }
        if (request["tbPropUse"] is JsonArray uses && uses.Count > 0)
            RecordArcadeProps(uses);

        var factor = 1m;
        if (player.CharacterManager.CharacterData.Characters.Any(c => c.Expiration == 0 && ((c.TemplateId >> 16) & 0xffff) == selected))
            factor += xp.ExpAddRole;
        if (GameData.ArcadeSkins.TryGetValue(selected, out var skin) &&
            player.InventoryManager.InventoryData.Skins.Values.Any(s => s.TemplateId == skin))
            factor += xp.ExpAddSkin;
        var added = (uint)Math.Min(uint.MaxValue - Read(ArcadeExp), rounds * (decimal)xp.TurnExp * factor);
        Set(ArcadeExp, Read(ArcadeExp) + added);
        RecordArcadeAchievements(request["tbAchvParam"] as JsonObject);
        RewardGrant.GetOrCreateAttr(player, GameReceipts, 10).Val = added;
        Set(ArcadeSeed, seed | 0x80000000);
        return added;
    }

    private void RecordArcadeProps(JsonArray uses)
    {
        var slots = new Dictionary<uint, uint>();
        var free = new Queue<uint>();
        for (uint sid = 18056; sid <= 18200; sid++)
        {
            var value = Read(sid);
            if (value == 0) free.Enqueue(sid);
            else slots[value & 0xffff] = sid;
        }
        foreach (var row in uses.OfType<JsonArray>())
        {
            if (row.Count < 3)
                continue;
            var type = HouseJson.UInt(row[0]);
            var id = HouseJson.UInt(row[1]);
            var count = HouseJson.UInt(row[2]);
            if (type is 0 or > 7 || id > byte.MaxValue || count == 0)
                continue;
            var key = type | id << 8;
            if (!slots.TryGetValue(key, out var sid) && !free.TryDequeue(out sid))
                continue;
            slots[key] = sid;
            var total = (uint)Math.Min(ushort.MaxValue, (Read(sid) >> 16) + (ulong)count);
            Set(sid, key | total << 16);
        }
    }

    private void RecordArcadeAchievements(JsonObject? data)
    {
        uint Field(string key) => HouseJson.UInt(data?[key]);
        foreach (var (id, type) in GameData.ArcadeAchievements)
        {
            var args = OfflineActivityQuests.Parameters(id);
            var value = type switch
            {
                388 when args.Length >= 2 && Read(ArcadeSolo + args[0]) >= args[1] => 1u,
                389 => Read(ArcadeScore),
                390 => Field("nHit"),
                391 when args.Length > 0 => (uint)GameData.ArcadeProps.Values.Count(prop =>
                    prop.Type == args[0] && prop.UnlockCondition is [var condition, var target] &&
                    Read(ArcadeCondition + condition) >= target),
                392 => Field("nCoinTowerNum"),
                393 => Field("nBombCoinTowerNum"),
                394 => Field("nCumulativeRemoveCoinNum"),
                395 when Field("nUsePropNum") >= 5 => 1u,
                396 when args.Length > 0 && Field("nUseLastRound") is > 0 and var turn && turn <= args[0] => 1u,
                _ => 0u
            };
            Changed |= OfflineActivityQuests.RecordGameResult(player, sync, id, value, add: type == 394);
        }
    }

    public async Task<List<uint[]>> ClaimArcadeLevels(int requested)
    {
        var rewards = new List<uint[]>();
        var remaining = Read(ArcadeExp);
        foreach (var (level, tier) in GameData.ArcadeLevels)
        {
            if (level is > 0 and < 32 && tier.Reward.Length >= 4 && (requested == -1 || requested == level))
                rewards.AddRange(await Claim(ArcadeClaim, level, [tier.Reward]));
            if (remaining < tier.Exp)
                break;
            remaining -= tier.Exp;
        }
        return rewards;
    }
}
