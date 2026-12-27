using System.Text.Json;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.ActivityRequestParser;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Achievement;

public abstract class DailyAchievementClaim : ICallGSHandler
{
    protected abstract string Api { get; }

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = ReadRequest(param);
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var quick = Api == "Achievement_QuickGetReward";
        var id = ReadId(request, "nId");
        var group = ReadId(request, "nType");
        var tasks = ReadIds(request, "tbIdList");
        List<IReadOnlyList<uint[]>> groups = [];
        using (var payout = new AchievementPayout(player))
        {
            if (quick && group == 1)
            {
                var tiers = ReadIds(request, "tbPointList");
                groups = await OfflineDailyAchievements.Claim(player, sync, tasks, tiers, payout);
            }
            else if (quick && group is >= 2 and <= 4)
                groups = await new OfflineAchievements(player, sync).Claim(tasks, group, payout);
            else if (Api == "AchievementPoint_GetReward" && ReadId(request, "nGroup") == 1)
                groups = await OfflineDailyAchievements.Claim(player, sync, [], [ReadId(request, "nIndex")], payout);
            else if (Api == "Achievement_GetReward")
                groups = GameData.DailyAchievements.ContainsKey(id)
                    ? await OfflineDailyAchievements.Claim(player, sync, [id], [], payout)
                    : await new OfflineAchievements(player, sync).Claim([id], 0, payout);

            if ((sync.Custom.Count > 0 || groups.Count > 0) && !payout.Commit(sync))
            {
                groups.Clear();
                sync = new NtfSyncPlayer();
            }
        }
        var payload = quick
            ? JsonSerializer.Serialize(new { tbRewards = groups })
            : JsonSerializer.Serialize(new { tbRewards = groups.SelectMany(group => group) });
        await CallGSRouter.SendScript(connection, Api, payload, sync);
    }
}

[CallGSApi("Achievement_GetReward")]
public sealed class Achievement_GetReward : DailyAchievementClaim
{
    protected override string Api => "Achievement_GetReward";
}

[CallGSApi("AchievementPoint_GetReward")]
public sealed class AchievementPoint_GetReward : DailyAchievementClaim
{
    protected override string Api => "AchievementPoint_GetReward";
}

[CallGSApi("Achievement_QuickGetReward")]
public sealed class Achievement_QuickGetReward : DailyAchievementClaim
{
    protected override string Api => "Achievement_QuickGetReward";
}
