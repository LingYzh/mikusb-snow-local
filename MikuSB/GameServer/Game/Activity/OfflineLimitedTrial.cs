using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Game.Activity;

internal sealed partial class OfflineLimitedTrial(PlayerInstance player, NtfSyncPlayer sync, JsonObject rule)
{
    private const uint Ledger = 513;
    private static readonly TimeSpan China = TimeSpan.FromHours(8);
    private readonly uint id = Value(rule, "ActivityID");
    private readonly uint[] role = [Value(rule, "Genre"), Value(rule, "Detail"), Value(rule, "Particular"), Value(rule, "Level")];
    private readonly uint[] weapon = rule["weapon"] is JsonArray { Count: > 0 } list ? Numbers(list[0]) : [];
    private readonly uint[][] supports = rule["support_card"] is JsonArray rows ? rows.Select(Numbers).ToArray() : [];
    private InventoryData Inventory => player.InventoryManager.InventoryData;
    private List<CharacterInfo> Cards => player.CharacterManager.CharacterData.Characters;
    private sealed class Trial
    {
        public uint Grants { get; set; }
        public uint Expiry { get; set; }
        public bool Countdown { get; set; }
        public uint DefaultWeapon { get; set; }
    }

    private uint Read(uint pos) => player.Data.Attrs.FirstOrDefault(a =>
        a.Gid == OfflineActivityState.GroupId && a.Sid == id * 10 + pos + 2)?.Val ?? 0;

    private void Flag(uint pos)
    {
        var attr = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, id * 10 + pos + 2);
        attr.Val = 1;
        RewardGrant.SyncAttr(player, sync, attr);
    }

    internal static JsonObject? Find(JsonNode? request)
    {
        if (request is JsonObject obj) request = obj["tbGDPL"];
        if (request is not JsonArray { Count: >= 4 }) return null;
        var tuple = Numbers(request);
        return Rows("item/card/limited_time").FirstOrDefault(r =>
            Value(r, "Genre") == tuple[0] && Value(r, "Detail") == tuple[1] &&
            Value(r, "Particular") == tuple[2] && Value(r, "Level") == tuple[3]);
    }

    private long Time(string key) => OfflineActivityState.ParseTime(ScriptRequest.Text(rule[key]) ?? "") is { } t
        ? new DateTimeOffset(t, China).ToUnixTimeSeconds() : 0;

    private bool Meets(JsonNode? node) => node is JsonArray conditions && conditions.All(condition =>
        Numbers(condition) switch
        {
            [1, var level] => player.Data.Level >= level,
            [2, var level] => OfflineActivityQuests.HasStageClear(player, level),
            _ => false
        });

    private bool Eligible(long now) => id != 0 && OfflineActivityState.IsPublished(id) && Read(2) == 0 &&
        Time("registrationTime") is > 0 and var start && player.Data.RegisterTime >= start &&
        now >= player.Data.RegisterTime && now < Time("EndTime") &&
        rule["condition_get"] is JsonArray { Count: >= 2 } get && Meets(get[0]);

    private bool StartCountdown(Trial state, long now)
    {
        if (state.Countdown || rule["condition_timing"] is not JsonArray { Count: >= 3 } cond ||
            !Meets(cond[0]) || !Meets(cond[2]) || ScriptRequest.UInt(cond[1]) is not (> 0 and var days)) return false;
        state.Expiry = (uint)Math.Min(state.Expiry, now + days * 86400L);
        state.Countdown = true;
        return true;
    }

    internal async Task<JsonArray> Claim(int kind, long now)
    {
        if (kind is < 0 or > 2 || !Eligible(now) || rule["condition_get"] is not JsonArray get ||
            ScriptRequest.UInt(get[1]) is not (> 0 and var days)) return [];
        var records = OfflineState.Read<Dictionary<uint, Trial>>(player, Ledger);
        var state = records.GetValueOrDefault(id) ?? new Trial();
        var bit = 1u << kind;
        if ((state.Grants & bit) != 0) return [];
        if (state.Expiry == 0)
        {
            var limit = Math.Min(Time("EndTime"), now + days * 86400L);
            if (limit is <= 0 or > uint.MaxValue) return [];
            state.Expiry = (uint)limit;
        }
        if (state.Expiry <= now) return [];
        StartCountdown(state, now);
        var granted = new List<uint[]>();
        if (kind == 0 && Cards.All(c => c.TemplateId != GameResourceTemplateId.FromGdpl(role)))
        {
            var template = GameData.CardData.Values.FirstOrDefault(c => c.Detail == role[1] &&
                c.Particular == role[2] && c.Level == role[3]);
            if (template?.DefaultWeaponGPDL is not [2, var detail, var part, var level]) return [];
            var basic = await player.InventoryManager.AddWeaponItem(ItemTypeEnum.TYPE_WEAPON, detail, part, level, sendPacket: false);
            if (basic == null) return [];
            state.DefaultWeapon = basic.UniqueId;
            basic.Expiration = state.Expiry;
            var card = new CharacterInfo
            {
                Guid = player.CharacterManager.CharacterData.NextCharacterGuid++, TemplateId = GameResourceTemplateId.FromGdpl(role),
                Level = 1, Break = template.InitBreak, Expiration = state.Expiry, Timestamp = now, WeaponUniqueId = basic.UniqueId,
                SkinId = player.InventoryManager.GetSkinItemGDPL(ItemTypeEnum.TYPE_CARD_SKIN, role[1], role[2], role[3])?.UniqueId ?? 0
            };
            basic.EquipAvatarId = card.Guid;
            Cards.Add(card);
            sync.Items.Add(basic.ToProto());
            sync.Items.Add(card.ToProto());
            granted.Add(role);
        }
        if (kind == 1 && weapon is [2, _, _, _] && Inventory.Weapons.Values.All(i =>
                i.TemplateId != GameResourceTemplateId.FromGdpl(weapon)))
        {
            var item = await player.InventoryManager.AddWeaponItem(ItemTypeEnum.TYPE_WEAPON,
                weapon[1], weapon[2], weapon[3], sendPacket: false);
            if (item != null) Add(item, weapon);
        }
        if (kind == 2)
        {
            foreach (var piece in supports)
            {
                if (piece is not [3, _, _, _] || Inventory.SupportCards.Values.Any(i =>
                        i.TemplateId == GameResourceTemplateId.FromGdpl(piece))) continue;
                var item = await player.InventoryManager.AddSupportCardItem(piece[1], piece[2], piece[3], sendPacket: false);
                if (item != null) Add(item, piece);
            }
        }
        if (granted.Count == 0) return [];
        state.Grants |= bit;
        records[id] = state;
        OfflineState.Write(player, Ledger, records);
        Flag(1);
        if (state.Countdown) SyncExpiration(state);
        return RewardGrant.ToAwardArray(granted);

        void Add(BaseGameItemInfo item, uint[] tuple)
        {
            item.Expiration = state.Expiry;
            sync.Items.Add(item.ToProto());
            granted.Add(tuple);
        }
    }

    private IEnumerable<CharacterInfo> TrialCards() =>
        Cards.Where(c => c.TemplateId == GameResourceTemplateId.FromGdpl(role) && c.Expiration != 0);

    private IEnumerable<GameWeaponInfo> TrialWeapons(Trial state) =>
        Inventory.Weapons.Values.Where(i => i.Expiration != 0 &&
            (i.TemplateId == GameResourceTemplateId.FromGdpl(weapon) || i.UniqueId == state.DefaultWeapon));

    private IEnumerable<GameSupportCardInfo> TrialSupports() => Inventory.SupportCards.Values.Where(i =>
        i.Expiration != 0 && supports.Any(s => i.TemplateId == GameResourceTemplateId.FromGdpl(s)));

    internal static void OnStageClear(PlayerInstance player, NtfSyncPlayer sync, uint levelId)
    {
        foreach (var row in Rows("item/card/limited_time"))
            if (row["condition_timing"] is JsonArray { Count: >= 3 } rule &&
                rule[2] is JsonArray conditions && conditions.Any(c => Numbers(c) is [2, var stage] && stage == levelId))
                new OfflineLimitedTrial(player, sync, row).Update(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    internal bool Update(long now)
    {
        if (Read(1) != 1 || !Eligible(now)) return false;
        var records = OfflineState.Read<Dictionary<uint, Trial>>(player, Ledger);
        var state = records.GetValueOrDefault(id) ?? new Trial();
        if (state.Expiry == 0)
            state.Expiry = TrialCards().Select(c => c.Expiration).Concat(TrialWeapons(state).Select(w => w.Expiration))
                .Concat(TrialSupports().Select(s => s.Expiration)).DefaultIfEmpty().Min();
        if (state.Expiry <= now || !StartCountdown(state, now)) return false;
        SyncExpiration(state);
        records[id] = state;
        OfflineState.Write(player, Ledger, records);
        return true;
    }

    private void SyncExpiration(Trial state)
    {
        foreach (var card in TrialCards().Where(c => c.Expiration > state.Expiry))
        {
            card.Expiration = state.Expiry;
            sync.Items.Add(card.ToProto());
        }
        foreach (var item in TrialWeapons(state).Cast<BaseGameItemInfo>().Concat(TrialSupports()).Where(i => i.Expiration > state.Expiry))
        {
            item.Expiration = state.Expiry;
            sync.Items.Add(item.ToProto());
        }
    }
}
