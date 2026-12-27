using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.Packet.Recv.OnlineLocal;

// A local lobby is a set of authenticated, connected users. It never allocates a
// dedicated server, manufactures opponents, consumes vigor, or settles a battle.
internal sealed partial class LocalRooms(Func<long>? elapsedMilliseconds = null)
{
    private sealed class Member(uint lineup)
    {
        internal uint Lineup = lineup;
        internal uint State;
    }

    private sealed class Lobby(ulong id, uint online, uint limit, uint[] levels)
    {
        internal readonly ulong Id = id;
        internal readonly uint Online = online;
        internal readonly uint Limit = limit;
        internal uint Level = levels.FirstOrDefault();
        internal readonly Dictionary<int, Member> Members = [];
        internal int Captain;
        internal long MatchUntil;
        internal long MatchGeneration;
        internal readonly Dictionary<(int Target, int From, bool Recruit), long> Offers = [];
    }

    private readonly Dictionary<int, Lobby> membership = [];
    private readonly Dictionary<int, (Lobby Room, long Expires)> disconnected = [];
    private readonly Dictionary<int, uint> channels = [];
    private ulong sequence = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private static uint[] Levels(JsonObject mode, PlayerInstance captain)
    {
        var source = mode["ResetLevel"] switch
        {
            JsonArray groups => groups.SelectMany(Numbers),
            JsonObject map => map.SelectMany(pair => new[] {
                uint.TryParse(pair.Key, out var id) ? id : 0, mode["ResetLevel"].Number(pair.Key) }),
            _ => Enumerable.Empty<uint>()
        };
        var levels = source.Where(id => Row("online/level", id) != null).Distinct().ToArray();
        if (mode.Number("Type") != 7) return levels;
        var p = new OnlineState(captain, null);
        var tutorial = mode["CustomData"].At(2);
        if (p.Get(146, 0) == 1 && Row("online/level", tutorial) != null) return [tutorial];

        // PartyLogic.CheckFirstSign and SetRandomMapId both ask for a separate map update.
        // Apply the captain's saved selections only in ordinary single-player lobbies.
        if (p.Get(23, 19) == 0) return levels;
        var saved = captain.Data.StrAttrs.FirstOrDefault(a => a.Gid == 103 && a.Sid == 1)?.Val;
        var options = saved == null ? null : ScriptRequest.Parse(saved);
        if (options == null || options.Number("nId") != mode.Number("Id")) return levels;
        var selected = Numbers(options["tbMapId"]).ToHashSet();
        var filtered = levels.Where(selected.Contains).ToArray();
        return filtered.Length == 0 ? levels : filtered;
    }

    private static void SyncLobby(PlayerInstance player, Lobby? room, OnlineReply reply)
    {
        var sync = new NtfSyncPlayer();
        var p = new OnlineState(player, sync);
        p.Set(23, 3, room?.Online ?? 0);
        p.Set(23, 6, room?.Level ?? 0);
        if (!p.Changed) return;
        p.SaveChanges();
        reply.Notify(player, CmdIds.NtfSyncAttr, sync);
    }

    private static bool LineupAllowed(PlayerInstance player, uint index) =>
        index is > 0 and <= int.MaxValue && (index == 10 ||
            player.LineupManager?.LineupData.LineupInfo.ContainsKey((int)index) == true);

    private static OnlinePlayer Describe(PlayerInstance player, Member member, bool captain)
    {
        var profile = player.ToServerFriendProto();
        var data = new OnlinePlayer
        {
            Pid = (uint)player.Uid, Name = profile.Name, Level = profile.Level, Captain = captain,
            Stateflag = member.State, Face = profile.ShowItems.ElementAtOrDefault(4)?.Template ?? 0,
            Faceframe = profile.ShowItems.ElementAtOrDefault(5)?.Template ?? 0,
            Lineup = player.LineupManager?.LineupData.LineupInfo.GetValueOrDefault((int)member.Lineup)?.ToProto()
                     ?? new Lineup { Index = member.Lineup }
        };
        var guids = new[] { data.Lineup.Member1, data.Lineup.Member2, data.Lineup.Member3 };
        var included = new HashSet<uint>();
        foreach (var guid in guids.Where(g => g is > 0 and <= uint.MaxValue).Distinct())
        {
            if (player.CharacterManager?.GetCharacterByGUID((uint)guid) is not { } card) continue;
            data.Items.Add(card.ToProto());
            if (player.InventoryManager?.InventoryData is not { } bag) continue;
            if (bag.Weapons.TryGetValue(card.WeaponUniqueId, out var weapon) && included.Add(weapon.UniqueId))
                data.Items.Add(bag.VisibleWeapon(weapon));
            foreach (var slot in card.SupportSlots.Values)
                if (bag.SupportCards.TryGetValue(slot, out var support) && included.Add(slot))
                    data.Items.Add(support.ToProto());
            foreach (var slot in new[] { card.SkinId, card.WeaponSkinId })
                if (bag.Skins.TryGetValue(slot, out var skin) && included.Add(slot))
                    data.Items.Add(skin.ToProto());
        }
        // Share only the gameplay attributes consumed in the room preview.
        foreach (var attr in player.Data.Attrs.Where(a => a.Gid is 23 or 140 or 171 or 176 or 183 ||
            a.Gid is 146 or 147 or 148 && a.Sid == 0))
            data.Attrs[player.ToShiftedAttrKey(attr.Gid, attr.Sid)] = attr.Val;
        return data;
    }

    private static void Broadcast(Lobby room, OnlineReply reply, IReadOnlyDictionary<int, PlayerInstance> active,
        bool full = true)
    {
        var state = new NtfOnlineState
        {
            RoomId = room.Id, Onlineid = room.Online, Matchflag = room.MatchUntil > 0 ? 2u : 1u, Levelid = room.Level,
            Nowtime = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        var info = new NtfOnlineRoom { RoomId = room.Id, Onlineid = room.Online, Bmatch = room.MatchUntil > 0 };
        foreach (var (uid, member) in room.Members)
        {
            if (full) info.Players.Add(Describe(active[uid], member, uid == room.Captain));
            state.Players.Add((ulong)uid);
            state.Stateflag.Add(member.State);
        }
        foreach (var uid in room.Members.Keys)
        {
            if (full) reply.Notify(active[uid], CmdIds.NtfOnlineRoomInfo, info);
            reply.Notify(active[uid], CmdIds.NtfOnlineState, state);
        }
    }

    private void Remove(Lobby room, int uid)
    {
        room.MatchUntil = 0;
        membership.Remove(uid);
        room.Members.Remove(uid);
        if (room.Captain == uid)
        {
            room.Captain = room.Members.Keys.FirstOrDefault();
            if (room.Captain != 0) room.Members[room.Captain].State = 0;
        }
        room.Offers.Clear();
    }

    private void Join(Lobby room, PlayerInstance actor, uint lineup, OnlineReply reply,
        IReadOnlyDictionary<int, PlayerInstance> active)
    {
        room.MatchUntil = 0;
        disconnected.Remove(actor.Uid);
        membership[actor.Uid] = room;
        room.Members.Add(actor.Uid, new Member(lineup));
        SyncLobby(actor, room, reply);
        reply.Body = new RspOnlineCreateRoom { Onlineid = room.Online, Roomid = room.Id, LineupIndex = lineup };
        Broadcast(room, reply, active);
    }

    private void Prune(IReadOnlyDictionary<int, PlayerInstance> active)
    {
        var now = elapsedMilliseconds?.Invoke() ?? Environment.TickCount64;
        foreach (var lobby in membership.Values)
            if (lobby.MatchUntil != 0 && (lobby.MatchUntil <= now ||
                !active.TryGetValue(lobby.Captain, out var owner) ||
                lobby.MatchGeneration != LocalPractice.Generation(owner))) lobby.MatchUntil = 0;
        foreach (var uid in channels.Keys.Where(k => !active.ContainsKey(k)).ToArray()) channels.Remove(uid);
        foreach (var uid in disconnected.Where(pair => pair.Value.Expires <= now).Select(pair => pair.Key).ToArray())
            disconnected.Remove(uid);
        var absent = membership.Where(pair => !active.ContainsKey(pair.Key))
            .Select(pair => (pair.Key, pair.Value, Solo: pair.Value.Members.Count == 1)).ToArray();
        foreach (var (uid, room, solo) in absent)
        {
            if (!solo)
            {
                Remove(room, uid);
                continue;
            }
            // Let the sole occupant resume after a short disconnect even if another
            // player sends a packet in the meantime. Never retain stale invitations.
            membership.Remove(uid);
            room.MatchUntil = 0;
            room.Offers.Clear();
            disconnected[uid] = (room, now + LocalReconnect.SessionRegistry.LifetimeMs);
        }
    }

    private Lobby? Resume(PlayerInstance actor, uint? online = null)
    {
        var uid = actor.Uid;
        if (!disconnected.Remove(uid, out var saved) ||
            online.HasValue && online != saved.Room.Online || !LineupAllowed(actor, saved.Room.Members[uid].Lineup))
            return null;
        return membership[uid] = saved.Room;
    }

    internal OnlineReply Apply(PlayerInstance actor, int opcode, byte[] data,
        IReadOnlyDictionary<int, PlayerInstance> active)
    {
        var uid = actor.Uid;
        var reply = new OnlineReply(new SimpleBoolean());
        Prune(active);
        var room = membership.GetValueOrDefault(uid);
        var captain = room?.Captain == uid;
        ulong NumberArg() => SimpleUint.Parser.ParseFrom(data).Data;

        switch (opcode)
        {
            case CmdIds.ReqChangeWorldChannel:
            case CmdIds.ReqWorldChat:
            case CmdIds.ReqOnlineChat:
            case CmdIds.ReqOnlineRoomInvite:
            case CmdIds.ReqOnlineRecruit:
            case CmdIds.ReqOnlineRoomAccept:
            case CmdIds.ReqOnlineRoomChatAccept:
                Messages(actor, opcode, data, active, room, reply);
                break;
            case CmdIds.ReqOnlineRoom:
            {
                var create = ReqOnlineCreateRoom.Parser.ParseFrom(data);
                if (Mode(create.Onlineid) is not { } mode || mode.Number("MaxPlayer") == 0 ||
                    !LineupAllowed(actor, create.LineupIndex)) break;
                room ??= Resume(actor, create.Onlineid);
                if (room != null)
                {
                    if (room.Online == create.Onlineid)
                    {
                        SyncLobby(actor, room, reply);
                        reply.Body = new RspOnlineCreateRoom { Onlineid = room.Online, Roomid = room.Id,
                            LineupIndex = room.Members[uid].Lineup };
                        Broadcast(room, reply, active);
                    }
                    break;
                }
                room = new Lobby(++sequence, create.Onlineid, mode.Number("MaxPlayer"), Levels(mode, actor)) { Captain = uid };
                Join(room, actor, create.LineupIndex, reply, active);
                break;
            }
            case CmdIds.ReqOnlineRoomExit:
            {
                var target = NumberArg();
                if (target > int.MaxValue || target != 0 && target != (ulong)uid && !captain) break;
                var leaving = target == 0 ? uid : (int)target;
                if (room != null)
                {
                    if (!room.Members.ContainsKey(leaving)) break;
                    Remove(room, leaving);
                    SyncLobby(active[leaving], null, reply);
                    if (leaving != uid) reply.Notify(active[leaving], CmdIds.NtfOnlineKickout,
                        new SimpleUint { Data = room.Id });
                    Broadcast(room, reply, active);
                }
                else
                {
                    disconnected.Remove(uid);
                    SyncLobby(actor, null, reply);
                }
                reply.Body = new SimpleUint { Data = leaving == uid ? 0 : (ulong)leaving };
                break;
            }
            case CmdIds.ReqOnlineRoomStart:
            {
                var state = NumberArg();
                reply.Body = new SimpleUint();
                if (room == null || state > 3) break;
                // A captain's start would require a DS. Acknowledge the lobby's idle state.
                var ready = captain && state == 3 ? 0u : (uint)state;
                room.MatchUntil = 0;
                room.Members[uid].State = ready;
                reply.Body = new SimpleUint { Data = ready };
                Broadcast(room, reply, active, full: false);
                if (captain && state == 3) OfferPractice(room, actor, reply, "ready");
                break;
            }
            case CmdIds.ReqOnlineRoomUpdate:
            {
                var lineup = NumberArg();
                if (room == null || lineup > int.MaxValue || !LineupAllowed(actor, (uint)lineup)) break;
                room.Members[uid].Lineup = (uint)lineup;
                room.MatchUntil = 0;
                room.Members[uid].State = 0;
                reply.Body = new SimpleUint { Data = lineup };
                Broadcast(room, reply, active);
                break;
            }
            case CmdIds.ReqOnlineRoomUpdateMap:
            {
                if (room == null || !captain || Mode(room.Online) is not { } mode) break;
                var options = Levels(mode, actor);
                var asked = NumberArg();
                if (options.Length == 0 || asked > uint.MaxValue || asked != 0 && !options.Contains((uint)asked)) break;
                room.Level = asked != 0 ? (uint)asked :
                    options[(Array.IndexOf(options, room.Level) + 1) % options.Length];
                room.MatchUntil = 0;
                foreach (var (id, member) in room.Members)
                {
                    member.State = 0;
                    SyncLobby(active[id], room, reply);
                }
                reply.Body = new SimpleUint { Data = room.Level };
                Broadcast(room, reply, active);
                break;
            }
            case CmdIds.ReqOnlineRoomReconnect:
            {
                var action = NumberArg();
                // Lua values 1/2/3 in the response mean a live DS fight. None is running.
                reply.Body = new SimpleUint();
                if (action > 2) break;
                if (action == 1) disconnected.Remove(uid);
                else room ??= Resume(actor);
                if (room == null) SyncLobby(actor, null, reply);
                else if (action == 1)
                {
                    Remove(room, uid);
                    SyncLobby(actor, null, reply);
                    Broadcast(room, reply, active);
                }
                else
                {
                    SyncLobby(actor, room, reply);
                    Broadcast(room, reply, active);
                }
                break;
            }
            case CmdIds.ReqMatch:
                var enabled = SimpleBoolean.Parser.ParseFrom(data).Data;
                if (room != null) Match(room, actor, enabled, reply, active);
                break;
            case CmdIds.ReqRoomStart:
            {
                var start = ReqRoomStart.Parser.ParseFrom(data);
                reply.Body = new RspRoomStart();
                if (room != null && start.RoomId == room.Id)
                {
                    room.MatchUntil = 0;
                    room.Members[uid].State = 0;
                    reply.Notify(actor, CmdIds.NtfStopRoom, new NtfStopRoom
                    {
                        RoomId = room.Id, Reason = "本地房间未连接联机战斗服务器"
                    });
                    Broadcast(room, reply, active, full: false);
                    if (captain && start.IsReday) OfferPractice(room, actor, reply, "room");
                }
                break;
            }
        }
        return reply;
    }
}
