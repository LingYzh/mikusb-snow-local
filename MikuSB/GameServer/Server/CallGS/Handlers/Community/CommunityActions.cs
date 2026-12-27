using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Diagnostics;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Community;

[CallGSApi("Chat_BlockSettings")]
[CallGSApi("Chat_Report")]
[CallGSApi("FavMailLog")]
internal sealed class CommunityActions : OfflineImmediateAction
{
    internal const uint Slot = 403;
    internal sealed class LocalCounts
    {
        public uint[] ReportReasons { get; set; } = new uint[4];
        public uint[] ProfileReasons { get; set; } = new uint[4];
        public uint[] ChatChannels { get; set; } = new uint[4];
        public long LastReport { get; set; }
        public uint Removed { get; set; }
        public uint Recovered { get; set; }
        public uint Played { get; set; }
        public uint Skipped { get; set; }
    }

    internal override string ResponseApi(string api) => api == "Chat_BlockSettings" ? api : "";

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        if (player?.Connection is not { } connection || CommunityLogin.Active(connection) != player)
            return (LocalTables.Error(), null);
        if (api == "Chat_BlockSettings")
        {
            if (args is not JsonArray { Count: 4 } switches ||
                switches.Any(node => node is not JsonValue v || !v.TryGetValue<uint>(out var n) || n > 1))
                return (LocalTables.Error(), null);
            var values = LocalTables.Numbers(switches);
            var sync = new NtfSyncPlayer();
            var original = player.Data.Attrs.Where(a => a.Gid == 126 && a.Sid is >= 1 and <= 4)
                .ToDictionary(a => a.Sid, a => a.Val);
            for (uint i = 1; i <= 4; i++)
            {
                var attr = RewardGrant.GetOrCreateAttr(player, 126, i);
                attr.Val = values[i - 1];
                RewardGrant.SyncAttr(player, sync, attr);
            }
            if (!DatabaseHelper.TrySaveDatabaseType(player.Data))
            {
                player.Data.Attrs.RemoveAll(a => a.Gid == 126 && a.Sid is >= 1 and <= 4 && !original.ContainsKey(a.Sid));
                foreach (var (sid, old) in original) RewardGrant.GetOrCreateAttr(player, 126, sid).Val = old;
                return (LocalTables.Error(), null);
            }
            return (new JsonObject { ["tbType"] = switches.DeepClone() }, sync);
        }

        // Lua has no s2c callback for either log. Persist only bounded local counts. Never
        // retain the reported text, player name, mail title, sequence name or a remote ticket.
        LocalCounts counts;
        try { counts = OfflineState.Read<LocalCounts>(player, Slot); }
        catch (JsonException) { return (LocalTables.Error(), null); }
        if (api == "Chat_Report")
        {
            var reason = LocalTables.Value(args, "Reason");
            var id = LocalTables.Value(args, "Pid");
            var kind = LocalTables.Value(args, "Type");
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (id is 0 or > int.MaxValue || id == player.Uid || reason is < 1 or > 4 || kind is < 1 or > 4 ||
                counts.ReportReasons is not { Length: 4 } || counts.ChatChannels is not { Length: 4 } ||
                now - counts.LastReport < 15 ||
                !LocalFriends.ServerContact((int)id) && LocalFriends.Existing((int)id) == null)
                return (LocalTables.Error(), null);
            counts.ReportReasons[reason - 1] = Add(counts.ReportReasons[reason - 1]);
            counts.ChatChannels[kind - 1] = Add(counts.ChatChannels[kind - 1]);
            counts.LastReport = now;
        }
        else if (api == "FavMailLog" && args is JsonObject obj && obj["tbLog"] is JsonObject log)
        {
            if (log["FavorMailAction"] is JsonArray { Count: 4 } action &&
                action[0] is JsonValue id && id.TryGetValue<long>(out var mid) && mid != 0 &&
                ScriptRequest.UInt(action[1]) is 1 or 2)
            {
                if (ScriptRequest.UInt(action[1]) == 1) counts.Removed = Add(counts.Removed);
                else counts.Recovered = Add(counts.Recovered);
            }
            else if (log["AnimePlay"] is JsonArray { Count: 3 } anime && ScriptRequest.UInt(anime[0]) is 1 or 2 &&
                     ScriptRequest.Text(anime[1]) is { Length: > 0 } &&
                     anime[2] is JsonValue flag && flag.TryGetValue<uint>(out var skipped) && skipped <= 1)
            {
                counts.Played = Add(counts.Played);
                if (skipped == 1) counts.Skipped = Add(counts.Skipped);
            }
            else return (LocalTables.Error(), null);
        }
        else return (LocalTables.Error(), null);

        OfflineState.Write(player, Slot, counts);
        if (api == "Chat_Report") LocalFeedback.ChatReport();
        return (new JsonObject { ["localOnly"] = true }, null);
    }

    private static uint Add(uint value) => value == uint.MaxValue ? value : value + 1;
}
