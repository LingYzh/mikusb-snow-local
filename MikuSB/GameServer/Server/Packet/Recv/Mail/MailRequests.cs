using Google.Protobuf;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.Mail;

[Opcode(CmdIds.ReqReadMail)]
internal sealed class HandlerReqReadMail() : MailRequest(CmdIds.RspReadMail, MailChange.Read);

[Opcode(CmdIds.ReqMailAttachment)]
internal sealed class HandlerReqMailAttachment() : MailRequest(CmdIds.RspMailAttachment, MailChange.Collect);

[Opcode(CmdIds.ReqDelMail)]
internal sealed class HandlerReqDelMail() : MailRequest(CmdIds.RspDelMail, MailChange.Delete);

internal abstract class MailRequest(int response, MailChange operation) : CommunityRequest(response)
{
    internal override IMessage Failure => new SimpleUint();
    internal override async ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var mid = SimpleUint.Parser.ParseFrom(data).Data;
        var (mail, sync) = await LocalMailbox.Change(player, mid, operation);
        if (mail == null) return Failure;
        if (sync != null) await player.SendPacket(CmdIds.NtfSyncAttr, sync);
        var receipt = new SimpleUint { Data = mid };
        if (operation == MailChange.Delete) await player.SendPacket(CmdIds.NtfSyncDelMail, receipt);
        else if (operation == MailChange.Collect) await player.SendPacket(CmdIds.NtfSyncNewMail, mail);
        // ReadMail can be repeated while a letter is open. A new-mail push here would reopen it.
        return receipt;
    }
}
