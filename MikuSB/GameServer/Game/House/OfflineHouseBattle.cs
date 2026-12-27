using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class OfflineHouse
{
    // Snapshot up to three owned cards at entry. The result can arrive after editing the team or reconnecting.
    internal static uint CaptureTeam(PlayerInstance player, uint team)
    {
        if (team is 0 or > int.MaxValue || player.LineupManager?.LineupData.LineupInfo.GetValueOrDefault((int)team) is not { } lineup)
            return 0;

        uint packed = 0;
        Append(lineup.Member1);
        if (lineup.Member2 != lineup.Member1)
            Append(lineup.Member2);
        if (lineup.Member3 != lineup.Member1 && lineup.Member3 != lineup.Member2)
            Append(lineup.Member3);
        return packed;

        void Append(uint guid)
        {
            if (guid == 0 || player.CharacterManager.GetCharacterByGUID(guid) is not { } card)
                return;
            var girl = (uint)(card.TemplateId >> 16 & 0xffff);
            if (girl is > 0 and <= 50 && GameData.BedroomGirls.Contains(girl))
                packed = packed << 8 | girl;
        }
    }

    internal static void GrantBattleFavor(PlayerInstance player, NtfSyncPlayer sync, uint team, uint vigor)
    {
        if (team == 0)
            return;

        // The settlement screen expects the combined increase when two outfits belong to the same girl.
        Span<byte> copies = stackalloc byte[51];
        copies.Clear();
        uint members = 0;
        for (var value = team; value > 0; value >>= 8)
        {
            var girl = (byte)value;
            if (girl is 0 or > 50 || !GameData.BedroomGirls.Contains(girl))
                return;
            copies[girl]++;
            members++;
        }

        var house = new OfflineHouse(player, sync);
        var total = vigor * 6;
        uint added = 0;
        for (var i = 1; i < copies.Length; i++)
        {
            if (copies[i] == 0)
                continue;
            var sid = (uint)i * 50;
            var points = total * copies[i] / members;
            var actual = points == 0 ? 0 : house.AddPoints(sid, points, GameData.HouseFavorCosts);
            house.Set(sid + 6, actual);
            added += actual;
        }
        if (added > 0)
        {
            house.AddWarmth(added * 1000UL);
            house.RecordProgress();
        }
    }
}
