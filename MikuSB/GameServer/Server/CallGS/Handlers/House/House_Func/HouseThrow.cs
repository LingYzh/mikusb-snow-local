using System.Text.Json;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("GameEnterMainUI")]
public class ThrowGameEnterMainUI : IHouseFuncHandler
{
    public Task Handle(Connection connection, string param) =>
        CallGSRouter.SendScript(connection, "House_Request", Menu());

    internal static string Menu()
    {
        if (Roster() is not { } roster) return HouseRequestScript.Reply("GameEnterMainUI", false);
        var blocked = new JsonArray();
        foreach (var id in roster.Blocked) blocked.Add(id);
        return HouseRequestScript.Reply("GameEnterMainUI", true, new() { ["tblockGirlList"] = blocked });
    }

    // HouseThrowMgr cycles normal levels and excludes the previous girl at the start
    // of the next challenge. It needs a tutorial and at least two playable girls.
    internal static (HashSet<uint> Playable, uint[] Blocked)? Roster()
    {
        var levels = LocalTables.Rows("house/Throw/ThrowNormalLevel");
        var tutorial = LocalTables.Value(levels.FirstOrDefault(row => LocalTables.Value(row, "LevelID") == 101), "GirlID");
        var normal = levels.Where(row => LocalTables.Value(row, "LevelID") is > 0 and < 101)
            .Select(row => LocalTables.Value(row, "GirlID")).ToHashSet();
        var playable = new HashSet<uint>();
        var blocked = new SortedSet<uint>();
        foreach (var girl in LocalTables.Rows("house/Throw/ThrowGirl"))
        {
            var id = LocalTables.Value(girl, "GirlID");
            if (id == 0) continue;
            if (normal.Contains(id) && girl["ChallengeLevel"] is JsonObject weights &&
                weights.Any(entry => ScriptRequest.UInt(entry.Value) != 0))
                playable.Add(id);
            else
                blocked.Add(id);
        }
        return playable.Count >= 2 && playable.Contains(tutorial) ? (playable, blocked.ToArray()) : null;
    }
}

[HouseFunc("ThrowGameTutorialFinish")]
public class ThrowGameTutorialFinish : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var request = ScriptRequest.Parse(param);
        var index = HouseJson.UInt(request?["Index"], uint.MaxValue);
        var sync = new NtfSyncPlayer();
        if (index <= 3)
        {
            var sid = 17010u + index;
            var alreadyDone = HouseAttr.Read(connection.Player!, sid) == 1;
            await HouseAttr.SetAsync(connection, sid, 1, sync);
            if (!alreadyDone) MikuSB.Database.DatabaseHelper.SaveDatabaseType(connection.Player!.Data);
        }
        await CallGSRouter.SendScript(connection, "House_Request", TutorialResponse(index), sync);
    }

    internal static string TutorialResponse(uint index) => HouseRequestScript.Reply("ThrowGameTutorialFinish",
        index <= 3, index <= 3 ? new JsonObject { ["Index"] = index } : null);
}

[HouseFunc("ThrowGameEnter")]
public class ThrowGameEnter : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var request = ScriptRequest.Parse(param);
        var mode = HouseJson.UInt(request?["nModeType"], uint.MaxValue);
        if (mode > 2 || ThrowGameEnterMainUI.Roster() is not { } roster ||
            (mode == 2 || request!.ContainsKey("nGirlid")) && !roster.Playable.Contains(ScriptRequest.UInt(request?["nGirlid"])) ||
            mode == 2 && !BeachThrowProgress.ChallengeUnlocked(connection.Player!))
        {
            await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Reply("ThrowGameEnter", false));
            return;
        }
        var seed = (uint)Random.Shared.Next(1, 1_000_000_000);
        var sync = new NtfSyncPlayer();
        await HouseAttr.SetAsync(connection, BeachThrowProgress.Seed, seed, sync);
        await HouseAttr.SetAsync(connection, BeachThrowProgress.Mode, mode, sync);
        HouseRound.Set(connection.Player!, HouseRound.ThrowGirl, ScriptRequest.UInt(request?["nGirlid"]));
        HouseRound.Set(connection.Player!, HouseRound.ThrowSeed, 0);
        MikuSB.Database.DatabaseHelper.SaveDatabaseType(connection.Player!.Data);
        var rsp = new JsonObject { ["FuncName"] = "ThrowGameEnter", ["nSeed"] = seed };
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Success(rsp), sync);
    }
}

[HouseFunc("ThrowGameSettlement")]
public class ThrowGameSettlement : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var request = HouseJson.ParseObject(param);
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var mode = HouseJson.UInt(request?["nModeType"], uint.MaxValue);
        var seed = HouseJson.UInt(request?["nSeed"]);
        var girl = HouseRound.Read(player, HouseRound.ThrowGirl);
        var finish = PubGameConfig.ReadFlag(request, "bFinishGame");
        var active = seed != 0 && HouseAttr.Read(player, BeachThrowProgress.Seed) == seed;
        var replay = finish && seed != 0 && HouseRound.Read(player, HouseRound.ThrowSeed) == seed;
        // Challenge mode changes the active opponent during play. Only the normal stage binds a single girl.
        if (request == null || mode > 2 || HouseAttr.Read(player, BeachThrowProgress.Mode) != mode ||
            mode == 1 && girl != 0 && HouseJson.UInt(request["nGirlId"]) != girl || (!active && !replay))
        {
            await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Reply("ThrowGameSettlement", false));
            return;
        }

        uint experience = 0;
        if (active)
        {
            BeachThrowProgress.RecordAchievements(player, sync, request, (int)mode);
            if (finish)
            {
                experience = await BeachThrowProgress.RecordFinish(connection, sync, request, (int)mode);
                await HouseAttr.SetAsync(connection, BeachThrowProgress.Seed, 0, sync, deleteIfZero: true);
                HouseRound.Set(player, HouseRound.ThrowSeed, seed);
                HouseRound.Set(player, HouseRound.ThrowExp, experience);
            }
            MikuSB.Database.DatabaseHelper.SaveDatabaseType(player.Data);
        }
        else
            experience = HouseRound.Read(player, HouseRound.ThrowExp);
        var rsp = new JsonObject { ["nAddExp"] = experience };
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Reply("ThrowGameSettlement", true, rsp), sync);
    }
}

[HouseFunc("ThrowGameGetLevelReward")]
public class ThrowGameGetLevelReward : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var request = HouseJson.ParseObject(param);
        var level = HouseJson.NumField(request, "Level");
        var all = PubGameConfig.ReadFlag(request, "bAll");
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var rewards = new List<uint[]>();
        foreach (var (tier, config) in BeachThrowProgress.Levels)
        {
            var sid = BeachThrowProgress.RewardStart + (uint)tier;
            if ((!all && level != tier) || tier > BeachThrowProgress.Level(player) || HouseAttr.Read(player, sid) != 0)
                continue;

            await RewardGrant.GrantAsync(player, sync, config.Reward);
            await HouseAttr.SetAsync(connection, sid, 1, sync);
            rewards.Add(config.Reward);
        }
        if (rewards.Count > 0)
            RewardGrant.Save(player);
        await BeachThrowProgress.SendRewards(connection, sync, rewards);
    }
}

[HouseFunc("ThrowGameGetAchReward")]
public class ThrowGameGetAchReward : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var id = (uint)Math.Max(0, HouseJson.NumField(HouseJson.ParseObject(param), "nAchId"));
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var rewards = BeachThrowProgress.Achievements.Contains(id)
            ? await OfflineActivityQuests.ClaimQuest(player, sync, id) : null;
        if (rewards != null)
            RewardGrant.Save(player);
        await BeachThrowProgress.SendRewards(connection, sync, rewards ?? []);
    }
}

internal static class BeachThrowProgress
{
    private const uint Score = 17002;
    private const uint LevelSid = 17003;
    private const uint ExpSid = 17004;
    private const uint DrinkStart = 17050;
    internal const uint Seed = 17006;
    internal const uint Mode = 17008;
    internal const uint RewardStart = 17020;
    internal static readonly Dictionary<int, LevelConfig> Levels = Load<LevelConfig>("ThrowAward").ToDictionary(row => row.Level);
    internal static readonly HashSet<uint> Achievements = Load<AchievementConfig>("ThrowAchiev").Select(row => row.ID).ToHashSet();
    private static readonly Dictionary<int, uint[]> StarTasks = Load<GirlConfig>("ThrowGirl").ToDictionary(row => row.GirlID, row => row.StarTarget);
    private static readonly HashSet<int> DrinkIds = Load<DrinkConfig>("ThrowDrink").Select(row => row.DrinkID).ToHashSet();
    private static readonly Dictionary<int, ExperienceConfig> Experience = Load<ExperienceConfig>("ThrowExp").ToDictionary(row => row.ID);

    // HouseThrowMgr:IsUnlockChallenge counts girls with their first star, not total stars.
    internal static bool ChallengeUnlocked(PlayerInstance player) =>
        StarTasks.Values.Count(stars => stars is [> 0, ..] && OfflineActivityQuests.IsFinished(player, stars[0])) >= 4;

    internal static int Level(PlayerInstance player) => Math.Max(1, (int)HouseAttr.Read(player, LevelSid));

    internal static void RecordAchievements(PlayerInstance player, NtfSyncPlayer sync, JsonObject request, int mode)
    {
        var girlId = HouseJson.NumField(request, "nGirlId");
        if (mode == 1 && StarTasks.TryGetValue(girlId, out var targets) && request["tbFinishAchievId"] is JsonArray stars)
        {
            foreach (var id in stars.Select(HouseJson.ToInt).Where(id => id > 0).Select(id => (uint)id).Distinct())
            {
                if (targets.Contains(id))
                    OfflineActivityQuests.Complete(player, sync, id);
            }
        }
        if (mode != 2 || !PubGameConfig.ReadFlag(request, "bFinishGame") || request["tbFinishAchievId"] is not JsonArray milestones)
            return;

        foreach (var id in milestones.Select(HouseJson.ToInt).Where(id => id > 0).Select(id => (uint)id).Distinct())
        {
            if (Achievements.Contains(id))
                OfflineActivityQuests.Complete(player, sync, id);
        }
    }

    internal static async Task<uint> RecordFinish(Connection connection, NtfSyncPlayer sync, JsonObject request, int mode)
    {
        if (mode == 0)
            return 0;

        var player = connection.Player!;
        if (request["tbUnlockDrink"] is JsonObject data && data["nDrinkIDs"] is JsonArray drinks)
        {
            foreach (var drink in drinks.Select(HouseJson.ToInt).Where(DrinkIds.Contains).GroupBy(id => id))
            {
                var sid = DrinkStart + (uint)drink.Key;
                await HouseAttr.SetAsync(connection, sid, HouseAttr.Read(player, sid) + (uint)drink.Count(), sync);
            }
        }
        var score = (uint)Math.Max(0, HouseJson.NumField(request, "nScore"));
        if (mode == 2 && score > HouseAttr.Read(player, Score))
            await HouseAttr.SetAsync(connection, Score, score, sync);

        var amount = CalculateExperience(mode, request["ExpResult"] as JsonObject);
        var level = Level(player);
        var exp = HouseAttr.Read(player, ExpSid) + amount;
        while (Levels.ContainsKey(level + 1) && Levels.TryGetValue(level, out var row) && row.Exp > 0 && exp >= row.Exp)
        {
            exp -= row.Exp;
            level++;
        }
        if (Levels.TryGetValue(level, out var current))
            exp = Math.Min(exp, current.Exp);
        await HouseAttr.SetAsync(connection, LevelSid, (uint)level, sync);
        await HouseAttr.SetAsync(connection, ExpSid, exp, sync);
        OfflineActivityQuests.RecordEvent(player, sync, 339, 1, 1);
        return amount;
    }

    internal static uint CalculateExperience(int mode, JsonObject? result)
    {
        if (!Experience.TryGetValue(mode, out var config) || result?["RoundsIngredient"] is not JsonArray rounds)
            return 0;

        var orders = result["bOrderDrink"] as JsonArray;
        uint exp = config.DefExp;
        for (var i = 0; i < Math.Min(rounds.Count, 60); i++)
        {
            var successful = HouseJson.ToInt(rounds[i]) == 1;
            var matchedOrder = orders is not null && i < orders.Count && orders[i] is JsonValue order &&
                               order.TryGetValue<bool>(out var matched) && matched;
            exp += successful ? config.WinOnceExp + (matchedOrder ? config.MakeOrderExp : config.MakeExp) : config.LoseOnceExp;
        }
        return exp;
    }

    internal static Task SendRewards(Connection connection, NtfSyncPlayer sync, IEnumerable<IReadOnlyList<uint>> rewards)
    {
        var items = RewardGrant.ToAwardArray(rewards);
        return CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Reply("ThrowGameGetReward",
            items.Count > 0, new JsonObject { ["tbReward"] = items }), sync);
    }

    private static T[] Load<T>(string name)
    {
        var path = Path.Combine(OfflineActivityState.ResourceRoot, "house", "Throw", name + ".json");
        return JsonSerializer.Deserialize<T[]>(File.ReadAllBytes(path)) ?? [];
    }

    internal sealed record LevelConfig(int Level, uint Exp, uint[] Reward);
    private sealed record GirlConfig(int GirlID, uint[] StarTarget);
    private sealed record DrinkConfig(int DrinkID);
    private sealed record AchievementConfig(uint ID);
    private sealed record ExperienceConfig(int ID, uint DefExp, uint WinOnceExp, uint LoseOnceExp, uint MakeExp, uint MakeOrderExp);
}
