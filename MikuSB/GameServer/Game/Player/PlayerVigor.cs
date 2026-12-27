using System.Globalization;
using MikuSB.Database;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Player;

public partial class PlayerInstance
{
    // player/levels uses the same cap at all 100 levels. The purchase panel counts down 360 s.
    private const uint VigorCap = 240;
    private const uint VigorInterval = 360;
    internal const uint VigorSlot = 905;
    private uint? _vigorStart;

    private uint LastVigorTime => _vigorStart ??= uint.TryParse(Data.StrAttrs.FirstOrDefault(
        x => x.Gid == OfflineState.ServerGroup && x.Sid == VigorSlot)?.Val,
        NumberStyles.None, CultureInfo.InvariantCulture, out var stamp) ? stamp : 0;

    private void SetVigorStart(uint start)
    {
        _vigorStart = start;
        if (start == 0)
            OfflineState.Clear(this, VigorSlot);
        else
        {
            SetStrAttr(OfflineState.ServerGroup, VigorSlot, start.ToString(CultureInfo.InvariantCulture));
            DatabaseHelper.MarkDirty(Uid);
        }
    }

    // Run on the session's request loop so a timer cannot race a reward or a save rollback.
    internal bool RefreshVigor(uint? timestamp = null)
    {
        var start = LastVigorTime;
        if (Data.Vigor >= VigorCap)
        {
            if (start == 0) return false;
            SetVigorStart(0);
            return true;
        }

        var now = timestamp ?? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (start == 0 || start > now)
        {
            SetVigorStart(now);
            return true;
        }

        var earned = Math.Min(VigorCap - Data.Vigor, (now - start) / VigorInterval);
        if (earned == 0) return false;
        Data.Vigor += earned;
        SetVigorStart(Data.Vigor == VigorCap ? 0 : start + earned * VigorInterval);
        return true;
    }

    internal void SyncVigor(NtfSyncPlayer sync)
    {
        sync.Core[(uint)PlayerCoreAttribute.Vigor] = Data.Vigor;
        sync.Core[(uint)PlayerCoreAttribute.VigorTime] = LastVigorTime;
    }

    internal void SpendVigor(uint cost, NtfSyncPlayer sync, uint? timestamp = null)
    {
        if (cost > Data.Vigor) throw new InvalidOperationException("Insufficient vigor.");
        var wasFull = Data.Vigor >= VigorCap;
        Data.Vigor -= cost;
        if (wasFull && Data.Vigor < VigorCap)
            SetVigorStart(timestamp ?? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        else
            RefreshVigor(timestamp);
        SyncVigor(sync);
    }
}
