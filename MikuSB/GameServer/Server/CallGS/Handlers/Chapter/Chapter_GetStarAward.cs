using System.Numerics;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

[CallGSApi("Chapter_GetStarAward")]
public sealed class Chapter_GetStarAward : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var sync = new NtfSyncPlayer();
        var awards = await Claim(connection.Player!, ScriptRequest.Parse(param), sync);
        var response = awards.Count == 0 ? """{"sErr":"error.BadParam"}""" : new JsonObject { ["tbAward"] = awards }.ToJsonString();
        await CallGSRouter.SendScript(connection, "Chapter_GetStarAward", response, sync);
    }

    internal static async Task<JsonArray> Claim(PlayerInstance player, JsonObject? request, NtfSyncPlayer sync)
    {
        var chapterId = ScriptRequest.UInt(request?["nChapterID"]);
        var difficulty = ScriptRequest.UInt(request?["nDifficult"]);
        if (request?["bMain"] is not JsonValue main || !main.TryGetValue<bool>(out var isMain) || !isMain ||
            !GameData.MainChapters.TryGetValue((chapterId, difficulty), out var chapter) ||
            request["nIndex"] is not JsonValue key || !key.TryGetValue<int>(out var index) ||
            index is 0 or < -1 || index > chapter.Awards.Count || chapter.Awards.Count == 0)
            return [];

        var sid = chapterId << 8 | difficulty;
        var flags = player.Data.Attrs.FirstOrDefault(a => a.Gid == 20 && a.Sid == sid)?.Val ?? 0;
        var stars = 0;
        foreach (var attr in player.Data.Attrs)
            if (attr.Gid == 21 && chapter.LevelIds.Contains(attr.Sid) &&
                GameData.ChapterLevelData.TryGetValue(attr.Sid, out var level))
                stars += BitOperations.PopCount(attr.Val & level.StarMask);

        var rewards = new List<List<uint>>();
        for (var i = 1; i <= chapter.Awards.Count && i < 32; i++)
        {
            var bit = 1u << i;
            var tier = chapter.Awards[i - 1];
            if ((index != -1 && index != i) || (flags & bit) != 0 || stars < tier.Stars || tier.Rewards.Count == 0)
                continue;
            flags |= bit;
            rewards.AddRange(tier.Rewards);
        }
        if (rewards.Count == 0)
            return [];

        await RewardGrant.GrantManyAsync(player, sync, rewards);
        var mask = RewardGrant.GetOrCreateAttr(player, 20, sid);
        mask.Val = flags;
        RewardGrant.SyncAttr(player, sync, mask);
        RewardGrant.Save(player);
        return RewardGrant.ToAwardArray(rewards);
    }
}
