using System.Text.Json;
using System.Text.Json.Serialization;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Community;

// A server-side outbox, never deserialized from a client packet. Each row must name one recipient.
internal static class LocalMailDelivery
{
    private sealed record Letter(ulong Mid, ulong Pid, uint Time, uint Expiration,
        string Title, string Message, string Sender, uint[][] Attachments);

    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true
    };

    internal static int Import(PlayerInstance player)
    {
        var path = Path.Combine(OfflineActivityState.ResourceRoot, "_Mod", "Local", "mail.json");
        try
        {
            if (!File.Exists(path)) return 0;
            using var source = File.OpenRead(path);
            if (source.Length is 0 or > 1024 * 1024) return 0;
            // Parse the entire file before touching the inbox. A truncated write delivers nothing.
            var rows = JsonSerializer.Deserialize<Letter[]>(source, Options);
            if (rows == null) return 0;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var letters = new List<Mail>();
            foreach (var row in rows)
            {
                if (row == null || row.Pid != (ulong)player.Uid || row.Mid is 0 or > long.MaxValue ||
                    row.Time == 0 || row.Time > now || row.Expiration <= now ||
                    row.Title is not { Length: > 0 and <= 128 } || row.Sender is not { Length: > 0 and <= 128 } ||
                    row.Message is not { Length: <= 4096 } || row.Attachments is not { Length: <= 64 } ||
                    row.Attachments.Any(r => r is not [_, _, _, _, _])) continue;
                var mail = new Mail
                {
                    Mid = row.Mid, Pid = row.Pid, Stat = MailStat.New, Time = row.Time, Expiration = row.Expiration,
                    Sender = row.Sender, Title = row.Title, Message = row.Message
                };
                foreach (var r in row.Attachments)
                    mail.Attachments.Add(new SimpleItem { G = r[0], D = r[1], P = r[2], L = r[3], Count = r[4] });
                letters.Add(mail);
            }
            return LocalMailbox.DeliverConfigured(player, letters, now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return 0;
        }
    }
}
