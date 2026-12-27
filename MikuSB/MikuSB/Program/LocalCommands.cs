using System.IO.Pipes;
using System.Text;
using MikuSB.Configuration;
using MikuSB.Database;
using MikuSB.Database.Account;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Command;
using MikuSB.GameServer.Command.Commands;
using MikuSB.GameServer.Server;
using MikuSB.Loader;
using MikuSB.TcpSharp;
using MikuSB.Util;

namespace MikuSB.MikuSB.Program;

// The status pipe remains read-only. This second, serialized channel only accepts this install's launcher.
internal sealed class LocalCommands(LocalSession session, Action stop)
{
    private bool _stopping;

    public async Task RunAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) return;
        var channel = LocalControl.Channel(AppContext.BaseDirectory);
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(channel, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token);
                if (!LocalControl.IsLauncher(pipe, AppContext.BaseDirectory)) continue;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var request = await LocalControl.ReadAsync<LocalRequest>(pipe, LocalControl.RequestLimit, timeout.Token);
                timeout.CancelAfter(Timeout.Infinite);
                token.ThrowIfCancellationRequested();
                LocalReply reply;
                try { reply = await ExecuteAsync(request); }
                catch (Exception ex)
                {
                    MikuSB.Logger.Error("Launcher request failed.", ex);
                    reply = new(false, ex.GetBaseException().Message);
                }
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                await LocalControl.WriteAsync(pipe, reply, LocalControl.ReplyLimit, timeout.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    if (ex is not IOException) MikuSB.Logger.Warn($"Local console: {ex.Message}");
                    await Task.Delay(250);
                }
            }
            finally
            {
                // A launcher closing during the acknowledgement must not interrupt a confirmed shutdown.
                if (_stopping) stop();
            }
        }
    }

    private async Task<LocalReply> ExecuteAsync(LocalRequest request)
    {
        if (request.SessionId != session.Id)
            return new(false, "服务端已重新启动，请重新选择后再执行。");
        if (request.Text is null || request.Text.Length > LocalControl.CommandLimit ||
            request.Text.Any(char.IsControl))
            return new(false, "请使用不超过 1024 字的单行指令。");

        switch (request.Kind)
        {
            case "players":
            case "accounts":
                var players = DatabaseHelper.GetAllInstance<AccountData>()?
                    .Select(account =>
                    {
                        var online = Listener.GetActiveConnection(account.Uid)?.Player;
                        return new LocalPlayer(account.Uid, account.Username, online?.Data.Name ?? "", online != null);
                    })
                    .Where(p => request.Kind == "accounts" || p.Online)
                    .OrderByDescending(p => p.Online).ThenBy(p => p.Uid).ToArray();
                return new(true, "", Players: players ?? []);
            case "solo":
                return await CommandSolo.QueryAsync(request.Text, request.Uid);
            case "characters":
                var list = Listener.GetActiveConnection(request.Uid)?.Player?.CharacterManager?.CharacterData.Characters;
                if (list == null) return new(false, "玩家当前未在线，请重新选择玩家。");
                return new(true, "", Characters: list.ToArray()
                    .Select(c => new LocalCharacter(c.Guid, c.TemplateId, c.Level)).ToArray());
            case "launch":
                var pid = GameLaunchService.Launch(request.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                return new(true, $"已启动游戏客户端，进程号 {pid}。");
            case "shutdown" when request.Confirmed:
                if (HasClients()) return new(false, "仍有客户端连接，请先退出游戏再停止服务。");
                if (!DatabaseHelper.TrySaveDatabase())
                {
                    MikuSB.Logger.Warn("保存尚未完成，服务保持运行，待保存的数据将重试。");
                    return new(false, "存档写入尚未完成，已保留服务。请检查日志后再试。");
                }
                if (HasClients()) return new(false, "检测到新的客户端连接，服务仍在运行。");
                _stopping = true;
                session.Publish("stopping", ConfigManager.Config);
                return new(true, "进度已保存，正在关闭服务。");
            case "command":
                var command = LocalControl.Normalize(request.Text);
                if (command.Length == 0) return new(false, "请先输入指令。");
                if (LocalControl.NeedsConfirmation(request.Text) && !request.Confirmed)
                    return new(false, "请先确认本次操作。");
                var output = new ResponseSender(request.Confirmed);
                await CommandManager.HandleCommandAsync(command, output);
                return new(true, output.Result);
            default:
                return new(false, "未知或未经确认的操作。");
        }
    }

    private static bool HasClients()
    {
        lock (SocketListener.Connections) return SocketListener.Connections.Count > 0;
    }

    private sealed class ResponseSender(bool confirmed) : ISoloSender
    {
        public bool Confirmed => confirmed;
        private const int Limit = 48000;
        private readonly StringBuilder _text = new();
        public string Result => _text.Length == 0 ? "指令已执行，无返回内容。" : _text.ToString().TrimEnd();

        public int GetSender() => (int)ServerEnum.Console;

        public ValueTask SendMsg(string msg)
        {
            var remaining = Limit - _text.Length;
            if (remaining <= 0) return ValueTask.CompletedTask;
            _text.AppendLine(msg.Length <= remaining ? msg : msg[..remaining] + "\n… 输出过长，已截断。");
            return ValueTask.CompletedTask;
        }
    }
}
