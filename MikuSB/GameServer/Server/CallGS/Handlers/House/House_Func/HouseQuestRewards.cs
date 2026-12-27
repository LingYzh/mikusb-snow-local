using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("HouseOverviewGetReward")]
[HouseFunc("GetWaterGunAchReward")]
[HouseFunc("GetWaterGunAllAchReward")]
[HouseFunc("ArcadeGameGetAchReward")]
[HouseFunc("CompleteAchievement")]
public sealed class HouseQuestRewards : IHouseFuncHandler
{
    internal enum OverviewState { Missing, Locked, Claimed, Full, Ready }

    internal static OverviewState Overview(PlayerInstance player, uint area, out uint task)
    {
        if (!GameData.HouseOverview.TryGetValue(area, out task) || !OfflineActivityQuests.HasReward(task))
            return OverviewState.Missing;
        if ((OfflineActivityQuests.ReadProgress(player, task) & 1) != 0) return OverviewState.Claimed;
        if (OfflineActivityQuests.Claimable(player, task) is not { } rewards) return OverviewState.Locked;

        // Each published overview quest grants one currency pack. Don't mark the quest
        // claimed if the ordinary saturating currency addition would discard any of it.
        if (rewards is [var row] && row is [4, _, _, _, ..])
        {
            var template = GameResourceTemplateId.FromGdpl(row);
            var currency = RewardGrant.CashId(template);
            ulong amount = row.Length >= 5 ? Math.Max(1u, row[4]) : 1;
            if (GameData.OtherItemData.TryGetValue(template, out var item) && item.LuaType == "cashbox")
            {
                currency = item.Param1;
                amount *= Math.Max(1u, item.Param2);
            }
            if (currency is 0 or > ushort.MaxValue) return OverviewState.Missing;
            var balance = player.Data.Attrs.FirstOrDefault(a =>
                a.Gid == RewardGrant.CashGroupId && a.Sid == 2 * currency + 1)?.Val ?? 0;
            if (amount > uint.MaxValue - balance) return OverviewState.Full;
        }
        return OverviewState.Ready;
    }

    public async Task Handle(Connection connection, string param)
    {
        if (HouseJson.ParseObject(param) is not { } request)
            return;
        var sync = new NtfSyncPlayer();
        var reply = await Process(connection.Player!, request, sync);
        await CallGSRouter.SendScript(connection, "House_Request", reply, sync);
    }

    internal static async Task<string> Process(PlayerInstance player, JsonObject request, NtfSyncPlayer sync)
    {
        var name = request["FuncName"]!.GetValue<string>();
        var response = new JsonObject();
        IEnumerable<uint> candidates;
        switch (name)
        {
            case "CompleteAchievement":
                // Only client-observed water-gun easter eggs are reported by type.
                var type = HouseJson.UInt(request["AchType"]);
                var egg = GameData.WaterGunAchievements.Values.FirstOrDefault(a => a.AchType == type && a.VerifyType == 2);
                var ok = egg != null && (OfflineActivityQuests.IsFinished(player, egg.ID) ||
                                          OfflineActivityQuests.Complete(player, sync, egg.ID));
                return HouseRequestScript.Reply(name, ok);
            case "HouseOverviewGetReward":
                var area = HouseJson.UInt(request["nAreaID"]);
                if (Overview(player, area, out var task) != OverviewState.Ready)
                    return HouseRequestScript.Reply(name, false);
                response["nAreaID"] = area;
                response["nTaskID"] = task;
                candidates = [task];
                break;
            case "GetWaterGunAllAchReward":
                candidates = GameData.WaterGunAchievements.Keys;
                break;
            case "GetWaterGunAchReward":
                var id = HouseJson.UInt(request["AchId"]);
                if (!GameData.WaterGunAchievements.ContainsKey(id))
                    return HouseRequestScript.Reply(name, false);
                response["AchId"] = id;
                candidates = [id];
                break;
            case "ArcadeGameGetAchReward":
                var index = HouseJson.NumField(request, "nAchId");
                if (index != -1 && !GameData.ArcadeAchievements.ContainsKey((uint)index))
                    return HouseRequestScript.Reply(name, false);
                response["nAchId"] = index;
                candidates = index == -1 ? GameData.ArcadeAchievements.Keys : [(uint)index];
                break;
            default:
                return HouseRequestScript.Reply(name, false);
        }

        var claimed = new JsonArray();
        var rewards = new List<uint[]>();
        foreach (var quest in candidates)
        {
            if (!OfflineActivityQuests.HasReward(quest) ||
                await OfflineActivityQuests.ClaimQuest(player, sync, quest) is not { } items)
                continue;
            rewards.AddRange(items);
            claimed.Add(quest);
        }
        if (claimed.Count == 0)
            return HouseRequestScript.Reply(name, false);
        RewardGrant.Save(player);
        response["tbReward"] = RewardGrant.ToAwardArray(rewards);
        if (name == "GetWaterGunAllAchReward")
            response["tbAchsGet"] = claimed;
        return HouseRequestScript.Reply(name, true, response);
    }
}
