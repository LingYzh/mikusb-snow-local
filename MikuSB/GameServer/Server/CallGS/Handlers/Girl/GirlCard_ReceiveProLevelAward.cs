using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlCard_ReceiveProLevelAward")]
public sealed class GirlCard_ReceiveProLevelAward : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var sync = new NtfSyncPlayer();
        var (award, update) = await Claim(connection.Player!, ScriptRequest.Parse(param), sync);
        if (update != null)
            await connection.Player!.SendPacket(CmdIds.NtfSetStrAttr, update);
        var response = update == null ? """{"sErr":"error.BadParam"}""" : new JsonObject { ["tbAward"] = award }.ToJsonString();
        await CallGSRouter.SendScript(connection, "GirlCard_ReceiveProLevelAward", response, sync);
    }

    internal static async Task<(JsonArray Award, NtfSetStrAttr? Update)> Claim(
        PlayerInstance player, JsonObject? request, NtfSyncPlayer sync)
    {
        var guid = ScriptRequest.UInt(request?["nID"]);
        var level = ScriptRequest.UInt(request?["nProLevel"]);
        if (guid == 0 || request!["nProLevel"] != null && level == 0 ||
            player.CharacterManager.GetCharacterByGUID(guid) is not { Expiration: 0, ProLevel: > 0 } card ||
            level > card.ProLevel || !GameData.CardProLevels.TryGetValue(card.TemplateId, out var config))
            return ([], null);

        // Spine.GetReceiveData reads tbr from the same per-girl record as the nerve nodes.
        var detail = config.GDPL[1];
        var key = config.GDPL[2].ToString();
        var json = player.Data.StrAttrs.FirstOrDefault(a => a.Gid == SpineStrData.Group && a.Sid == detail)?.Val;
        Dictionary<string, SpineStrData>? records;
        try
        {
            records = JsonSerializer.Deserialize<Dictionary<string, SpineStrData>>(json ?? "{}");
        }
        catch (JsonException)
        {
            return ([], null);
        }
        if (records == null)
            return ([], null);
        var entry = records.GetValueOrDefault(key) ?? new SpineStrData();
        var rewards = new List<List<uint>>();
        var tiers = new[] { config.Award1, config.Award2, config.Award3 };
        for (var i = 0; i < tiers.Length && i < card.ProLevel; i++)
        {
            if (level != 0 && level != i + 1 || tiers[i].Count == 0 || entry.Tbr.ElementAtOrDefault(i) != 0)
                continue;
            while (entry.Tbr.Count <= i)
                entry.Tbr.Add(0);
            entry.Tbr[i] = 1;
            rewards.AddRange(tiers[i]);
        }
        if (rewards.Count == 0)
            return ([], null);

        await RewardGrant.GrantManyAsync(player, sync, rewards);
        records[key] = entry;
        var value = JsonSerializer.Serialize(records);
        player.SetStrAttr(SpineStrData.Group, detail, value);
        RewardGrant.Save(player);
        return (RewardGrant.ToAwardArray(rewards), new NtfSetStrAttr { Gid = SpineStrData.Group, Sid = detail, Val = value });
    }
}
