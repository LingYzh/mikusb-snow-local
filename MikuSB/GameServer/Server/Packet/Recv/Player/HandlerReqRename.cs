using Google.Protobuf;
using MikuSB.Database;
using MikuSB.GameServer.Server.Packet.Send.Friend;
using MikuSB.Proto;
using System.Text;

namespace MikuSB.GameServer.Server.Packet.Recv.Login;

[Opcode(CmdIds.ReqRename)]
public class HandlerReqRename : Handler
{
    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var player = connection.Player;
        if (player != null && ParseDisplayName(data) is { } name && name != player.Data.Name)
        {
            var original = player.Data.Name;
            player.SetDisplayName(name);
            if (!DatabaseHelper.TrySaveDatabaseType(player.Data))
                player.Data.Name = original;
        }

        await connection.SendPacket(CmdIds.RspRename);
        if (player != null)
            await connection.SendPacket(new PacketNtfUpdateFriend(player));
    }

    private static string? ParseDisplayName(byte[] data)
    {
        if (data.Length == 0)
            return null;

        try
        {
            var input = new CodedInputStream(data);
            bool hasString = false;
            while (!input.IsAtEnd)
            {
                var tag = input.ReadTag();
                if (tag == 0)
                    break;

                if (WireFormat.GetTagWireType(tag) == WireFormat.WireType.LengthDelimited)
                {
                    var value = input.ReadString().Trim();
                    hasString = true;
                    if (value.Length != 0)
                        return value.Any(char.IsControl) ? null : value;
                }
                else
                {
                    input.SkipLastField();
                }
            }
            if (hasString) return null;
        }
        catch (InvalidProtocolBufferException)
        {
            // Fall back to raw UTF-8 payload handling below.
        }

        try
        {
            var rawText = new UTF8Encoding(false, true).GetString(data).Trim('\0', ' ', '\r', '\n', '\t');
            return string.IsNullOrWhiteSpace(rawText) || rawText.Any(char.IsControl) ? null : rawText;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}
