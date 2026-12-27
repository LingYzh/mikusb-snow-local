using Google.Protobuf;
using Google.Protobuf.Reflection;
using MikuSB.Enums.Packet;
using MikuSB.Proto;
using MikuSB.Util;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;

namespace MikuSB.TcpSharp;

public class SocketConnection
{
    public static readonly ConcurrentBag<int> BannedPackets = [];
    private static readonly Logger Logger = new("GameServer");
    public static readonly ConcurrentDictionary<int, string> LogMap = [];

    public static readonly ConcurrentBag<int> IgnoreLog =
    [
        
    ];
    protected readonly CancellationTokenSource CancelToken;
    protected readonly Socket Socket;
    public readonly IPEndPoint RemoteEndPoint;

    public string DebugFile = "";
    public bool IsOnline = true;
    public StreamWriter? Writer;

    public int DownStreamSeqNo;
    public int UpStreamSeqNo;
    public string SessionId { get; set; } = "";

    public PacketFraming Framing;

    public SocketConnection(Socket socket, IPEndPoint remote)
    {
        Socket = socket;
        RemoteEndPoint = remote;
        CancelToken = new CancellationTokenSource();

        Start();
    }
    public SessionStateEnum State { get; set; } = SessionStateEnum.INACTIVE;
    internal long ConnectionId { get; set; }

    public virtual void Start()
    {
        Logger.Info($"New connection from {RemoteEndPoint}.");
        State = SessionStateEnum.WAITING_FOR_TOKEN;
    }

    public virtual void Stop(bool isServerStop = false)
    {
        try
        {
            Socket?.Shutdown(SocketShutdown.Both);
        }
        catch { }
        finally
        {
            Socket?.Close();
            Socket?.Dispose();
        }
        try
        {
            CancelToken.Cancel();
            CancelToken.Dispose();
        }
        catch
        {
        }

        IsOnline = false;
    }

    public bool SocketConnected()
    {
        try
        {
            return !((Socket.Poll(1000, SelectMode.SelectRead) && (Socket.Available == 0)) || !Socket.Connected);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static readonly Lazy<Dictionary<string, MessageDescriptor>> Descriptors = new(() =>
        typeof(CmdIds).Assembly.GetTypes()
            .Where(t => !t.IsNested && typeof(IMessage).IsAssignableFrom(t))
            .Select(t => t.GetProperty("Descriptor", BindingFlags.Public | BindingFlags.Static)?.GetValue(null))
            .OfType<MessageDescriptor>()
            .ToDictionary(d => d.ClrType.Name, StringComparer.Ordinal));

    public void LogPacket(string sendOrRecv, ushort opcode, byte[] payload, PacketFraming framing)
    {
        var options = ConfigManager.Config.ServerOption;
        var save = DebugFile.Length > 0 && options.SavePersonalDebugFile;
        if (!options.EnableDebug || !options.DebugMessage && !save || IgnoreLog.Contains(opcode)) return;
        var name = LogMap.GetValueOrDefault(opcode, "UnknownPacket");
        var output = $"{sendOrRecv}: {name}({opcode})";
        if (opcode is CmdIds.ReqLogin or CmdIds.RspLogin or CmdIds.ReqReconnect or CmdIds.RspReconnect
            or CmdIds.ReqAccountInfo or CmdIds.RspAccountInfo
            or CmdIds.ReqRecord or CmdIds.ReqWordFilter
            or CmdIds.ReqFriendChat or CmdIds.ReqWorldChat or CmdIds.ReqOnlineChat
            or CmdIds.NtfFriendChat or CmdIds.NtfWorldChat or CmdIds.NtfOnlineChat)
        {
            // Never persist credentials, reconnect tokens or the full login snapshot in packet logs.
            output += $" ({framing}, {payload.Length} bytes)";
        }
        else if (options.DebugDetailMessage && Descriptors.Value.TryGetValue(name, out var descriptor))
        {
            try
            {
                var packet = descriptor.Parser.ParseFrom(payload);
                if (packet is ReqCallGS { Api: "Chat_Report" or "Report_UserInform" or "Questionnaire_Finish"
                    or "LanguageChange" or "do_server_file_check"
                    or "Record_RTL" or "DownloadMultMediaLog" or "CallmeLogic_RecordLog" or "SurveyLogic_WriteLog"
                    or "ExtendFightLog" or "ExtendFightDynamicLog" or "GirlRoomLog" or "Online_ClientLog"
                    or "Online_RecordPartySpectateLog" or "JigsawPuzzle_EnterLog" } report)
                    output += $" ({framing}, {report.Api})";
                else
                    output += $" ({framing})\r\n{JsonFormatter.Default.Format(packet)}";
            }
            catch (InvalidProtocolBufferException) { /* A truncated frame still has a useful header. */ }
        }

        if (options.DebugMessage) Logger.Debug(output);
        if (!save) return;
        try
        {
            var writer = GetWriter();
            writer.WriteLine($"[{DateTime.Now:HH:mm:ss}] [GameServer] [DEBUG] " + output);
            writer.Flush();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            DebugFile = "";
            Logger.Warn($"Packet file logging disabled ({e.GetType().Name}).");
        }
    }

    private StreamWriter GetWriter()
    {
        // Create the file if it doesn't exist
        var file = new FileInfo(DebugFile);
        if (!file.Exists)
        {
            Directory.CreateDirectory(file.DirectoryName!);
            File.Create(DebugFile).Dispose();
        }

        Writer ??= new StreamWriter(DebugFile, true);
        return Writer;
    }

    public async Task SendPacket(byte[] packet)
    {
        try
        {
            if (Socket.Connected)
            {
                await Socket.SendAsync(
                    new ArraySegment<byte>(packet),
                    SocketFlags.None,
                    CancelToken.Token
                );
            }
        }
        catch
        {
            // ignore
        }
    }

    public async Task SendPacket(BasePacket packet, ushort seqNo = 0)
    {
        // Test
        if (packet.CmdId <= 0)
        {
            Logger.Debug("Tried to send packet with missing cmd id!");
            return;
        }

        // DO NOT REMOVE (unless we find a way to validate code before sending to client which I don't think we can)
        if (BannedPackets.Contains(packet.CmdId)) return;
        LogPacket("Send", packet.CmdId, packet.Body, Framing);
        if (packet.SeqNo == 0)
            packet.SeqNo = (ushort)Interlocked.Increment(ref DownStreamSeqNo);
        // On-wire wrapper seq must stay 0; the client keys handlers as (seq << 16) | cmdId.
        byte[] packetBytes = new PacketCodec().Encode(packet.CmdId, packet.Body, Framing, packet.UncompressedBodySize, 0);
        try
        {
            await SendPacket(packetBytes);
        }
        catch
        {
            // ignore
        }
    }

    public async Task SendPacket(int cmdId)
    {
        await SendPacket(new BasePacket((ushort)cmdId));
    }

    public async Task SendPacket(int cmdId, ushort seqNo)
    {
        var packet = new BasePacket((ushort)cmdId);
        packet.SeqNo = seqNo;
        await SendPacket(packet);
    }

    public async Task SendPacket(int cmdId, IMessage msg, ushort seqNo = 0)
    {
        var packet = new BasePacket((ushort)cmdId);
        packet.SetData(msg);
        packet.SeqNo = seqNo;
        await SendPacket(packet);
    }
}