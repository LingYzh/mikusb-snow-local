using MikuSB.Enums.Packet;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Server.Packet;
using MikuSB.GameServer.Server.CallGS.Handlers.Chapter;
using MikuSB.TcpSharp;
using MikuSB.Util;
using System.Buffers;
using System.Net;
using System.Net.Sockets;

namespace MikuSB.GameServer.Server;

public class Connection(Socket socket, IPEndPoint remote) : SocketConnection(socket, remote)
{
    private static readonly Logger Logger = new("GameServer");

    public PlayerInstance? Player { get; set; }
    internal SettlementRetry? LastSettlement { get; set; }

    // Console claims and packets can arrive from different threads for the same player.
    // This gate is per session, never shared across players.
    internal SemaphoreSlim PlayerActions { get; } = new(1, 1);

    private static readonly HashSet<string> DummyPacketNames =
    [
        
    ];

    public override async void Start()
    {
        Logger.Info($"New connection from {RemoteEndPoint}.");
        State = SessionStateEnum.WAITING_FOR_TOKEN;
        await ReceiveLoop();
    }

    private int _stopped;

    public override void Stop(bool isServerStop = false) => CloseConnection(isServerStop, false);

    private void CloseConnection(bool isServerStop, bool transportLost)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        try
        {
            LocalReconnect.Detach(this, isServerStop || !transportLost);
        }
        catch (Exception ex)
        {
            Logger.Warn($"Unable to retain disconnected session ({ex.GetType().Name}).");
        }
        finally
        {
            Player?.OnLogoutAsync();
            SocketListener.UnregisterConnection(this);
            base.Stop(isServerStop);
        }
    }

    public static int GetInt32(byte[] buf, int index)
    {
        int networkValue = BitConverter.ToInt32(buf, index);
        return IPAddress.NetworkToHostOrder((int)networkValue);
    }

    protected async Task ReceiveLoop()
    {
        bool transportLost = false;
        try
        {
            var stream = new NetworkStream(Socket, ownsSocket: false);

            while (SocketConnected())
            {
                var decodedPacket = await new PacketCodec().ReadPacketAsync(stream, CancelToken.Token);

                if (decodedPacket == null)
                {
                    Logger.Info("Client disconnected");
                    break;
                }

                switch (decodedPacket.Framing)
                {
                    case PacketFraming.FourByteLittleEndianLength:
                    case PacketFraming.TwoByteBigEndianLength:
                        Framing = decodedPacket.Framing;
                        Logger.Info($"Recv {LogMap.GetValueOrDefault(decodedPacket.CmdId, "Unknown")}({decodedPacket.CmdId}) framing={Framing} size={decodedPacket.Body.Length}");
                        LogPacket("Recv", decodedPacket.CmdId, decodedPacket.Body.ToArray(), Framing);
                        await HandlePacket(decodedPacket.CmdId, decodedPacket.Body.ToArray());
                        break;

                    case PacketFraming.Control:
                        Framing = PacketFraming.TwoByteBigEndianLength;
                        Logger.Info($"Control/handshake packet received, {decodedPacket.Body.Length} bytes");
                        break;

                    case PacketFraming.Unknown:
                        Logger.Warn($"Unknown packet format received, {decodedPacket.Body.Length} bytes: {Convert.ToHexString(decodedPacket.Body.AsSpan(0, Math.Min(64, decodedPacket.Body.Length)))}");
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            Logger.Info("ReceiveLoop cancelled");
        }
        catch (Exception ex) when (ex is SocketException or IOException { InnerException: SocketException })
        {
            transportLost = !CancelToken.IsCancellationRequested;
            Logger.Info($"ReceiveLoop disconnected ({ex.GetType().Name})");
        }
        catch (Exception ex)
        {
            Logger.Info($"ReceiveLoop error: {ex}");
        }
        finally
        {
            CloseConnection(false, transportLost);
        }
    }

    private async Task HandlePacket(ushort opcode, byte[] payload)
    {
        var packetName = LogMap.GetValueOrDefault(opcode);
        if (DummyPacketNames.Contains(packetName!))
        {
            await SendDummy(packetName!);
            Logger.Info($"[Dummy] Send Dummy {packetName}");
            return;
        }

        // Find the Handler for this opcode
        var handler = HandlerManager.GetHandler(opcode);
        if (handler != null)
        {
            // Handle
            // Make sure session is ready for packets
            await PlayerActions.WaitAsync();
            try
            {
                await handler.OnHandle(this, payload, (ushort)DownStreamSeqNo);
            }
            catch (Exception e)
            {
                Logger.Error(e.Message, e);
            }
            finally
            {
                PlayerActions.Release();
            }
            return;
        }

        if (ConfigManager.Config.ServerOption.EnableDebug &&
                 ConfigManager.Config.ServerOption.DebugNoHandlerPacket && !IgnoreLog.Contains(opcode))
            Logger.Error($"No handler found for {packetName}({opcode})");

        //if (ConfigManager.Config.ServerOption.AutoSendResponseWhenNoHandler)
        //{
        //    await SendDummy(packetName);
        //}

    }

    private async Task SendDummy(string packetName)
    {
        var respName = packetName.Replace("Req", "Rsp"); // Get the response packet name
        if (respName == packetName) return; // do not send rsp when resp name = recv name
        var respOpcode = LogMap.FirstOrDefault(x => x.Value == respName).Key; // Get the response opcode

        // Send Rsp
        await SendPacket(respOpcode);
    }
}