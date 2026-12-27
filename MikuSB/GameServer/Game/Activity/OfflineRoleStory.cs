using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineRoleStory
{
    private const uint RoleGroup = 9;
    private const uint PassOffset = 10_000;
    private const uint MemoryCurrency = 7;
    private const uint CalendarGroup = 10009;
    private const uint ResetSid = 0;

    public static bool IsReplay(RoleLevelExcel level) => level.Type == 0 && level.MemoryCost > 0;

    public static bool Refresh(PlayerInstance player, NtfSyncPlayer? sync = null)
    {
        var day = RewardGrant.GetOrCreateAttr(player, CalendarGroup, ResetSid);
        var today = OfflineActivityState.SignDayNow();
        if (day.Val == today)
            return false;

        day.Val = today;
        foreach (var attr in player.Data.Attrs)
        {
            if (attr.Gid != RoleGroup || attr.Sid <= PassOffset || attr.Val == 0 ||
                !GameData.RoleLevelData.ContainsKey(attr.Sid - PassOffset))
                continue;

            attr.Val = 0;
            if (sync != null)
                RewardGrant.SyncAttr(player, sync, attr);
        }
        return true;
    }

    public static string? ConsumeReplay(PlayerInstance player, NtfSyncPlayer sync, RoleLevelExcel level, uint attempts)
    {
        Refresh(player, sync);
        var passes = RewardGrant.GetOrCreateAttr(player, RoleGroup, PassOffset + level.ID);
        var total = passes.Val + attempts;
        if (level.DailyLimit >= 0 && total > (uint)level.DailyLimit)
            return "role.limit_2";
        if (!RewardGrant.TryConsumeCash(player, sync, MemoryCurrency, level.MemoryCost * attempts))
            return "role.limit_1";

        passes.Val = total;
        RewardGrant.SyncAttr(player, sync, passes);
        return null;
    }

    public static void RecordPass(PlayerInstance player, NtfSyncPlayer sync, RoleLevelExcel level, uint attempts)
    {
        if (level.Type == 0)
            OfflineActivityQuests.RecordEvent(player, sync, IsReplay(level) ? 68u : 67u, level.ID, attempts);
    }
}
