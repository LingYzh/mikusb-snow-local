using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Gacha;

[CallGSApi("Gacha_Launch")]
public class Gacha_Launch : ICallGSHandler
{
    private const uint GachaGid = 5;
    private const uint GachaSgid = 42;
    private const uint SidTotalTime = 1;
    private const uint SidDailyTotalTime = 2;
    private const uint Interval = 10;
    private const uint SidTimeInheritStart = 20000;
    private const uint SidTimeNotInheritStart = 10;
    private const uint SidAddTimeItem = 1;
    private const uint SidAddTimeProb = 2;
    private const uint SidAddProtectType = 3;
    private const uint SidAddTotalTime = 7;
    private const uint SidAddBitValue1 = 9;
    private const uint GachaBoxMigrationGid = 251;
    private const int AccumulateBoxBitStart = 13;
    private const uint AccumulateBoxBitMask = 0x1FFF;
    private const int UpSelectIndex = 0;
    private const int UpSelectGetFlagIndex = 1;
    private static readonly Random Rng = new();

    internal static LocalDrawCounts ReadCounts(PlayerInstance player, LocalDrawHistory history, long now) =>
        history.Counts(GetAttr(player, GachaGid, SidTotalTime), GetAttr(player, GachaGid, SidDailyTotalTime), now);

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        GachaLaunchParam? req;
        try { req = JsonSerializer.Deserialize<GachaLaunchParam>(param); }
        catch (JsonException) { req = null; }
        if (req == null || req.NId <= 0 || req.NTime is not (1 or 10))
        {
            await CallGSRouter.SendScript(connection, "Gacha_Launch", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var gachaCfg = req.BPickUp ? GachaPickUp.Selected(player, (uint)req.NId) :
            GameData.GachaData.GetValueOrDefault((uint)req.NId);
        if (gachaCfg == null)
        {
            await CallGSRouter.SendScript(connection, "Gacha_Launch", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var poolNames = (gachaCfg.Pool ?? [])
            .Where(GameData.GachaPoolData.ContainsKey)
            .ToList();
        var allPoolItems = poolNames
            .SelectMany(p => GameData.GachaPoolData[p])
            .ToList();

        if (allPoolItems.Count == 0 || !GameData.GachaProbabilityData.TryGetValue(gachaCfg.Probability, out var baseProbCfg))
        {
            await CallGSRouter.SendScript(connection, "Gacha_Launch", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var pityState = LoadPityState(player, gachaCfg);
        var upSelectState = LoadUpSelectState(player, gachaCfg);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var history = LocalDrawHistory.Read(player);
        var counts = ReadCounts(player, history, now);
        GachaPoolItem? assigned = null;
        if (req.LocalVersion is not null)
        {
            var entry = OfflineGachaCatalog.Find((uint)req.NId);
            var overLimit = entry != null && (ulong)counts.Today + (uint)req.NTime > entry.DailyLimit;
            // Match the confirmed draw to the displayed pool, pick and total. A retry
            // of an accepted draw is stale, even following a reconnect or pool switch.
            if (req.LocalVersion != OfflineGachaCatalog.Version || entry == null ||
                req.ExpectedPool != gachaCfg.ID || req.BPickUp != (entry.Choices.Length != 0) ||
                req.ExpectedTotal != counts.Total || overLimit ||
                entry.Type == 0 && (req.NTime != 10 || pityState.PoolTotalTime + 10 > entry.RookieLimit))
            {
                var rejection = new JsonObject
                {
                    ["sErr"] = "error.BadParam", ["tbLocalDraw"] = counts.ToJson(), ["bLocalLimit"] = overLimit
                };
                await CallGSRouter.SendScript(connection, "Gacha_Launch", rejection.ToJsonString());
                return;
            }
            if (pityState.PoolTotalTime == 0 && entry.Assignment.Length == 4)
                assigned = FindExactItem(allPoolItems, entry.Assignment);
            if (gachaCfg.UpSelect == 1 && assigned == null &&
                (upSelectState.SelectedItem == null ||
                 FindExactItem(allPoolItems, upSelectState.SelectedItem)?.UPSelectTag != 1))
            {
                await CallGSRouter.SendScript(connection, "Gacha_Launch", "{\"sErr\":\"error.BadParam\"}");
                return;
            }
        }
        var config = BuildRuntimeConfig(gachaCfg, poolNames);
        var awards = new List<List<uint>>();
        var tbNew = new List<int>();
        var tbTrigger = new List<bool>();
        var syncItems = new List<Item>();
        uint addedSupports = 0;
        var sync = new NtfSyncPlayer();

        for (int i = 0; i < req.NTime; i++)
        {
            var forceTopUp = config.UpTarget != null && pityState.ProtectType == 2;
            var hitHardPity = config.ProtectThreshold > 0 && pityState.ItemCount + 1 >= config.ProtectThreshold;
            var useTenGuarantee = gachaCfg.ProbabilityTen != 0
                && pityState.TenCount + 1 >= 10
                && !HasGuaranteedTenRarity(config, awards);

            GachaProbabilityExcel probCfg = baseProbCfg;
            if (useTenGuarantee && GameData.GachaProbabilityData.TryGetValue(gachaCfg.ProbabilityTen, out var tenProbCfg))
                probCfg = tenProbCfg;

            GachaPoolItem? item;
            bool trigger = false;

            if (i == 0 && assigned != null)
            {
                item = assigned;
            }
            else if (hitHardPity)
            {
                // The standard limited tables have two equally weighted top-rarity sources.
                // An ordinary pity hit rolls across both. A saved guarantee still uses only UP.
                var standard = req.LocalVersion != null && !forceTopUp && gachaCfg.ProtectType == 2 &&
                    config.UpTarget != null && config.ProtectPools.Count == 2 && poolNames.Count == 2 &&
                    config.ProtectPools.Contains(config.UpTarget) &&
                    config.ProtectPools.All(r => r.Rarity == config.TopRarity && poolNames.Contains(r.PoolName));
                item = standard ? PickItem(allPoolItems, config.TopRarity)
                    : PickGuaranteedItem(gachaCfg, config, preferUp: forceTopUp);
                trigger = item != null;
            }
            else
            {
                var rarity = RollRarity(probCfg);
                item = forceTopUp && config.UpTarget != null && rarity >= config.TopRarity
                    ? PickGuaranteedItem(gachaCfg, config, preferUp: true)
                    : PickItem(allPoolItems, rarity);
                trigger = forceTopUp && item != null && config.UpTarget != null && item.Rarity == config.UpTarget.Rarity;
            }

            if (item != null && upSelectState.SelectedItem != null && item.Rarity >= config.TopRarity)
            {
                bool forceSelected = upSelectState.GuaranteedNext;
                bool shouldSelect = forceSelected || Rng.Next(100) < 50;
                if (shouldSelect)
                {
                    var selectedItem = FindExactItem(allPoolItems, upSelectState.SelectedItem);
                    if (selectedItem != null && selectedItem.Rarity >= config.TopRarity)
                        item = selectedItem;
                }
            }

            if (item == null || item.GDPL.Count < 4)
            {
                tbTrigger.Add(false);
                continue;
            }

            var g = item.GDPL[0];
            var d = item.GDPL[1];
            var p = item.GDPL[2];
            var l = item.GDPL[3];

            awards.Add([g, d, p, l]);
            tbTrigger.Add(trigger);

            UpdatePityState(pityState, config, item);
            UpdateUpSelectState(upSelectState, config, item);

            var itemType = (ItemTypeEnum)g;
            switch (itemType)
            {
                case ItemTypeEnum.TYPE_CARD:
                {
                    var alreadyOwned = player.CharacterManager.GetCharacterGDPL(itemType, (int)d, (int)p) != null;
                    if (!alreadyOwned)
                    {
                        var charInfo = await player.CharacterManager.AddCharacter(itemType, d, p, sendPacket: false);
                        if (charInfo != null)
                        {
                            syncItems.Add(charInfo.ToProto());
                            tbNew.Add(awards.Count);
                        }
                    }
                    else
                    {
                        // The result screen derives this from SameConvert, but
                        // it is only presentation logic.  The offline server
                        // must still put both the character extracts and the
                        // identification code into the inventory.
                        var card = FindCardTemplate(g, d, p, l);
                        if (card != null)
                            await GrantExtrasAsync(player, sync, card.SameConvert);
                    }
                    break;
                }
                case ItemTypeEnum.TYPE_WEAPON:
                {
                    var weaponInfo = await player.InventoryManager.AddWeaponItem(itemType, d, p, l, sendPacket: false);
                    if (weaponInfo != null) syncItems.Add(weaponInfo.ToProto());
                    await GrantExtrasAsync(player, sync, GetWeaponExtras(g, d, p, l));
                    break;
                }
                case ItemTypeEnum.TYPE_SUPPORT:
                {
                    var cardInfo = await player.InventoryManager.AddSupportCardItem(d, p, l, sendPacket: false);
                    if (cardInfo != null)
                    {
                        syncItems.Add(cardInfo.ToProto());
                        addedSupports++;
                    }
                    break;
                }
                default:
                {
                    // Box-pool entries are displayed as normal gacha awards,
                    // but are not equipment records.  Grant them through the
                    // common reward path and then apply their configured extra.
                    await RewardGrant.GrantAsync(player, sync, [g, d, p, l, 1]);
                    await GrantExtrasAsync(player, sync, GetBoxExtras(g, d, p, l));
                    break;
                }
            }
        }

        if (awards.Count == 0)
        {
            await CallGSRouter.SendScript(connection, "Gacha_Launch", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var accumulatedBoxCount = await ApplyAccumulateBoxAsync(player, gachaCfg, pityState, awards.Count, sync);
        counts = counts.Add((uint)awards.Count);
        SetAttr(player, sync, GachaGid, SidTotalTime, counts.Total);
        SetAttr(player, sync, GachaGid, SidDailyTotalTime, counts.Today);
        SavePityState(player, gachaCfg, pityState, awards.Count, sync);
        if (assigned == null || upSelectState.SelectedItem != null)
            SaveUpSelectState(player, gachaCfg, upSelectState, sync);
        OfflineActivityQuests.RecordEchoProgress(player, sync);
        if (addedSupports != 0)
            OfflineActivityQuests.RecordEvent(player, sync, 3, 3, addedSupports);
        if (syncItems.Count != 0)
            OfflineActivityQuests.RecordSevenDayInventory(player, sync);
        history.Append(player, gachaCfg, awards, now);
        DatabaseHelper.SaveDatabaseType(player.Data);
        DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
        DatabaseHelper.SaveDatabaseType(player.CharacterManager.CharacterData);

        sync.Items.AddRange(syncItems);

        var rsp = BuildResponse(req.NId, awards, tbNew, tbTrigger, accumulatedBoxCount,
            req.LocalVersion == OfflineGachaCatalog.Version ? counts : null);
        await CallGSRouter.SendScript(connection, "Gacha_Launch", rsp, sync);
    }

    private static async Task<uint> ApplyAccumulateBoxAsync(
        PlayerInstance player,
        GachaExcel gachaCfg,
        GachaPityState pityState,
        int drawCount,
        NtfSyncPlayer sync)
    {
        if (gachaCfg.ProtectTag is not uint protectTag ||
            !GameData.GachaAccumulateBoxData.TryGetValue(protectTag, out var boxCfg) ||
            boxCfg.Accumulate == 0 || drawCount <= 0)
            return 0;

        var baseSid = GetBaseSid(gachaCfg);
        var packedValue = GetAttr(player, GachaGid, baseSid + SidAddBitValue1);
        var previousProgress = (packedValue >> AccumulateBoxBitStart) & AccumulateBoxBitMask;

        // Older offline builds counted total draws but never wrote the box
        // bits.  Seed the new counter from that already-persisted total once,
        // so existing pulls are not discarded or counted twice thereafter.
        var migration = GetAttr(player, GachaBoxMigrationGid, protectTag);
        var totalBeforeDraw = migration == 0 ? (ulong)pityState.PoolTotalTime : previousProgress;
        var totalAfterDraw = totalBeforeDraw + (uint)drawCount;
        var boxCount = (uint)(totalAfterDraw / boxCfg.Accumulate);
        var nextProgress = (uint)(totalAfterDraw % boxCfg.Accumulate);

        var nextPackedValue = (packedValue & ~(AccumulateBoxBitMask << AccumulateBoxBitStart)) |
                              ((nextProgress & AccumulateBoxBitMask) << AccumulateBoxBitStart);
        SetAttr(player, sync, GachaGid, baseSid + SidAddBitValue1, nextPackedValue);
        SetAttr(player, sync, GachaBoxMigrationGid, protectTag, 1);

        for (var i = 0u; i < boxCount; i++)
        {
            await RewardGrant.GrantAsync(player, sync, boxCfg.ExtraBox);
            await RewardGrant.GrantManyAsync(player, sync, boxCfg.ExtraTokens);
        }

        return boxCount;
    }

    private static bool HasGuaranteedTenRarity(GachaRuntimeConfig config, List<List<uint>> awards)
    {
        if (awards.Count == 0)
            return false;

        int windowStart = awards.Count >= 9 ? awards.Count - 9 : 0;
        for (int i = windowStart; i < awards.Count; i++)
        {
            var award = awards[i];
            if (award.Count < 4)
                continue;

            var template = FindPoolItemByGdpl(config.AllPoolItems, award);
            if (template != null && template.Rarity >= config.TenGuaranteeRarity)
                return true;
        }

        return false;
    }

    private static GachaPoolItem? FindPoolItemByGdpl(List<GachaPoolItem> pool, List<uint> gdpl) =>
        pool.FirstOrDefault(x =>
            x.GDPL.Count >= 4 &&
            x.GDPL[0] == gdpl[0] &&
            x.GDPL[1] == gdpl[1] &&
            x.GDPL[2] == gdpl[2] &&
            x.GDPL[3] == gdpl[3]);

    private static CardExcel? FindCardTemplate(uint genre, uint detail, uint particular, uint level) =>
        GameData.CardData.Values.FirstOrDefault(x =>
            x.Genre == genre &&
            x.Detail == detail &&
            x.Particular == particular &&
            x.Level == level);

    private static async Task GrantExtrasAsync(PlayerInstance player, NtfSyncPlayer sync, IEnumerable<List<int>> extras)
    {
        foreach (var extra in extras)
        {
            if (extra.Count < 5 || extra.Any(x => x < 0))
                continue;

            await RewardGrant.GrantAsync(player, sync, extra.Select(x => (uint)x).ToArray());
        }
    }

    // Mirrors gacha/weapon_extra.json, which is the same configuration the
    // client uses to draw the post-gacha "extra reward" panel.
    private static IEnumerable<List<int>> GetWeaponExtras(uint genre, uint detail, uint particular, uint level)
    {
        var weapon = GameData.WeaponData.Values.FirstOrDefault(x =>
            x.Genre == genre && x.Detail == detail && x.Particular == particular && x.Level == level);

        return weapon?.Color switch
        {
            3 => [[5, 13, 1, 3, 25]],
            4 => [[5, 13, 1, 4, 5]],
            5 => [[5, 13, 1, 4, 25]],
            _ => []
        };
    }

    private static IEnumerable<List<int>> GetBoxExtras(uint genre, uint detail, uint particular, uint level)
    {
        return (genre, detail, particular, level) switch
        {
            (4, 5, 22, 5) or (4, 5, 23, 5) => [[5, 13, 1, 4, 25]],
            _ => []
        };
    }

    private static GachaPoolItem? FindExactItem(List<GachaPoolItem> pool, uint[] gdpl) =>
        pool.FirstOrDefault(x =>
            x.GDPL.Count >= 4 &&
            x.GDPL[0] == gdpl[0] &&
            x.GDPL[1] == gdpl[1] &&
            x.GDPL[2] == gdpl[2] &&
            x.GDPL[3] == gdpl[3]);

    private static GachaRuntimeConfig BuildRuntimeConfig(GachaExcel gachaCfg, List<string> poolNames)
    {
        var allPoolItems = poolNames.SelectMany(name => GameData.GachaPoolData[name]).ToList();
        var protectPools = ParsePoolRarities(gachaCfg.ProtectNum);
        var upTarget = ParseSinglePoolRarity(gachaCfg.UpNum);
        var topRarity = new[] { upTarget?.Rarity ?? 0 }.Concat(protectPools.Select(x => x.Rarity)).Max();
        if (topRarity <= 0)
            topRarity = allPoolItems.Count == 0 ? 0 : allPoolItems.Max(x => x.Rarity);

        return new GachaRuntimeConfig
        {
            AllPoolItems = allPoolItems,
            ProtectThreshold = ParseThreshold(gachaCfg.ProtectNum),
            ProtectPools = protectPools,
            UpTarget = upTarget,
            TopRarity = topRarity,
            TenGuaranteeRarity = 4
        };
    }

    private static int ParseThreshold(JToken? token)
    {
        if (token is not JArray arr || arr.Count == 0)
            return 0;

        return arr[0]?.Value<int>() ?? 0;
    }

    private static List<PoolRarityRef> ParsePoolRarities(JToken? token)
    {
        var result = new List<PoolRarityRef>();
        if (token is not JArray arr || arr.Count < 2 || arr[1] is not JArray entries)
            return result;

        foreach (var entry in entries.OfType<JArray>())
        {
            if (entry.Count < 2)
                continue;

            var poolName = entry[0]?.Value<string>();
            var rarity = entry[1]?.Value<int>() ?? 0;
            if (string.IsNullOrWhiteSpace(poolName) || rarity <= 0)
                continue;

            result.Add(new PoolRarityRef(poolName, rarity));
        }

        return result;
    }

    private static PoolRarityRef? ParseSinglePoolRarity(JToken? token)
    {
        if (token is not JArray arr || arr.Count < 2 || arr[1] is not JArray entry || entry.Count < 2)
            return null;

        var poolName = entry[0]?.Value<string>();
        var rarity = entry[1]?.Value<int>() ?? 0;
        return string.IsNullOrWhiteSpace(poolName) || rarity <= 0 ? null : new PoolRarityRef(poolName, rarity);
    }

    private static GachaPityState LoadPityState(PlayerInstance player, GachaExcel gachaCfg)
    {
        var baseSid = GetBaseSid(gachaCfg);
        return new GachaPityState
        {
            ItemCount = (int)GetAttr(player, GachaGid, baseSid + SidAddTimeItem),
            TenCount = (int)GetAttr(player, GachaGid, baseSid + SidAddTimeProb),
            ProtectType = Math.Max(1, (int)GetAttr(player, GachaGid, baseSid + SidAddProtectType)),
            PoolTotalTime = (int)GetAttr(player, GachaGid, baseSid + SidAddTotalTime)
        };
    }

    private static void SavePityState(PlayerInstance player, GachaExcel gachaCfg, GachaPityState state, int drawCount, NtfSyncPlayer sync)
    {
        var baseSid = GetBaseSid(gachaCfg);

        SetAttr(player, sync, GachaGid, baseSid + SidAddTimeItem, (uint)state.ItemCount);
        SetAttr(player, sync, GachaGid, baseSid + SidAddTimeProb, (uint)state.TenCount);
        SetAttr(player, sync, GachaGid, baseSid + SidAddProtectType, (uint)Math.Max(1, state.ProtectType));
        SetAttr(player, sync, GachaGid, baseSid + SidAddTotalTime, (uint)(state.PoolTotalTime + drawCount));
    }

    private static GachaUpSelectState LoadUpSelectState(PlayerInstance player, GachaExcel gachaCfg)
    {
        if (gachaCfg.UpSelect != 1)
            return new GachaUpSelectState();

        var raw = player.Data.StrAttrs.FirstOrDefault(x => x.Gid == GachaSgid && x.Sid == gachaCfg.ID)?.Val;
        if (string.IsNullOrWhiteSpace(raw))
            return new GachaUpSelectState();

        try
        {
            var state = JArray.Parse(raw);
            uint[]? selected = null;
            if (state.Count > UpSelectIndex && state[UpSelectIndex] is JArray selectedArray && selectedArray.Count >= 4)
            {
                selected =
                [
                    selectedArray[0]?.Value<uint>() ?? 0,
                    selectedArray[1]?.Value<uint>() ?? 0,
                    selectedArray[2]?.Value<uint>() ?? 0,
                    selectedArray[3]?.Value<uint>() ?? 0
                ];
            }

            return new GachaUpSelectState
            {
                SelectedItem = selected,
                GuaranteedNext = state.Count > UpSelectGetFlagIndex && (state[UpSelectGetFlagIndex]?.Value<int>() ?? 0) == 1,
                RawState = state
            };
        }
        catch
        {
            return new GachaUpSelectState();
        }
    }

    private static void SaveUpSelectState(PlayerInstance player, GachaExcel gachaCfg, GachaUpSelectState state, NtfSyncPlayer sync)
    {
        if (gachaCfg.UpSelect != 1 || state.RawState == null)
            return;

        EnsureArraySize(state.RawState, 2);
        state.RawState[UpSelectGetFlagIndex] = state.GuaranteedNext ? 1 : 0;

        var value = state.RawState.ToString(Newtonsoft.Json.Formatting.None);
        player.SetStrAttr(GachaSgid, gachaCfg.ID, value);
        sync.CustomStr[player.ToShiftedAttrKey(GachaSgid, gachaCfg.ID)] = value;
    }

    private static uint GetBaseSid(GachaExcel gachaCfg)
    {
        if (gachaCfg.ProtectTag.HasValue)
            return SidTimeInheritStart + (gachaCfg.ProtectTag.Value * Interval);

        return SidTimeNotInheritStart + (gachaCfg.ID * Interval);
    }

    private static uint GetAttr(PlayerInstance player, uint gid, uint sid) =>
        player.Data.Attrs.FirstOrDefault(x => x.Gid == gid && x.Sid == sid)?.Val ?? 0;

    private static void SetAttr(PlayerInstance player, NtfSyncPlayer sync, uint gid, uint sid, uint value)
    {
        var attr = player.Data.Attrs.FirstOrDefault(x => x.Gid == gid && x.Sid == sid);
        if (attr == null)
        {
            attr = new PlayerAttr { Gid = gid, Sid = sid };
            player.Data.Attrs.Add(attr);
        }

        attr.Val = value;
        sync.Custom[player.ToPackedAttrKey(gid, sid)] = value;
        sync.Custom[player.ToShiftedAttrKey(gid, sid)] = value;
    }

    private static void UpdatePityState(GachaPityState state, GachaRuntimeConfig config, GachaPoolItem item)
    {
        if (item.Rarity >= config.TenGuaranteeRarity)
            state.TenCount = 0;
        else
            state.TenCount++;

        if (item.Rarity >= config.TopRarity)
        {
            state.ItemCount = 0;
            if (config.UpTarget != null)
                state.ProtectType = IsFromPool(item, config.UpTarget) ? 1 : 2;
            else
                state.ProtectType = 1;
        }
        else
        {
            state.ItemCount++;
        }
    }

    private static void UpdateUpSelectState(GachaUpSelectState state, GachaRuntimeConfig config, GachaPoolItem item)
    {
        if (state.SelectedItem == null || item.Rarity < config.TopRarity)
            return;

        state.GuaranteedNext = !MatchesGdpl(item, state.SelectedItem);
    }

    private static bool MatchesGdpl(GachaPoolItem item, uint[] gdpl) =>
        item.GDPL.Count >= 4 &&
        item.GDPL[0] == gdpl[0] &&
        item.GDPL[1] == gdpl[1] &&
        item.GDPL[2] == gdpl[2] &&
        item.GDPL[3] == gdpl[3];

    private static void EnsureArraySize(JArray state, int size)
    {
        while (state.Count < size)
            state.Add(JValue.CreateNull());
    }

    private static bool IsFromPool(GachaPoolItem item, PoolRarityRef target) =>
        item.Rarity == target.Rarity &&
        GameData.GachaPoolData.TryGetValue(target.PoolName, out var pool) &&
        pool.Contains(item); // Row IDs start at 1 in each individual table.

    private static int RollRarity(GachaProbabilityExcel prob)
    {
        var weights = prob.Weights;
        int total = weights.Sum();
        int roll = Rng.Next(total);
        int cumulative = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            cumulative += weights[i];
            if (roll < cumulative)
                return i + 1;
        }

        return 3;
    }

    private static GachaPoolItem? PickGuaranteedItem(GachaExcel gachaCfg, GachaRuntimeConfig config, bool preferUp)
    {
        if (preferUp && config.UpTarget != null)
        {
            var upItem = PickItemFromPool(config.UpTarget.PoolName, config.UpTarget.Rarity);
            if (upItem != null)
                return upItem;
        }

        foreach (var poolRef in config.ProtectPools)
        {
            var item = PickItemFromPool(poolRef.PoolName, poolRef.Rarity);
            if (item != null)
                return item;
        }

        return PickItem(config.AllPoolItems, config.TopRarity);
    }

    private static GachaPoolItem? PickItemFromPool(string poolName, int rarity)
    {
        if (!GameData.GachaPoolData.TryGetValue(poolName, out var pool))
            return null;

        return PickItem(pool, rarity);
    }

    private static GachaPoolItem? PickItem(List<GachaPoolItem> pool, int rarity)
    {
        var candidates = pool.Where(x => x.Rarity == rarity).ToList();
        if (candidates.Count == 0)
        {
            candidates = pool.Where(x => x.Rarity == rarity - 1).ToList();
            if (candidates.Count == 0)
                return pool.FirstOrDefault();
        }

        int total = candidates.Sum(x => x.Weight);
        if (total <= 0)
            return candidates[Rng.Next(candidates.Count)];

        int roll = Rng.Next(total);
        int cumulative = 0;
        foreach (var item in candidates)
        {
            cumulative += item.Weight;
            if (roll < cumulative)
                return item;
        }

        return candidates.Last();
    }

    private static string BuildResponse(int nId, List<List<uint>> awards, List<int> tbNew, List<bool> tbTrigger,
        uint boxCount, LocalDrawCounts? local)
    {
        var sb = new StringBuilder();
        sb.Append("{\"nId\":");
        sb.Append(nId);
        if (local is { } snapshot)
            sb.Append(",\"tbLocalDraw\":").Append(snapshot.ToJson().ToJsonString());
        sb.Append(",\"tbAwards\":[");
        for (int i = 0; i < awards.Count; i++)
        {
            if (i > 0)
                sb.Append(',');

            sb.Append('[');
            sb.Append(string.Join(',', awards[i]));
            sb.Append(']');
        }

        sb.Append("],\"nBoxCount\":");
        sb.Append(boxCount);
        sb.Append(",\"tbNew\":[");
        sb.Append(string.Join(',', tbNew));
        sb.Append("],\"tbTrigger\":[");
        sb.Append(string.Join(',', tbTrigger.Select(b => b ? "true" : "false")));
        sb.Append("]}");
        return sb.ToString();
    }
}

internal sealed class GachaLaunchParam
{
    [JsonPropertyName("nLocalGacha")]
    public uint? LocalVersion { get; set; }

    [JsonPropertyName("nExpectedPool")]
    public uint? ExpectedPool { get; set; }

    [JsonPropertyName("nExpectedTotal")]
    public uint? ExpectedTotal { get; set; }

    [JsonPropertyName("nId")]
    public int NId { get; set; }

    [JsonPropertyName("bPickUp")]
    public bool BPickUp { get; set; }

    [JsonPropertyName("nTime")]
    public int NTime { get; set; }
}

internal sealed class GachaPityState
{
    public int ItemCount { get; set; }
    public int TenCount { get; set; }
    public int ProtectType { get; set; } = 1;
    public int PoolTotalTime { get; set; }
}

internal sealed class GachaRuntimeConfig
{
    public List<GachaPoolItem> AllPoolItems { get; set; } = [];
    public int ProtectThreshold { get; set; }
    public List<PoolRarityRef> ProtectPools { get; set; } = [];
    public PoolRarityRef? UpTarget { get; set; }
    public int TopRarity { get; set; }
    public int TenGuaranteeRarity { get; set; }
}

internal sealed class GachaUpSelectState
{
    public uint[]? SelectedItem { get; set; }
    public bool GuaranteedNext { get; set; }
    public JArray? RawState { get; set; } = new();
}

internal sealed record PoolRarityRef(string PoolName, int Rarity);
