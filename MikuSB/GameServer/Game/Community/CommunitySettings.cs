using System.Globalization;
using System.Text;
using System.Text.Json;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Community;

internal sealed class CommunitySettings
{
    internal const uint Slot = 401;
    internal static CommunitySettings Read(PlayerInstance player)
    {
        var settings = OfflineState.Read<CommunitySettings>(player, Slot);
        if (settings.Roster == null || settings.Roster.Values.Any(val => val == null))
            throw new JsonException("Invalid local roster.");
        return settings;
    }
    public bool BlockRequests { get; set; }
    public Dictionary<string, string> Roster { get; set; } = [];
    public uint NewGuide { get; set; }

    internal static AccountInfo Account(PlayerInstance player)
    {
        var guide = Read(player).NewGuide;
        if (player.Data.Attrs.Any(a => a.Gid == 4 && a.Sid == 0 && a.Val >= 5)) guide = 1;
        return new AccountInfo
        {
            Pid = (ulong)player.Uid,
            Account = PlayerGameData.NormalizeDisplayName(player.Data.Name),
            NewGuide = guide
        };
    }

    internal static bool CompleteGuide(PlayerInstance player, NtfSyncPlayer sync)
    {
        var settings = Read(player);
        var existing = player.Data.Attrs.FirstOrDefault(a => a.Gid == 4 && a.Sid == 0);
        var guide = existing ?? new PlayerAttr { Gid = 4, Sid = 0 };
        if (existing == null) player.Data.Attrs.Add(guide);
        var previous = guide.Val;
        guide.Val = Math.Max(guide.Val, 5);
        settings.NewGuide = 1;
        if (!CommunityStore.Write(player, Slot, settings))
        {
            if (existing == null) player.Data.Attrs.Remove(guide);
            else guide.Val = previous;
            return false;
        }
        RewardGrant.SyncAttr(player, sync, guide);
        return true;
    }

    // Misc/Lib.lua TextLength counts a non-ASCII scalar as two. This is a local
    // input check only. No content or token is forwarded to a moderation service.
    internal static bool AcceptText(string value, int limit = 40)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > limit) return false;
        var length = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune.Value is '|' or '\\' or '/' or ';' or 0xfffd ||
                Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or
                    UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) return false;
            length += rune.IsAscii ? 1 : 2;
            if (length > limit) return false;
        }
        return LocalWordFilter.Allows(value);
    }

    internal static bool Resign(PlayerInstance player, string value)
    {
        if (!AcceptText(value)) return false;
        var old = player.Data.Signature;
        player.Data.Signature = value;
        if (DatabaseHelper.TrySaveDatabaseType(player.Data)) return true;
        player.Data.Signature = old;
        return false;
    }

    internal CustomRoster ToRoster(PlayerInstance player)
    {
        var result = new CustomRoster { Pid = (ulong)player.Uid };
        result.Roster.Add(Roster);
        return result;
    }

    internal static CustomRoster? SetRoster(PlayerInstance player, byte[] data)
    {
        // Both forms carry only a name and its key. Bind the owner to the session.
        CustomRoster delta;
        if (data.Length > 0 && data[0] == 10)
        {
            var fields = StringArray.Parser.ParseFrom(data).List;
            if (fields.Count != 2) return null;
            delta = new CustomRoster { Pid = (ulong)player.Uid, Roster = { [fields[0]] = fields[1] } };
        }
        else
        {
            delta = CustomRoster.Parser.ParseFrom(data);
            if (delta.Pid != 0 && delta.Pid != (ulong)player.Uid) return null;
            delta.Pid = (ulong)player.Uid;
        }
        if (delta.Roster.Count is 0 or > 64) return null;
        var settings = Read(player);
        foreach (var (key, value) in delta.Roster)
        {
            if (key.Length is 0 or > 128 || string.IsNullOrWhiteSpace(key) || key.Any(char.IsControl)) return null;
            if (value.Length == 0) settings.Roster.Remove(key);
            else if (AcceptText(value)) settings.Roster[key] = value;
            else return null;
        }
        return settings.Roster.Count <= 4096 && CommunityStore.Write(player, Slot, settings) ? delta : null;
    }
}
