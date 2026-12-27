using MikuSB.Database;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("PubGameEnter")]
public class PubGameEnter : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        const string action = "PubGameEnter";
        var request = HouseJson.ParseObject(param);
        if (!PubGameConfig.TryGetMode(request, out var mode) || PubGameConfig.GetLevel(connection.Player!) < mode.UnlockLevel)
        {
            await PubGameConfig.Reject(connection, action);
            return;
        }
        var sync = new NtfSyncPlayer();
        var seed = Random.Shared.Next(1, 1_000_000_000);
        await HouseAttr.SetAsync(connection, PubGameConfig.SeedSid, (uint)seed, sync);
        await HouseAttr.SetAsync(connection, PubGameConfig.ModeSid, (uint)(mode.Type * 10 + mode.Players), sync);
        var player = connection.Player!;
        var flags = (PubGameConfig.ReadFlag(request, "bIsGuide") ? 1u : 0u) |
            (PubGameConfig.ReadFlag(request, "bHasTry") ? 2u : 0u);
        HouseRound.Set(player, HouseRound.PubFlags, flags);
        HouseRound.Set(player, HouseRound.PubSeed, 0);
        DatabaseHelper.SaveDatabaseType(player.Data);
        var rsp = new JsonObject
        {
            ["FuncName"] = action,
            ["nSeed"] = seed,
            ["nModeType"] = mode.Type,
            ["bIsGuide"] = PubGameConfig.ReadFlag(request, "bIsGuide"),
            ["bHasTry"] = PubGameConfig.ReadFlag(request, "bHasTry")
        };
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Success(rsp), sync);
    }
}

[HouseFunc("PubGameMulExit")]
public class PubGameMulExit : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var sync = new NtfSyncPlayer();
        await HouseAttr.SetAsync(connection, PubGameConfig.SeedSid, 0, sync, deleteIfZero: true);
        HouseRound.Set(connection.Player!, HouseRound.PubSeed, 0);
        DatabaseHelper.SaveDatabaseType(connection.Player!.Data);
        var rsp = new JsonObject { ["FuncName"] = "PubGameMulExit" };
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Success(rsp), sync);
    }
}

[HouseFunc("PubGameSettlement")]
public class PubGameSettlement : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        const string action = "PubGameSettlement";
        var request = HouseJson.ParseObject(param);
        var player = connection.Player!;
        var seed = HouseJson.NumField(request, "nSeed");
        var rank = HouseJson.NumField(request, "nRank");
        if (!PubGameConfig.TryGetMode(request, out var mode) || rank < 1 || rank > mode.RankExp.Length ||
            seed <= 0 || HouseAttr.Read(player, PubGameConfig.ModeSid) != mode.Type * 10 + mode.Players)
        {
            await PubGameConfig.Reject(connection, action);
            return;
        }

        var sync = new NtfSyncPlayer();
        uint experience;
        if (HouseAttr.Read(player, PubGameConfig.SeedSid) == seed)
        {
            var flags = HouseRound.Read(player, HouseRound.PubFlags);
            var guide = (flags & 1) != 0 || PubGameConfig.ReadFlag(request, "bGuide");
            var expTable = (flags & 2) != 0 && mode.TrialExp.Length == mode.RankExp.Length ? mode.TrialExp : mode.RankExp;
            experience = guide ? 0u : expTable[rank - 1];
            var totalExp = HouseAttr.Read(player, PubGameConfig.ExperienceSid);
            await HouseAttr.SetAsync(connection, PubGameConfig.ExperienceSid, (uint)Math.Min((ulong)totalExp + experience, uint.MaxValue), sync);
            await HouseAttr.SetAsync(connection, PubGameConfig.SeedSid, 0, sync, deleteIfZero: true);
            if (experience > 0)
                OfflineActivityQuests.RecordEvent(player, sync, 338, 1, 1);
            HouseRound.Set(player, HouseRound.PubSeed, (uint)seed);
            HouseRound.Set(player, HouseRound.PubRank, (uint)rank);
            HouseRound.Set(player, HouseRound.PubExp, experience);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }
        else if (HouseRound.Read(player, HouseRound.PubSeed) == seed && HouseRound.Read(player, HouseRound.PubRank) == rank)
            experience = HouseRound.Read(player, HouseRound.PubExp);
        else
        {
            await PubGameConfig.Reject(connection, action);
            return;
        }

        var rsp = new JsonObject { ["FuncName"] = action, ["nExp"] = experience, ["nRank"] = rank, ["bWin"] = rank == 1 };
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Success(rsp), sync);
    }
}

[HouseFunc("PubGameGetReward")]
public class PubGameGetReward : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        const string action = "PubGameGetReward";
        var player = connection.Player!;
        var level = HouseJson.NumField(HouseJson.ParseObject(param), "nLevel");
        if (level is < 1 or > 60 || !PubGameConfig.Levels.TryGetValue(level, out var reward) ||
            level > PubGameConfig.GetLevel(player))
        {
            await PubGameConfig.Reject(connection, action);
            return;
        }
        var attrId = level <= 30 ? PubGameConfig.RewardFirstSid : PubGameConfig.RewardSecondSid;
        var bit = 1u << (level <= 30 ? level : level - 30);
        var claimed = HouseAttr.Read(player, attrId);
        if ((claimed & bit) != 0)
        {
            await PubGameConfig.Reject(connection, action);
            return;
        }
        var sync = new NtfSyncPlayer();
        await RewardGrant.GrantAsync(player, sync, reward.Reward);
        await HouseAttr.SetAsync(connection, attrId, claimed | bit, sync);
        RewardGrant.Save(player);
        var rsp = new JsonObject { ["FuncName"] = action, ["nLevel"] = level, ["tbReward"] = RewardGrant.ToAwardArray([reward.Reward]) };
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Success(rsp), sync);
    }
}

[HouseFunc("PubGameGetAchReward")]
public class PubGameGetAchReward : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        const string action = "PubGameGetAchReward";
        var player = connection.Player!;
        var id = (uint)Math.Max(0, HouseJson.NumField(HouseJson.ParseObject(param), "nAchId"));
        var sync = new NtfSyncPlayer();
        if (!PubGameConfig.Achievements.Contains(id) || await OfflineActivityQuests.ClaimQuest(player, sync, id) is not { } rewards)
        {
            await PubGameConfig.Reject(connection, action);
            return;
        }
        RewardGrant.Save(player);
        var rsp = new JsonObject { ["FuncName"] = action, ["nAchId"] = id, ["tbReward"] = RewardGrant.ToAwardArray(rewards) };
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Success(rsp), sync);
    }
}

[HouseFunc("PubGameAchievementFinish")]
public class PubGameAchievementFinish : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var player = connection.Player!;
        var id = (uint)Math.Max(0, HouseJson.NumField(HouseJson.ParseObject(param), "nId"));
        var sync = new NtfSyncPlayer();
        if (HouseAttr.Read(player, PubGameConfig.SeedSid) == 0 || (HouseRound.Read(player, HouseRound.PubFlags) & 1) != 0 ||
            !PubGameConfig.Achievements.Contains(id) || !OfflineActivityQuests.Complete(player, sync, id))
        {
            await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Reply("PubGameAchievementFinish", false));
            return;
        }
        DatabaseHelper.SaveDatabaseType(player.Data);
        var rsp = new JsonObject { ["FuncName"] = "PubGameAchievementFinish", ["nId"] = id };
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Success(rsp), sync);
    }
}

internal static class PubGameConfig
{
    internal const uint ExperienceSid = 16001;
    internal const uint RewardFirstSid = 16002;
    internal const uint RewardSecondSid = 16003;
    internal const uint SeedSid = 16006;
    internal const uint ModeSid = 16007;
    internal sealed record Mode(int Type, int Players, int UnlockLevel, uint[] RankExp, uint[] TrialExp);
    internal sealed record Level(uint Experience, uint[] Reward);

    internal static readonly Dictionary<int, Level> Levels = ReadTable("GuessPokerRewards", rows => rows.ToDictionary(
        row => row.GetProperty("Level").GetInt32(), row => new Level(row.GetProperty("Exp").GetUInt32(),
            ReadArray(row, "Reward"))));
    internal static readonly HashSet<uint> Achievements = ReadTable("GuessPokerAchv", rows =>
        rows.Select(row => row.GetProperty("ID").GetUInt32()).ToHashSet());
    private static readonly Dictionary<(int, int), Mode> Modes = ReadTable("GuessPokerMode", rows => rows.Select(row =>
        new Mode(row.GetProperty("ModeType").GetInt32(), row.GetProperty("PlayerNum").GetInt32(),
            row.GetProperty("UnlockLv").GetInt32(), ReadArray(row, "RankExp"), ReadArray(row, "TrialExp"))).ToDictionary(mode => (mode.Type, mode.Players)));

    internal static bool TryGetMode(JsonObject? request, out Mode mode) =>
        Modes.TryGetValue((HouseJson.NumField(request, "nModeType"), HouseJson.NumField(request, "nPlayerNum")), out mode!);

    internal static bool ReadFlag(JsonObject? request, string field) =>
        request?[field] is JsonValue value && value.TryGetValue<bool>(out var result) && result;

    internal static int GetLevel(PlayerInstance player)
    {
        var experience = HouseAttr.Read(player, ExperienceSid);
        var level = 1;
        while (level < Levels.Count && Levels.TryGetValue(level, out var config) && experience >= config.Experience)
        {
            experience -= config.Experience;
            level++;
        }
        return level;
    }

    internal static Task Reject(Connection connection, string action) => CallGSRouter.SendScript(connection,
        "House_Request", HouseRequestScript.Reply(action, false));

    private static T ReadTable<T>(string name, Func<JsonElement.ArrayEnumerator, T> load)
    {
        using var file = File.OpenRead(Path.Combine(OfflineActivityState.ResourceRoot, "house", "GuessPoker", name + ".json"));
        using var json = JsonDocument.Parse(file);
        return load(json.RootElement.EnumerateArray());
    }

    private static uint[] ReadArray(JsonElement row, string field) =>
        row.GetProperty(field).EnumerateArray().Select(value => value.GetUInt32()).ToArray();
}
