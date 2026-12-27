using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlSpine_ChildUnLock")]
[CallGSApi("GirlSpine_ChildNodeReset")]
[CallGSApi("GirlSpine_MasterUnlock")]
internal class GirlSpine_ChildUnLock : OfflineActionHandler
{
    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        var id = Value(args, "pId");
        if (id == 0 || player.CharacterManager.GetCharacterByGUID(id) is not { Count: > 0, Expiration: 0 } card)
            return (Error(), null);
        var detail = (uint)(card.TemplateId >> 16 & 0xffff);
        var particular = (uint)(card.TemplateId >> 32 & 0xffff);
        var tpl = GameData.CardData.Values.FirstOrDefault(t => t.Detail == detail && t.Particular == particular);
        if (tpl == null || !GameData.SpineData.TryGetValue(tpl.SpineId, out var spine) ||
            SpineStrData.Read(player, detail) is not { } records)
            return (Error(), null);

        var key = particular.ToString();
        var state = records.GetValueOrDefault(key) ?? new SpineStrData();
        if (state.Tbn == null || state.Tbn.Any(x => x < 0) || state.Ns is < 0 or > 6)
            return (Error(), null);
        while (state.Tbn.Count < 2) state.Tbn.Add(0);

        var sync = new NtfSyncPlayer();
        using var receipt = new CardProgressReceipt(player, card);
        var operation = new SpineProgression(card, spine, state);
        JsonObject result;
        if (api == "GirlSpine_ChildNodeReset")
        {
            if (!operation.TryReset(out var credits)) return (Error(), null);
            result = new JsonObject { ["D"] = detail, ["tbItem"] = RewardGrant.ToAwardArray(credits) };
        }
        else
        {
            var request = (JsonObject)args!;
            var (branch, nodes) = api switch
            {
                "GirlSpine_UnlockNodeOneKey" => (Value(request, "nIdx"), Numbers(request["tbOneKey"])),
                "GirlSpine_MasterUnlock" => (operation.ActiveBranch, new[] { Value(request, "NodeId") }),
                _ => (Value(request["tbInfo"], "Indx"), new[] { Value(request["tbInfo"], "InSubIdx") })
            };
            receipt.Watch(player.InventoryManager.GetNormalItemByTemplateId(GameResourceTemplateId.FromGdpl(5, 9, 1, 2)));
            receipt.Watch(player.InventoryManager.GetNormalItemByTemplateId(GameResourceTemplateId.FromGdpl(5, 9, 1, 3)));
            if (operation.Unlock(player, sync, branch, nodes) is { } error) return (Error(error), null);
            OfflineActivityQuests.RecordNerveProgress(player, sync);
            result = new JsonObject { ["tb"] = new JsonObject {
                ["D"] = detail, ["pId"] = id, ["MastIdx"] = branch, ["SubIdx"] = nodes[^1] } };
        }
        sync.Items.Add(card.ToProto());
        records[key] = state;
        var update = SpineStrData.Set(player, detail, records);
        if (!receipt.Commit()) return (Error(), null);
        await player.SendPacket(CmdIds.NtfSetStrAttr, update);
        return (result, sync);
    }
}

internal sealed class SpineStrData
{
    internal const uint Group = 30;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Other { get; set; }

    [JsonPropertyName("ns")]
    public int Ns { get; set; } = 0;

    [JsonPropertyName("tbn")]
    public List<int> Tbn { get; set; } = [0, 0];

    [JsonPropertyName("tbr")]
    public List<int> Tbr { get; set; } = [];

    internal static Dictionary<string, SpineStrData>? Read(PlayerInstance player, uint detail)
    {
        var json = player.Data.StrAttrs.FirstOrDefault(x => x.Gid == Group && x.Sid == detail)?.Val;
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, SpineStrData>>(json ?? "{}");
        }
        catch (JsonException) { return null; }
    }

    internal static NtfSetStrAttr Set(PlayerInstance player, uint detail, Dictionary<string, SpineStrData> records)
    {
        var json = JsonSerializer.Serialize(records);
        player.SetStrAttr(Group, detail, json);
        return new NtfSetStrAttr { Gid = Group, Sid = detail, Val = json };
    }
}
