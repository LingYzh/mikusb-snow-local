namespace MikuSB.GameServer.Game.Player;

public static class BirthdayPolicy
{
    // This offline-only slot is separate from the bootstrap grant markers in group 250.
    public const uint StorageGroupId = 250;
    public const uint StorageSid = 11;

    public static bool TryPack(uint month, uint day, out uint packed)
    {
        packed = 0;
        if (month is < 1 or > 12 || day is 0)
            return false;

        var maxDay = DateTime.DaysInMonth(2024, (int)month);
        if (day > maxDay)
            return false;

        packed = (month * 100) + day;
        return true;
    }
}
