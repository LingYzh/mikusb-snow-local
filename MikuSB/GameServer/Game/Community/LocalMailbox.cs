using System.Runtime.CompilerServices;
using System.Text.Json;
using Google.Protobuf;
using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Community;

internal enum MailChange { Read, Collect, Delete }

internal static class LocalMailbox
{
    private const uint Slot = 402;
    internal const int ConfiguredInboxLimit = 100;
    private static readonly ConditionalWeakTable<PlayerGameData, SemaphoreSlim> Locks = new();
    private static SemaphoreSlim Gate(PlayerInstance player) => Locks.GetValue(player.Data, _ => new SemaphoreSlim(1, 1));

    private sealed class Inbox
    {
        // Preserve the complete server-owned message, including its 64-bit ID and typed attachments.
        public Dictionary<ulong, byte[]> Letters { get; set; } = [];
        public HashSet<ulong> Removed { get; set; } = [];
    }

    private static Inbox Read(PlayerInstance player)
    {
        var box = OfflineState.Read<Inbox>(player, Slot);
        if (box.Letters == null || box.Removed == null) throw new JsonException("Invalid local mailbox.");
        return box;
    }

    private static bool Owned(PlayerInstance player, Mail mail, ulong id) =>
        player.Uid > 0 && id is > 0 and <= long.MaxValue && mail.Mid == id && mail.Pid == (ulong)player.Uid &&
        !mail.IsDeleted && mail.Stat is MailStat.New or MailStat.Readed or MailStat.Geted;

    private static bool Active(Mail mail, long now) =>
        mail.Time <= now && (mail.Expiration == uint.MaxValue || mail.Expiration > now);

    // Only server code can deliver a message. None of the three client requests accepts a
    // title, reward, recipient or status, and deleted IDs remain reserved.
    internal static bool Deliver(PlayerInstance player, Mail mail)
    {
        if (!Owned(player, mail, mail.Mid) || mail.Stat != MailStat.New || mail.Time == 0 ||
            mail.Expiration <= mail.Time || mail.Attachments.Count > 64 ||
            mail.Attachments.Any(item => !MailAward.ValidItem(item))) return false;
        var gate = Gate(player);
        if (!gate.Wait(0)) return false;
        try
        {
            var inbox = Read(player);
            if (inbox.Removed.Contains(mail.Mid) || !inbox.Letters.TryAdd(mail.Mid, mail.ToByteArray())) return false;
            return CommunityStore.Write(player, Slot, inbox);
        }
        catch (JsonException) { return false; }
        finally { gate.Release(); }
    }

    // One commit per login, preserving existing letters, receipts and the IDs of removed letters.
    internal static int DeliverConfigured(PlayerInstance player, List<Mail> letters, long now)
    {
        if (letters.Count == 0) return 0;
        var gate = Gate(player);
        if (!gate.Wait(0)) return 0;
        try
        {
            var inbox = Read(player);
            var expired = new List<ulong>();
            foreach (var (id, bytes) in inbox.Letters)
            {
                if (bytes == null) continue;
                try
                {
                    var old = Mail.Parser.ParseFrom(bytes);
                    if (Owned(player, old, id) && old.Expiration < uint.MaxValue && old.Expiration <= now)
                        expired.Add(id);
                }
                catch (InvalidProtocolBufferException) { /* Keep an unreadable ID reserved. */ }
            }
            var count = 0;
            foreach (var mail in letters)
            {
                if (inbox.Letters.Count - expired.Count >= ConfiguredInboxLimit) break;
                if (inbox.Letters.ContainsKey(mail.Mid) || inbox.Removed.Contains(mail.Mid) ||
                    !Owned(player, mail, mail.Mid) || !Active(mail, now) || mail.Stat != MailStat.New ||
                    mail.Attachments.Any(item => !MailAward.ValidItem(item)) ||
                    !MailAward.CanDeliver(player, mail)) continue;
                inbox.Letters.Add(mail.Mid, mail.ToByteArray());
                count++;
            }
            if (count == 0) return 0;
            foreach (var id in expired)
            {
                inbox.Letters.Remove(id);
                inbox.Removed.Add(id);
            }
            return CommunityStore.Write(player, Slot, inbox) ? count : 0;
        }
        finally { gate.Release(); }
    }

    internal static List<Mail> Visible(PlayerInstance player)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var result = new List<Mail>();
        Inbox inbox;
        try { inbox = Read(player); }
        catch (JsonException) { return result; }
        foreach (var (id, bytes) in inbox.Letters)
        {
            if (bytes == null || inbox.Removed.Contains(id)) continue;
            try
            {
                var mail = Mail.Parser.ParseFrom(bytes);
                if (Owned(player, mail, id) && Active(mail, now)) result.Add(mail);
            }
            catch (InvalidProtocolBufferException)
            {
                // Hide a damaged letter without deleting its ID or allowing its rewards to be claimed.
            }
        }
        return result;
    }

    internal static bool HasSouvenir(PlayerInstance player, uint rikiId) =>
        rikiId > 0 && Visible(player).SelectMany(m => m.Attachments).Any(item =>
            item.G == 4 && item.D == 99 && MailAward.ValidItem(item) &&
            GameData.OtherItemData.TryGetValue(GameResourceTemplateId.FromGdpl(item.G, item.D, item.P, item.L), out var row) &&
            row.LuaType == "riki_souvenir_box" && row.Param1 == rikiId);

    internal static async Task<(Mail? Letter, NtfSyncPlayer? Sync)> Change(PlayerInstance player, ulong mid, MailChange action)
    {
        var gate = Gate(player);
        await gate.WaitAsync();
        try
        {
            var inbox = Read(player);
            if (inbox.Removed.Contains(mid) || !inbox.Letters.TryGetValue(mid, out var bytes) || bytes == null) return default;
            var mail = Mail.Parser.ParseFrom(bytes);
            if (!Owned(player, mail, mid) || !Active(mail, DateTimeOffset.UtcNow.ToUnixTimeSeconds())) return default;
            switch (action)
            {
                case MailChange.Read:
                    if (mail.Stat != MailStat.New) return (mail, null);
                    mail.Stat = MailStat.Readed;
                    inbox.Letters[mid] = mail.ToByteArray();
                    break;
                case MailChange.Delete:
                    if (mail.Stat == MailStat.New || mail.Attachments.Count > 0 && mail.Stat != MailStat.Geted) return default;
                    inbox.Letters.Remove(mid);
                    inbox.Removed.Add(mid);
                    mail.Stat = MailStat.Removed;
                    mail.IsDeleted = true;
                    break;
                case MailChange.Collect:
                    if (mail.Stat == MailStat.Geted || mail.Attachments.Count == 0) return default;
                    mail.Stat = MailStat.Geted;
                    inbox.Letters[mid] = mail.ToByteArray();
                    var sync = await MailAward.Grant(player, mail, () => OfflineState.Write(player, Slot, inbox), Slot);
                    return sync == null ? default : (mail, sync);
                default:
                    return default;
            }
            return CommunityStore.Write(player, Slot, inbox) ? (mail, null) : default;
        }
        catch (Exception e) when (e is JsonException or InvalidProtocolBufferException) { return default; }
        finally { gate.Release(); }
    }
}
