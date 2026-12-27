using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.Packet.Recv.OnlineLocal;

internal sealed partial class LocalRooms
{
    private static bool Muted(PlayerInstance player, uint channel) =>
        player.Data.Attrs.Any(a => a.Gid == 126 && a.Sid == channel && a.Val != 0);

    private static bool Allowed(PlayerInstance sender, PlayerInstance peer, uint channel) =>
        !Muted(sender, channel) && !Muted(peer, channel) &&
        !LocalFriends.Book(sender).Blocked.Contains(peer.Uid) && !LocalFriends.Book(peer).Blocked.Contains(sender.Uid);

    private void Messages(PlayerInstance sender, int opcode, byte[] data,
        IReadOnlyDictionary<int, PlayerInstance> active, Lobby? room, OnlineReply reply)
    {
        var uid = sender.Uid;
        var channel = channels.GetValueOrDefault(uid);
        bool SameChannel(int id) => channel != 0 && channels.GetValueOrDefault(id) == channel;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        switch (opcode)
        {
            case CmdIds.ReqChangeWorldChannel:
            {
                var selected = SimpleUint.Parser.ParseFrom(data).Data;
                if (selected <= uint.MaxValue && Row("chat/language_channel", (uint)selected) != null)
                    channels[uid] = (uint)selected;
                else selected = 0;
                reply.Body = new SimpleUint { Data = selected };
                return;
            }
            case CmdIds.ReqWorldChat:
            case CmdIds.ReqOnlineChat:
            {
                var input = ChatMsg.Parser.ParseFrom(data);
                var team = opcode == CmdIds.ReqOnlineChat;
                var setting = team ? 2u : 1u;
                if (team ? room == null || input.Recver != room.Id :
                    channel == 0 || input.ChannelId != 0 && input.ChannelId != channel) return;
                if (input.Emoji > uint.MaxValue || input.Text.Length > 100 || Muted(sender, setting) ||
                    input.Emoji == 0 && string.IsNullOrWhiteSpace(input.Text)) return;
                var sanitized = new ChatMsg
                {
                    Type = team ? ChatType.Online : ChatType.World,
                    Sender = (uint)uid, Recver = team ? room!.Id : 0, ChannelId = team ? 0 : channel,
                    Text = ChatMessageHelper.NormalizeForClient(input.Text), Emoji = input.Emoji,
                    Profile = sender.ToServerFriendProto(), TimeStamp = ChatMessageHelper.BuildClientTimestamp()
                };
                // WorldChat inserts its own message on RSP. TeamChat uses the NTF even for the sender.
                var candidates = team ? room!.Members.Keys.AsEnumerable() :
                    active.Keys.Where(id => id != uid && SameChannel(id));
                foreach (var id in candidates)
                    if (Allowed(sender, active[id], setting))
                        reply.Notify(active[id], team ? CmdIds.NtfOnlineChat : CmdIds.NtfWorldChat, sanitized);
                reply.Body = new SimpleBoolean { Data = true };
                return;
            }
            case CmdIds.ReqOnlineRoomInvite:
            case CmdIds.ReqOnlineRecruit:
            {
                if (room == null || room.Captain != uid || room.Members.Count >= room.Limit || Muted(sender, 4))
                    return;
                var recruit = opcode == CmdIds.ReqOnlineRecruit;
                var profile = sender.ToServerFriendProto();
                IEnumerable<int> candidates;
                if (recruit)
                {
                    var request = ReqOnlineRecruit.Parser.ParseFrom(data);
                    if (request.RoomId != room.Id || request.OnlineId != room.Online || channel == 0) return;
                    candidates = active.Keys.Where(SameChannel);
                }
                else
                {
                    var target = SimpleUint.Parser.ParseFrom(data).Data;
                    if (target is 0 or > int.MaxValue || !active.ContainsKey((int)target)) return;
                    candidates = [(int)target];
                }

                foreach (var key in room.Offers.Where(o => o.Value <= now || !active.ContainsKey(o.Key.Target))
                    .Select(o => o.Key).ToArray()) room.Offers.Remove(key);
                foreach (var peer in candidates.Where(id => !membership.ContainsKey(id)).Select(id => active[id])
                             .Where(peer => Allowed(sender, peer, 4)))
                {
                    room.Offers[(peer.Uid, uid, recruit)] = now + 120;
                    if (recruit)
                        reply.Notify(peer, CmdIds.NtfOnlineRecruit, new NtfOnlineRecruit
                        {
                            RoomId = room.Id, OnlineId = room.Online, SenderProfile = profile
                        });
                    else
                        reply.Notify(peer, CmdIds.NtfOnlineInvite, new NtfOnlineInvite
                        {
                            RoomId = room.Id, Onlineid = room.Online, Playerid = (uint)uid,
                            Name = profile.Name, Level = profile.Level,
                            Face = profile.ShowItems.ElementAtOrDefault(4)?.Template ?? 0,
                            Faceframe = profile.ShowItems.ElementAtOrDefault(5)?.Template ?? 0
                        });
                }
                reply.Body = new SimpleBoolean { Data = reply.Messages.Count > 0 };
                return;
            }
            case CmdIds.ReqOnlineRoomAccept:
            case CmdIds.ReqOnlineRoomChatAccept:
            {
                if (room != null) return;
                var recruit = opcode == CmdIds.ReqOnlineRoomChatAccept;
                var request = ReqOnlineAccept.Parser.ParseFrom(data);
                if (request.Otherid is 0 or > int.MaxValue) return;
                var host = (int)request.Otherid;
                if (!membership.TryGetValue(host, out var target) || target.Captain != host ||
                    target.Online != request.Onlineid || target.Members.Count >= target.Limit ||
                    recruit && (!SameChannel(host) || ReqOnlineChatAccept.Parser.ParseFrom(data).Roomid != target.Id) ||
                    target.Offers.GetValueOrDefault((uid, host, recruit)) <= now ||
                    !Allowed(sender, active[host], 4)) return;
                target.Offers.Remove((uid, host, recruit));
                Join(target, sender, 10, reply, active);
                return;
            }
        }
    }
}
