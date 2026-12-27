using Google.Protobuf;
using MikuSB.Enums.Packet;
using MikuSB.Proto;

namespace MikuSB.TcpSharp;

public class BasePacket
{
    public ushort CmdId { get; set; }
    public byte[] Body { get; set; }
    public ushort SeqNo { get; set; }
    public ushort PushSeq { get; set; }
    public long Timestamp { get; set; }
    public IMessage? Message { get; set; }
    public PacketFraming Framing { get; set; }
    public int UncompressedBodySize { get; set; }

    public BasePacket(ushort cmdId)
    {
        CmdId = cmdId;
        Body = Array.Empty<byte>();
        SeqNo = 0;
        PushSeq = 0;
        Timestamp = 0;
        Framing = PacketFraming.FourByteLittleEndianLength;
    }

    public BasePacket(ushort cmdId, byte[] body, PacketFraming framing = PacketFraming.FourByteLittleEndianLength)
    {
        CmdId = cmdId;
        Body = body ?? Array.Empty<byte>();
        Framing = framing;
        SeqNo = 0;
        PushSeq = 0;
        Timestamp = 0;
    }

    public void SetData(byte[] data)
    {
        Body = data;
    }

    public void SetData(IMessage message)
    {
        var data = message.ToByteArray();
        // UE rejects zero input bytes before protobuf can decode proto3 defaults.
        // Only change typed replies. A control frame without a message must stay empty.
        Body = data.Length != 0 ? data : message switch
        {
            SimpleBoolean or SimpleUint or RankInfo => [0x08, 0],
            RankList => [0x0a, 0],
            RspRoomStart => [0x18, 0],
            // PlayerProfileArray has only repeated profiles. An unknown varint field
            // (2047) is skipped by protobuf, preserving an empty list without a fake player.
            PlayerProfileArray => [0xf8, 0x7f, 0],
            _ => data
        };
        Message = message;
    }

    public void SetData(string base64)
    {
        SetData(Convert.FromBase64String(base64));
    }
}