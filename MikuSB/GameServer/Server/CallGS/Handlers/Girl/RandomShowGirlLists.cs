using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("RandomShowGirl_Set")]
[CallGSApi("RandomShowGirl_SetGirlSkinInLevel")]
internal sealed class RandomShowGirlLists : OfflineImmediateAction
{
    internal override string ResponseApi(string api) => "";

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        var inLevel = api == "RandomShowGirl_SetGirlSkinInLevel";
        var ids = inLevel ? args : (args as JsonObject)?["tbItemId"];
        var forms = inLevel ? null : (args as JsonObject)?["tbForm"];
        if (!List(ids) || !inLevel && !List(forms)) return (Error(), null);
        var selected = Numbers(ids);
        var modes = Numbers(forms);
        if (selected.Length > 301 || selected.Any(id => !GirlSkin_Change.Owned(player, id)) ||
            !inLevel && (modes.Length != selected.Length || modes.Any(x => x > 1) ||
                forms is JsonArray a && a.Any(m => m is not JsonValue n || !n.TryGetValue<uint>(out _))))
            return (Error(), null);

        var sync = new NtfSyncPlayer();
        Replace(139, inLevel ? 600u : 0u, selected);
        if (!inLevel) Replace(188, 0, modes);
        if (sync.Custom.Count == 0) return (new JsonObject(), null);
        DatabaseHelper.SaveDatabaseType(player.Data);
        return (new JsonObject(), sync);

        // Lua serializes an empty selection as either [] or {}.
        static bool List(JsonNode? node) => node is JsonArray or JsonObject { Count: 0 };

        void Replace(uint group, uint first, uint[] values)
        {
            var existing = player.Data.Attrs.Where(x => x.Gid == group && x.Sid >= first && x.Sid <= first + 300)
                .ToDictionary(x => x.Sid);
            for (uint i = 0; i < values.Length; ++i)
            {
                existing.Remove(first + i, out var entry);
                if ((entry?.Val ?? 0) == values[i]) continue;
                entry ??= RewardGrant.GetOrCreateAttr(player, group, first + i);
                entry.Val = values[i];
                RewardGrant.SyncAttr(player, sync, entry);
            }
            foreach (var entry in existing.Values)
            {
                if (entry.Val == 0) continue;
                entry.Val = 0;
                RewardGrant.SyncAttr(player, sync, entry);
            }
        }
    }
}
