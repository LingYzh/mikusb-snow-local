using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Support;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Inventory;

[CallGSApi("Item_Recycle")]
public class Item_Recycle : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string missing = "error.Recycle.ItemNotExists", invalid = "error.Recycle.ItemCanNotRecycle";
        // Item_Recycle in Item.lua treats any nonempty object as a reward list.
        Task Fail(string key) => CallGSRouter.RejectSupportRequest(connection, key);
        var player = connection.Player!;
        var manager = player.InventoryManager;
        var bag = manager.InventoryData;
        if (ScriptRequest.Parse(param)?["tbItems"] is not JsonArray { Count: > 0 } ids ||
            ids.Count > bag.Items.Count + bag.Weapons.Count + bag.SupportCards.Count)
        {
            await Fail(invalid);
            return;
        }

        var config = RecycleConfig.Load();
        var removed = new Dictionary<uint, BaseGameItemInfo>();
        var gains = new Dictionary<ulong, uint[]>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        HashSet<uint>? formation = null;
        foreach (var node in ids)
        {
            var id = ScriptRequest.UInt(node);
            var item = InventoryFlags.Find(bag, id);
            if (id == 0 || item == null || item.UniqueId != id || item.ItemCount != 1 ||
                !removed.TryAdd(id, item) || InventoryFlags.Protected(item) ||
                InventoryExpiry.Expired(item, now) || InventoryFlags.Equipped(player, id) ||
                item is GameSupportCardInfo card && (SupportAffixStateService.HasAffix(card, 4) ||
                    SupportAffixStateService.HasAffix(card, 5)))
            {
                await Fail(missing);
                return;
            }

            var recipe = GetRecycleId(item);
            if (recipe <= 0 || !config.HasConfig(recipe))
            {
                await Fail(invalid);
                return;
            }
            var rewards = config.CalcRewards(item, recipe);
            if (item.ItemType == ItemTypeEnum.TYPE_MONSTER_CARD)
            {
                if (formation == null)
                {
                    var raw = player.Data.StrAttrs.FirstOrDefault(a => a.Gid == 57 && a.Sid == 1)?.Val;
                    if (string.IsNullOrWhiteSpace(raw)) formation = [];
                    else if (ScriptRequest.ParseNode(raw) is JsonArray team)
                        formation = Numbers(team).ToHashSet();
                    else
                    {
                        await Fail(invalid);
                        return;
                    }
                }
                if (formation.Contains(id))
                {
                    await Fail(invalid);
                    return;
                }
                AddSkillReturns(item, rewards);
            }
            if (rewards.Count == 0)
            {
                await Fail(invalid);
                return;
            }
            foreach (var reward in rewards)
            {
                if (reward is not [5, > 0, > 0, > 0, > 0])
                {
                    await Fail(invalid);
                    return;
                }
                var key = GameResourceTemplateId.FromGdpl(reward);
                var combined = (ulong)(gains.GetValueOrDefault(key)?[4] ?? 0) + reward[4];
                if (!GameData.SuppliesData.TryGetValue(key, out var supply) ||
                    combined > InventoryManager.GetSuppliesMaxCount(supply))
                {
                    await Fail(invalid);
                    return;
                }
                gains[key] = [reward[0], reward[1], reward[2], reward[3], (uint)combined];
            }
        }

        // Check the whole batch before removing anything. The generic add helper clips at the cap.
        foreach (var (key, row) in gains)
        {
            var have = manager.GetNormalItemByTemplateId(key)?.ItemCount ?? 0;
            if ((ulong)have + row[4] > InventoryManager.GetSuppliesMaxCount(GameData.SuppliesData[key]))
            {
                await Fail(invalid);
                return;
            }
        }
        var sync = new NtfSyncPlayer();
        var cursor = bag.NextUniqueUid;
        InventoryFlags.RepairNextUniqueUid(player);
        var grants = new List<(BaseGameItemInfo Item, uint Added)>();
        foreach (var (key, row) in gains)
        {
            var grant = (await manager.AddSuppliesItem(GameData.SuppliesData[key], row[4], sendPacket: false))!;
            grants.Add((grant, row[4]));
            sync.Items.Add(grant.ToProto());
        }
        foreach (var (id, item) in removed)
        {
            var proto = item.ToProto();
            proto.Count = 0;
            sync.Items.Add(proto);
            if (item is GameWeaponInfo) bag.Weapons.Remove(id);
            else if (item is GameSupportCardInfo) bag.SupportCards.Remove(id);
            else bag.Items.Remove(id);
        }
        if (!DatabaseHelper.TrySaveDatabaseType(bag))
        {
            foreach (var (id, item) in removed)
            {
                if (item is GameWeaponInfo gun) bag.Weapons[id] = gun;
                else if (item is GameSupportCardInfo support) bag.SupportCards[id] = support;
                else bag.Items[id] = item;
            }
            foreach (var (item, added) in grants)
            {
                item.ItemCount -= added;
                if (item.ItemCount == 0) bag.Items.Remove(item.UniqueId);
            }
            bag.NextUniqueUid = cursor;
            await Fail(invalid);
            return;
        }
        await CallGSRouter.SendScript(connection, "Item_Recycle", RewardGrant.ToAwardArray(gains.Values).ToJsonString(), sync);
    }

    private static int GetRecycleId(BaseGameItemInfo item)
    {
        if (item is GameWeaponInfo gun)
            return Weapon.WeaponSettings.Template(gun)?.RecycleID ?? 0;
        if (item is GameSupportCardInfo)
            return GameData.SupportCardData.FirstOrDefault(x => x.TemplateId == item.TemplateId)?.RecycleID ?? 0;
        if (item.ItemType != ItemTypeEnum.TYPE_MONSTER_CARD || !GameData.MonsterCardData.ContainsKey(item.TemplateId))
            return 0;
        var row = Rows("item/templates/monster_card").FirstOrDefault(r =>
            GameResourceTemplateId.FromGdpl(Value(r, "Genre"), Value(r, "Detail"), Value(r, "Particular"), Value(r, "Level")) == item.TemplateId);
        return (int)Value(row, "RecycleID");
    }

    // VirCapture skill slots 4..6 are stored as key and level pairs.
    private static void AddSkillReturns(BaseGameItemInfo item, List<IReadOnlyList<uint>> rewards)
    {
        if (item.MonsterAffixes is not { Count: 18 } affixes) return;
        for (var i = 6; i <= 10; i += 2)
        {
            var skill = affixes[i];
            var level = affixes[i + 1];
            if (skill == 0 || level is < 2 or > 6) continue;
            var cfg = Rows("dlc/vircapture/skilllist").FirstOrDefault(r => Value(r, "Id") == skill);
            var cost = Value(cfg, "CostId");
            var row = Rows("dlc/vircapture/skillcost").FirstOrDefault(r => Value(r, "Id") == cost);
            if (row?["Recycle" + level] is JsonArray items) rewards.AddRange(items.Select(Numbers));
        }
    }
}

internal sealed class RecycleConfig
{
    private readonly Dictionary<int, RecycleEntry> _entries;
    private readonly List<SupplyTemplate> _weaponSupplies;
    private readonly List<SupplyTemplate> _supportSupplies;
    private readonly Dictionary<int, ulong> _weaponLevelExp;
    private readonly Dictionary<int, ulong> _supportLevelExp;

    private readonly Dictionary<int, ulong> _weaponLevelExpSsr;
    private readonly Dictionary<int, ulong> _supportLevelExpSsr;

    private RecycleConfig(
        Dictionary<int, RecycleEntry> entries,
        List<SupplyTemplate> weaponSupplies,
        List<SupplyTemplate> supportSupplies,
        Dictionary<int, ulong> weaponLevelExp,
        Dictionary<int, ulong> weaponLevelExpSsr,
        Dictionary<int, ulong> supportLevelExp,
        Dictionary<int, ulong> supportLevelExpSsr)
    {
        _entries = entries;
        _weaponSupplies = weaponSupplies;
        _supportSupplies = supportSupplies;
        _weaponLevelExp = weaponLevelExp;
        _weaponLevelExpSsr = weaponLevelExpSsr;
        _supportLevelExp = supportLevelExp;
        _supportLevelExpSsr = supportLevelExpSsr;
    }

    public static RecycleConfig Load()
    {
        var entries = new Dictionary<int, RecycleEntry>();
        foreach (var row in GameData.RecycleData.Values)
        {
            var fixedRewards = ParseRewards(row.RecycleReward);
            var recycleBase = GetUInt(row.RecycleBase);
            var recycleRatio = GetDecimal(row.RecycleRatio);
            entries[row.ID] = new RecycleEntry(fixedRewards, recycleBase, recycleRatio);
        }

        var weaponSupplies = new List<SupplyTemplate>();
        var supportSupplies = new List<SupplyTemplate>();
        foreach (var s in GameData.AllSuppliesData)
        {
            if (s.ProvideExp == 0) continue;
            if (s.Genre == 5 && s.Detail == 2)
                weaponSupplies.Add(new SupplyTemplate(s.Genre, s.Detail, s.Particular, s.Level, s.ProvideExp));
            else if (s.Genre == 5 && s.Detail == 3)
                supportSupplies.Add(new SupplyTemplate(s.Genre, s.Detail, s.Particular, s.Level, s.ProvideExp));
        }
        weaponSupplies.Sort((a, b) => b.ProvideExp.CompareTo(a.ProvideExp));
        supportSupplies.Sort((a, b) => b.ProvideExp.CompareTo(a.ProvideExp));

        var weaponLevelExp = BuildLevelExpTable(GameData.UpgradeExpData.Values.Select(x => (x.Lv, x.WeaponNeedExp)));
        var weaponLevelExpSsr = BuildLevelExpTable(GameData.UpgradeExpData.Values.Select(x => (x.Lv, x.SSRWeaponNeedExp)));
        var supportLevelExp = BuildLevelExpTable(GameData.UpgradeExpData.Values.Select(x => (x.Lv, x.SusNeedExp)));
        var supportLevelExpSsr = BuildLevelExpTable(GameData.UpgradeExpData.Values.Select(x => (x.Lv, x.SSRSusNeedExp)));

        return new RecycleConfig(entries, weaponSupplies, supportSupplies, weaponLevelExp, weaponLevelExpSsr, supportLevelExp, supportLevelExpSsr);
    }

    public bool HasConfig(int recycleId) => _entries.ContainsKey(recycleId);

    public List<IReadOnlyList<uint>> CalcRewards(BaseGameItemInfo item, int recycleId)
    {
        if (!_entries.TryGetValue(recycleId, out var entry))
            return [];

        var rewards = new List<IReadOnlyList<uint>>(entry.FixedRewards);

        var expRewards = CalcExpRewards(item, entry);
        rewards.AddRange(expRewards);

        return rewards;
    }

    private List<IReadOnlyList<uint>> CalcExpRewards(BaseGameItemInfo item, RecycleEntry entry)
    {
        if (entry.RecycleRatio == 0) return [];

        List<SupplyTemplate> supplies;
        Dictionary<int, ulong> levelExp;

        if (item.ItemType == ItemTypeEnum.TYPE_WEAPON)
        {
            supplies = _weaponSupplies;
            var color = GetItemColor(item);
            levelExp = color == 5 ? _weaponLevelExpSsr : _weaponLevelExp;
        }
        else if (item.ItemType == ItemTypeEnum.TYPE_SUPPORT)
        {
            supplies = _supportSupplies;
            var color = GetItemColor(item);
            levelExp = color == 5 ? _supportLevelExpSsr : _supportLevelExp;
        }
        else
        {
            return [];
        }

        var baseExp = (ulong)entry.RecycleBase;
        // GrowableItemInfo hides the base Level and Exp fields. Use the same values as ToProto.
        var (level, exp) = item is GameWeaponInfo gun ? (gun.Level, gun.Exp) : (item.Level, item.Exp);
        var levelAccum = levelExp.GetValueOrDefault((int)level);
        var totalExp = (ulong)Math.Floor((baseExp + levelAccum + exp) * (double)entry.RecycleRatio);

        if (totalExp == 0 || supplies.Count == 0) return [];

        var rewards = new List<IReadOnlyList<uint>>();
        var remaining = totalExp;
        foreach (var supply in supplies)
        {
            if (remaining == 0) break;
            var count = remaining / supply.ProvideExp;
            if (count == 0) continue;
            remaining -= count * supply.ProvideExp;
            rewards.Add([supply.Genre, supply.Detail, supply.Particular, supply.Level, (uint)Math.Min(count, 99999)]);
        }
        return rewards;
    }

    private static List<IReadOnlyList<uint>> ParseRewards(JToken? token)
    {
        if (token == null) return [];

        if (token is JArray outerArray)
        {
            var rewards = new List<IReadOnlyList<uint>>();
            foreach (var element in outerArray)
            {
                if (element is JArray inner && inner.Count >= 4)
                {
                    var reward = inner.Select(x => x.Value<uint>()).ToArray();
                    if (reward.Length < 5)
                        reward = [.. reward, 1];
                    rewards.Add(reward);
                }
            }
            return rewards;
        }

        return [];
    }

    private static int GetItemColor(BaseGameItemInfo item)
    {
        if (item.ItemType == ItemTypeEnum.TYPE_WEAPON)
        {
            var t = GameData.WeaponData.Values.FirstOrDefault(x =>
                GameResourceTemplateId.FromGdpl(x.Genre, x.Detail, x.Particular, x.Level) == item.TemplateId);
            return t?.Color ?? 0;
        }
        if (item.ItemType == ItemTypeEnum.TYPE_SUPPORT)
        {
            var t = GameData.SupportCardData.FirstOrDefault(x => x.TemplateId == item.TemplateId);
            return (int)(t?.Color ?? 0);
        }
        return 0;
    }

    private static Dictionary<int, ulong> BuildLevelExpTable(IEnumerable<(int Lv, uint NeedExp)> source)
    {
        var table = new Dictionary<int, ulong>();
        ulong accumulated = 0;
        foreach (var (lv, needExp) in source.OrderBy(x => x.Lv))
        {
            table[lv] = accumulated;
            accumulated += needExp;
        }
        return table;
    }

    private static uint GetUInt(JToken? token) => token?.Type switch
    {
        JTokenType.Integer => token.Value<uint>(),
        JTokenType.Float => (uint)Math.Max(0, token.Value<decimal>()),
        JTokenType.String when uint.TryParse(token.Value<string>(), out var r) => r,
        _ => 0
    };

    private static decimal GetDecimal(JToken? token) => token?.Type switch
    {
        JTokenType.Integer => token.Value<decimal>(),
        JTokenType.Float => token.Value<decimal>(),
        JTokenType.String when decimal.TryParse(token.Value<string>(), out var r) => r,
        _ => 0m
    };
}

internal readonly record struct RecycleEntry(
    List<IReadOnlyList<uint>> FixedRewards,
    uint RecycleBase,
    decimal RecycleRatio);

internal readonly record struct SupplyTemplate(uint Genre, uint Detail, uint Particular, uint Level, uint ProvideExp);
