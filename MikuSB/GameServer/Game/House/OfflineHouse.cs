using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.House;

// The client keeps a room -> resident table and a separate room number for each resident.
internal sealed partial class OfflineHouse(PlayerInstance player, NtfSyncPlayer? sync)
{
    private const uint Group = 101;
    private const uint BedroomBase = 2550;
    private const uint RoomCount = 24;
    private const uint RoomsPerFloor = 8;
    private const uint Registered = 100;
    private const uint DailyGirl = 2601;
    private const uint CalendarGroup = 10009;
    private const uint TalkDay = 20120;

    private readonly Dictionary<uint, PlayerAttr> attrs = player.Data.Attrs
        .Where(a => a.Gid == Group).ToDictionary(a => a.Sid);

    public bool Changed { get; private set; }
    private uint Read(uint sid) => attrs.GetValueOrDefault(sid)?.Val ?? 0;
    private void Set(uint sid, uint value)
    {
        if (Read(sid) == value)
            return;
        if (!attrs.TryGetValue(sid, out var attr))
        {
            attrs[sid] = attr = new PlayerAttr { Gid = Group, Sid = sid };
            player.Data.Attrs.Add(attr);
        }
        attr.Val = value;
        if (sync != null)
            RewardGrant.SyncAttr(player, sync, attr);
        Changed = true;
    }

    private static bool IsRoom(uint room) => room is >= 1 and <= RoomCount;
    public uint Room(uint girl) => Read(girl * 50 + 1);
    private uint Resident(uint room) => Read(BedroomBase + room);
    private bool IsResident(uint girl) => GameData.BedroomGirls.Contains(girl) &&
        IsRoom(Room(girl)) && Resident(Room(girl)) == girl;

    public void RepairRooms()
    {
        // Older registrations assigned the slot but left room 100 on the resident.
        // Prefer an existing reciprocal pair, then the first occupied slot.
        for (uint room = 1; room <= RoomCount; room++)
        {
            var girl = Resident(room);
            if (!GameData.BedroomGirls.Contains(girl))
                continue;
            if (IsResident(girl) && Room(girl) != room)
                Set(BedroomBase + room, 0);
            else
                Set(girl * 50 + 1, room);
        }
        foreach (var girl in GameData.BedroomGirls)
        {
            var room = Room(girl);
            if (!IsRoom(room) || Resident(room) == girl)
                continue;
            if (Resident(room) == 0)
                Set(BedroomBase + room, girl);
            else
                Set(girl * 50 + 1, Registered);
        }
    }

    public bool Register(uint girl, uint floor)
    {
        if (!GameData.BedroomGirls.Contains(girl) || floor is < 2 or > 4)
            return false;
        if (IsResident(girl))
            return true;
        var first = (floor - 2) * RoomsPerFloor + 1;
        for (var room = first; room < first + RoomsPerFloor; room++)
            if (Resident(room) == 0)
                return Move(girl, room);
        Set(girl * 50 + 1, Registered);
        return true;
    }

    public bool Move(uint girl, uint room)
    {
        if (!GameData.BedroomGirls.Contains(girl) || (!IsRoom(room) && room != Registered))
            return false;
        var old = IsResident(girl) ? Room(girl) : Registered;
        if (room == Registered && Room(girl) == 0)
            return false;
        var other = IsRoom(room) ? Resident(room) : 0;
        if (other != 0 && !GameData.BedroomGirls.Contains(other))
            return false;
        if (IsRoom(old) && old != room)
            Set(BedroomBase + old, other);
        if (other != 0 && other != girl)
            Set(other * 50 + 1, old);
        if (IsRoom(room))
            Set(BedroomBase + room, girl);
        Set(girl * 50 + 1, room);
        return true;
    }

    public bool Leave(uint girl, uint room) =>
        IsRoom(room) && IsResident(girl) && Room(girl) == room && Move(girl, Registered);

    public bool Swap(uint first, uint second)
    {
        if (!IsRoom(first) || !IsRoom(second) || first == second)
            return false;
        return Resident(first) != 0 ? Move(Resident(first), second) : Move(Resident(second), first);
    }

    private static (uint Sid, int Shift) StoryBits(uint girl, uint story)
    {
        var offset = story switch { <= 15 => 5u, <= 30 => 21u, _ => 22u };
        return (girl * 50 + offset, (int)((story - 1) % 15 + 1) * 2);
    }

    private bool IsRead(uint girl, uint story)
    {
        var (sid, shift) = StoryBits(girl, story);
        return ((Read(sid) >> shift) & 3) == 1;
    }

    private bool Eligible(HouseDailyTalkExcel row)
    {
        if (row.PreLevel is > 0 && !OfflineActivityQuests.HasStageClear(player, row.PreLevel.Value))
            return false;
        if (row.PreStory is [var girl, var story] && !IsRead(girl, story))
            return false;
        if (row.Furnitures.Any(id => !HasFurniture(id)))
            return false;
        if (row.NeedItem is [var genre, var detail, var particular, var level])
        {
            var id = GameResourceTemplateId.FromGdpl(genre, detail, particular, level);
            var inventory = player.InventoryManager.InventoryData;
            return inventory.Skins.Values.Any(item => item.TemplateId == id) ||
                   inventory.Items.Values.Any(item => item.TemplateId == id && item.ItemCount != 0);
        }
        return true;
    }

    public void RefreshEvent(uint day)
    {
        if (GameData.HouseDailyTalks.Count == 0)
            return;
        var date = RewardGrant.GetOrCreateAttr(player, CalendarGroup, TalkDay);
        var previous = Read(DailyGirl);
        // An even stamp indicates a pending day, an odd stamp records consumption.
        var consumed = date.Val == day * 2 + 1;
        if (date.Val == day * 2 && IsResident(previous) &&
            GameData.HouseDailyTalks.TryGetValue(previous, out var available) &&
            available.Any(row => row.StoryId == Read(previous * 50 + 3) && Eligible(row)))
            return;

        foreach (var girl in GameData.HouseDailyTalks.Keys)
            Set(girl * 50 + 3, 0);
        Set(DailyGirl, 0);
        if (consumed)
            return;
        if (date.Val != day * 2)
        {
            date.Val = day * 2;
            Changed = true;
        }
        var residents = GameData.HouseDailyTalks.Keys.Where(IsResident).Order().ToArray();
        if (residents.Length == 0)
            return;

        // Rotate residents on the offline day boundary. Prefer unread, eligible stories.
        var seed = (uint)player.Data.Uid + day;
        HouseDailyTalkExcel? repeat = null;
        for (var i = 0; i < residents.Length; i++)
        {
            var girl = residents[(seed + i) % residents.Length];
            var choices = GameData.HouseDailyTalks[girl].Where(Eligible).ToArray();
            if (choices.Length == 0)
                continue;
            var unread = choices.Where(row => !IsRead(girl, row.StoryId)).ToArray();
            if (unread.Length == 0)
            {
                repeat ??= choices[seed % choices.Length];
                continue;
            }
            var priority = unread.Max(row => row.HigherOrder ?? 0);
            var preferred = unread.Where(row => (row.HigherOrder ?? 0) == priority).ToArray();
            Assign(preferred[seed % preferred.Length]);
            return;
        }
        if (repeat != null)
            Assign(repeat);

        void Assign(HouseDailyTalkExcel row)
        {
            Set(DailyGirl, row.GirlId);
            Set(row.GirlId * 50 + 3, row.StoryId);
        }
    }

    public uint DoDailyTalk(uint girl, uint day)
    {
        RefreshEvent(day);
        if (sync == null || !IsResident(girl) || Read(DailyGirl) != girl)
            return 0;
        var story = Read(girl * 50 + 3);
        if (story is 0 or > 45)
            return 0;
        var (sid, shift) = StoryBits(girl, story);
        Set(sid, (Read(sid) & ~(3u << shift)) | (1u << shift));
        Set(girl * 50 + 3, 0);
        Set(DailyGirl, 0);
        RewardGrant.GetOrCreateAttr(player, CalendarGroup, TalkDay).Val = day * 2 + 1;
        // The offline base is 100 points. The house level table supplies the percentage bonus.
        ApplyFavorPoints(girl, 100 + (Read(3111) & 1023), 0);
        RecordProgress();
        OfflineActivityQuests.RecordEvent(player, sync, 120, girl, 1);
        return story;
    }
}
