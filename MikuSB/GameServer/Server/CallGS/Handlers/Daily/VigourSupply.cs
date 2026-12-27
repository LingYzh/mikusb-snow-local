using System.Text.Json;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Daily;

[CallGSApi("VigourSupply_CheckRefresh")]
public sealed class VigourSupply_CheckRefresh : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        Respond(connection, "VigourSupply_CheckRefresh", 0);

    internal static async Task Respond(Connection connection, string api, uint id)
    {
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var result = Refresh(player, sync, id, DateTimeOffset.UtcNow, out var changed);
        if (changed)
            DatabaseHelper.SaveDatabaseType(player.Data);
        await CallGSRouter.SendScript(connection, api, JsonSerializer.Serialize(result), sync);
    }

    // The two meals reset at local midnight, independently of the 04:00 mission reset.
    internal static uint[] Refresh(PlayerInstance player, NtfSyncPlayer sync, uint id, DateTimeOffset instant) =>
        Refresh(player, sync, id, instant, out _);

    internal enum MealState { Missing, Early, Closed, Claimed, Full, Available }

    private static uint Midnight(DateTimeOffset local) =>
        (uint)new DateTimeOffset(local.Date.AddDays(1), local.Offset).ToUnixTimeSeconds();

    // Querying the launcher must not create or reset player attributes.
    internal static MealState Inspect(PlayerInstance player, uint id, DateTimeOffset instant)
    {
        var local = instant.ToOffset(TimeSpan.FromHours(8));
        uint Read(uint sid) => player.Data.Attrs.FirstOrDefault(a => a.Gid == 105 && a.Sid == sid)?.Val ?? 0;
        return Check(player, id, local, Read(0) == Midnight(local) ? Read(1) : 0);
    }

    private static MealState Check(PlayerInstance player, uint id, DateTimeOffset local, uint flags)
    {
        if (id is 0 or >= 32 || !GameData.VigourMeals.TryGetValue(id, out var meal)) return MealState.Missing;
        if ((flags & (1u << (int)id)) != 0) return MealState.Claimed;
        var time = TimeOnly.FromDateTime(local.DateTime);
        if (time < meal.Start) return MealState.Early;
        if (time >= meal.End) return MealState.Closed;
        return (ulong)player.Data.Vigor + meal.VigourNum > 9999 ? MealState.Full : MealState.Available;
    }

    internal static uint[] Refresh(PlayerInstance player, NtfSyncPlayer sync, uint id, DateTimeOffset instant, out bool changed)
    {
        var now = instant.ToOffset(TimeSpan.FromHours(8));
        var nextMidnight = Midnight(now);
        var reset = RewardGrant.GetOrCreateAttr(player, 105, 0);
        var flags = RewardGrant.GetOrCreateAttr(player, 105, 1);
        changed = reset.Val != nextMidnight;
        if (changed)
        {
            reset.Val = nextMidnight;
            flags.Val = 0;
        }
        // Replay the authoritative flags even if the previous response was lost.
        RewardGrant.SyncAttr(player, sync, reset);
        RewardGrant.SyncAttr(player, sync, flags);

        if (Check(player, id, now, flags.Val) != MealState.Available) return [];
        var meal = GameData.VigourMeals[id];
        RewardGrant.GrantCash(player, sync, 4, meal.VigourNum);
        changed = true;
        flags.Val |= 1u << (int)id;
        RewardGrant.SyncAttr(player, sync, flags);
        return [4, meal.VigourNum];
    }
}

[CallGSApi("VigourSupply_ReceiveVigour")]
public sealed class VigourSupply_ReceiveVigour : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        VigourSupply_CheckRefresh.Respond(connection, "VigourSupply_ReceiveVigour",
            ScriptRequest.UInt(ScriptRequest.Parse(param)?["nId"]));
}
