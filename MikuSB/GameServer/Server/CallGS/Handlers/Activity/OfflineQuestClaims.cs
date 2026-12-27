using System.Globalization;
using System.Text.Json;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("Activity_QuickQuestAward")]
public sealed class Activity_QuickQuestAward : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var request = ActivityRequestParser.ReadRequest(param);
        var sync = new NtfSyncPlayer();
        var id = ActivityRequestParser.ReadId(request, "nId");
        IReadOnlyList<uint[]> rewards = [];
        if (OfflineActivityState.IsPublished(id) && GameData.ActivityData.TryGetValue(id, out var activity) &&
            request.TryGetProperty("tbIdList", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            rewards = await OfflineActivityQuests.ClaimAndSave(player, sync, activity,
                ActivityRequestParser.ReadIds(request, "tbIdList"));
        }
        await CallGSRouter.SendScript(connection, "Activity_QuickQuestAward",
            JsonSerializer.Serialize(new { nId = id, tbRewards = RewardGrant.ToAwardArray(rewards) }), sync);
    }
}

[CallGSApi("Extra_Mission_OpenTask")]
public sealed class Extra_Mission_OpenTask : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        ExtraMissionClaim.Apply(connection, param, "Extra_Mission_OpenTask");
}

[CallGSApi("Extra_Mission_GetTaskAward")]
public sealed class Extra_Mission_GetTaskAward : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        ExtraMissionClaim.Apply(connection, param, "Extra_Mission_GetTaskAward");
}

[CallGSApi("Extra_Mission_GetSumAward")]
public sealed class Extra_Mission_GetSumAward : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        ExtraMissionClaim.Apply(connection, param, "Extra_Mission_GetSumAward");
}

internal static class ExtraMissionClaim
{
    public static async Task Apply(Connection connection, string param, string action)
    {
        const string reply = "Activity_UpdateActiveWidget";
        var request = ActivityRequestParser.ReadRequest(param);
        var id = ActivityRequestParser.ReadId(request, "nActivityId");
        if (id == 0 ||
            !OfflineActivityState.IsPublished(id) || !GameData.ActivityData.TryGetValue(id, out var activity) ||
            activity.Class != "extra_mission" || activity.CustomData is not JArray tasks || tasks.Count != 8)
        {
            await Reject(connection);
            return;
        }

        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        if (OfflineDailyMissions.Refresh(player, sync))
            MikuSB.Database.DatabaseHelper.SaveDatabaseType(player.Data);
        var flags = RewardGrant.GetOrCreateAttr(player, OfflineActivityQuests.ExtraMissionGroup, id);
        uint index = 0;
        uint[][] rewards = [];
        uint flag;
        if (action == "Extra_Mission_GetSumAward")
        {
            if ((flags.Val & 127) != 127 || Enumerable.Range(1, 7).Any(i =>
                    !OfflineDailyMissions.IsExtraFinished(player, OfflineActivityQuests.GetExtraQuestId(activity, (uint)i))))
            {
                await Reject(connection);
                return;
            }
            flag = 1u << 31;
            rewards = ReadRewards(tasks[7]);
        }
        else
        {
            index = ActivityRequestParser.ReadId(request, "nTaskIdx");
            if (index is < 1 or > 7 || tasks[(int)index - 1] is not JArray task || task.Count < 2)
            {
                await Reject(connection);
                return;
            }
            var questId = OfflineActivityQuests.GetExtraQuestId(activity, index);
            var open = 1u << ((int)index - 1);
            if (action == "Extra_Mission_OpenTask")
            {
                if (questId == 0 || !HasStarted(task[0]))
                {
                    await Reject(connection);
                    return;
                }
                flag = open;
            }
            else
            {
                if ((flags.Val & open) == 0 || !OfflineDailyMissions.IsExtraFinished(player, questId))
                {
                    await Reject(connection);
                    return;
                }
                flag = open << 16;
                rewards = ReadRewards(task[1]);
            }
        }

        if ((flags.Val & flag) == 0)
        {
            await RewardGrant.GrantManyAsync(player, sync, rewards);
            flags.Val |= flag;
            RewardGrant.SyncAttr(player, sync, flags);
            RewardGrant.Save(player);
        }
        else
        {
            rewards = [];
        }
        OfflineDailyMissions.SyncPage(player, sync, extra: true);
        await CallGSRouter.SendScript(connection, reply,
            JsonSerializer.Serialize(new { nId = id, nActivityId = id, nTaskIdx = index, sAPI = action, tbAwards = rewards }), sync);
    }

    private static bool HasStarted(JToken value) =>
        DateTime.TryParseExact(value.Value<string>(), "yyyyMMddHHmm", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) && date <= DateTime.UtcNow.AddHours(8);

    private static uint[][] ReadRewards(JToken value) =>
        value is JArray rows ? rows.OfType<JArray>().Select(row => row.Values<uint>().ToArray()).ToArray() : [];

    private static Task Reject(Connection connection) =>
        CallGSRouter.SendScript(connection, "Activity_UpdateActiveWidget", """{"sErr":"error.BadParam"}""");
}
