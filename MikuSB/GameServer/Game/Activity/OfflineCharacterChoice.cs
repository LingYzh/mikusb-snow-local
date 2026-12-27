using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineCharacterChoice
{
    public static async Task<JsonObject> Claim(PlayerInstance player, NtfSyncPlayer sync, ActivityExcel activity, JsonElement request)
    {
        var id = activity.Id;
        var selected = request.TryGetProperty("tbItem", out var item) && item.ValueKind == JsonValueKind.Array
            ? item.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out var part)
                ? part : 0).ToArray()
            : [];
        if (activity.CustomData is not JArray { Count: >= 2 } config || config[1] is not JArray choices)
            return Error(id, "error.BadParam");
        var reward = choices.OfType<JArray>().Select(row => row.Select(part => part.Value<uint>()).ToArray())
            .FirstOrDefault(row => row.Take(4).SequenceEqual(selected));
        if (reward is not { Length: >= 4 })
            return Error(id, "error.BadParam");

        var state = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, id * 10 + 3);
        if (state.Val != 0)
            return Error(id, "tip.ssr.Selected");
        if (config[0] is JArray requirements && requirements.OfType<JArray>().Any(condition =>
                condition.Count == 2 && condition[0].Value<uint>() == 2 &&
                !OfflineActivityQuests.HasStageClear(player, condition[1].Value<uint>())))
            return Error(id, "ui.TxtNotOpen");

        var card = GameData.CardData.Values.FirstOrDefault(entry => entry.Genre == reward[0] &&
            entry.Detail == reward[1] && entry.Particular == reward[2] && entry.Level == reward[3]);
        if (card is null)
            return Error(id, "error.BadParam");

        var template = GameResourceTemplateId.FromGdpl(reward);
        var selectedReward = new IReadOnlyList<uint>[] { reward };
        var actual = selectedReward;
        if (player.CharacterManager.CharacterData.Characters.Any(character => character.TemplateId == template))
            actual = card.SameConvert.Select(row => (IReadOnlyList<uint>)row.Select(value => (uint)value).ToArray()).ToArray();
        await RewardGrant.GrantManyAsync(player, sync, actual);
        state.Val = 1;
        RewardGrant.SyncAttr(player, sync, state);
        RewardGrant.Save(player);
        return new JsonObject
        {
            ["nId"] = id,
            ["tbRewards"] = RewardGrant.ToAwardArray(selectedReward),
            ["tbActualRewards"] = RewardGrant.ToAwardArray(actual)
        };
    }

    private static JsonObject Error(uint id, string code) => new() { ["nId"] = id, ["sErr"] = code };
}
