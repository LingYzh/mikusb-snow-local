using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Rogue;

// The task actor reports a kill ledger and a separate set of encountered templates.
// Neither is the maze's cumulative tbKillMons (which drives its own star drops).
internal readonly record struct RogueCombat(uint Kills, uint Normal, uint Elite, uint Boss, uint[] Monsters)
{
    private static readonly Lazy<ILookup<uint, uint>> MonsterEntries = new(() =>
        RogueData.Rows("riki/Riki").Where(r => r.U("Type") == 4)
            .SelectMany(r => r["Condition"].Ids().Where(id => id != 0).Select(id => (id, entry: r.U("Id"))))
            .ToLookup(x => x.id, x => x.entry));

    internal static bool TryRead(JsonObject req, out RogueCombat report)
    {
        report = default;
        var kills = req["tbKill"];
        if (kills is not (null or JsonObject or JsonArray) ||
            req["tbMonster"] is not (null or JsonArray or JsonObject { Count: 0 })) return false;
        if (kills is JsonArray { Count: > 3 }) return false;
        var values = kills is JsonObject ledger ? ledger.Select(e => e.Value) : kills.List();
        uint count = 0;
        foreach (var value in values)
        {
            var n = value.Num(uint.MaxValue);
            if (n > ushort.MaxValue - count) return false;
            count += n;
        }
        var monsters = req["tbMonster"].Ids();
        if (monsters.Contains(0u)) return false;
        // Achievement_Function.OnMonsterSettlement uses one-based normal, elite and boss counts.
        // Named actor counters contribute to the aggregate only when the category tuple is absent.
        uint Category(int i) => kills is JsonObject o ? o.U(i.ToString()) : kills.At(i - 1).Num();
        var normal = Category(1);
        var elite = Category(2);
        var boss = Category(3);
        var byType = normal + elite + boss;
        report = new(byType > 0 ? byType : count, normal, elite, boss, monsters);
        return true;
    }

    internal void Record(PlayerInstance player, NtfSyncPlayer sync)
    {
        if (Normal > 0) OfflineActivityQuests.RecordEvent(player, sync, 13, 0, Normal);
        if (Elite > 0) OfflineActivityQuests.RecordEvent(player, sync, 17, 0, Elite);
        if (Boss > 0) OfflineActivityQuests.RecordEvent(player, sync, 18, 0, Boss);
        if (Kills > 0) OfflineActivityQuests.RecordEvent(player, sync, 77, 0, Kills);
        if (Monsters.Length == 0) return;
        foreach (var entry in Monsters.SelectMany(id => MonsterEntries.Value[id]).Distinct())
            LocalCollection.Mark(player, sync, entry);
    }
}
