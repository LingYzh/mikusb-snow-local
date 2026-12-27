using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json;

namespace MikuSB.GameServer.Server.Packet.Recv.OnlineLocal;

internal sealed partial class LocalRooms
{
    private const int WaitSeconds = 120;

    private static void OfferPractice(Lobby room, PlayerInstance actor, OnlineReply reply, string reason)
    {
        if (!LocalPractice.Supports(actor) || room.Online != LocalPractice.ModeId ||
            !LocalPractice.Available(DateTimeOffset.UtcNow)) return;
        reply.Notify(actor, CmdIds.NtfScript, new NtfCallScript
        {
            Api = "OnlineActivity_Request",
            Arg = JsonSerializer.Serialize(new
            {
                tbLocalRoom = new
                {
                    nRoom = room.Id, nOnlineId = room.Online, nID = LocalPractice.Chapter,
                    bSolo = room.Members.Count == 1, sFrom = reason, nWait = reason == "wait" ? WaitSeconds : 0
                }
            })
        });
    }

    // Only merge two real, mutually consenting, compatible solo lobbies. The
    // native match flag describes waiting for a peer, never a battle allocation.
    private void Match(Lobby room, PlayerInstance actor, bool enabled, OnlineReply reply,
        IReadOnlyDictionary<int, PlayerInstance> active)
    {
        if (room.Captain != actor.Uid || room.Members.Count != 1 || !enabled ||
            room.Online != LocalPractice.ModeId || room.Level == 0 || room.Limit < 2 ||
            !LocalPractice.Supports(actor) || !LocalPractice.Available(DateTimeOffset.UtcNow))
        {
            if (room.Captain == actor.Uid) room.MatchUntil = 0;
            Broadcast(room, reply, active, full: false);
            return;
        }

        var now = elapsedMilliseconds?.Invoke() ?? Environment.TickCount64;
        var candidates = membership.Values.Where(other => other != room && other.Online == room.Online &&
            other.Level == room.Level && other.Members.Count == 1 && other.Limit > 1 &&
            LocalPractice.Supports(active[other.Captain]) && Allowed(actor, active[other.Captain], 4)).ToArray();
        var target = candidates.Where(other => other.MatchUntil > now).MinBy(other => other.MatchUntil);
        if (target != null)
        {
            var lineup = room.Members[actor.Uid].Lineup;
            Remove(room, actor.Uid);
            target.Members[target.Captain].State = 0;
            target.Offers.Clear();
            Join(target, actor, lineup, reply, active);
            reply.Body = new SimpleBoolean();
            return;
        }

        var alreadyWaiting = room.MatchUntil > now;
        if (candidates.Length == 0) room.MatchUntil = 0;
        else if (!alreadyWaiting)
        {
            room.MatchUntil = now + WaitSeconds * 1000;
            room.MatchGeneration = LocalPractice.Generation(actor);
        }
        reply.Body = new SimpleBoolean { Data = room.MatchUntil > now };
        Broadcast(room, reply, active, full: false);
        if (room.MatchUntil == 0 || !alreadyWaiting)
            OfferPractice(room, actor, reply, room.MatchUntil == 0 ? "match" : "wait");
    }
}
