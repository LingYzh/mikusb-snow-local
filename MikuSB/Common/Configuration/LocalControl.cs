using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace MikuSB.Configuration;

public sealed record LocalRequest(Guid SessionId, string Kind, string Text = "", int Uid = 0, bool Confirmed = false);
public sealed record LocalPlayer(int Uid, string Account, string DisplayName, bool Online);
public sealed record LocalCharacter(uint Guid, ulong TemplateId, uint Level);
public sealed record LocalSoloChoice(uint Id, string Label, string Detail, string Key);
public sealed record LocalReply(bool Ok, string Text, LocalPlayer[]? Players = null, LocalCharacter[]? Characters = null,
    LocalSoloChoice[]? Choices = null);

public static class LocalControl
{
    public const int CommandLimit = 1024;
    public const int RequestLimit = 8192;
    public const int ReplyLimit = 512 * 1024;
    public static string Channel(string server) => LocalEndpoint.Channel(server) + ".console";

    // Match the console parser: a leading slash is optional and a target may precede a command.
    public static string Normalize(string input)
    {
        var value = input.Trim();
        return value.StartsWith('/') ? value[1..].TrimStart() : value;
    }

    public static string[] Words(string input) => Normalize(input)
        .Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(s => !s.StartsWith('@')).ToArray();

    public static bool IsPassPurchase(string input) => Words(input) is ["solo", "pass", var n, ..] &&
        uint.TryParse(n, out var count) && count is 1 or 5 or 10;

    public static bool NeedsConfirmation(string input) => Words(input) switch
    {
        ["account", "delete", ..] => true,
        ["solo", ..] => IsPassPurchase(input),
        ["girl" or "g" or "giveall" or "ga", _, var value, ..] => int.TryParse(value, out var id) && id == -1,
        _ => false
    };

    public static async Task<LocalReply> SendAsync(string server, LocalRequest request, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows() || request.SessionId == Guid.Empty)
            throw new InvalidOperationException("当前服务端不支持内置控制台，请先使用新版重新启动服务。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var pipe = new NamedPipeClientStream(".", Channel(server), PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(1800, timeout.Token).ConfigureAwait(false);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var id)
                || !IsPeer(id, Path.Combine(server, "MikuSB.exe")))
                throw new InvalidOperationException("无法确认本地服务端的来源。");
            await WriteAsync(pipe, request, RequestLimit, timeout.Token).ConfigureAwait(false);
            return await ReadAsync<LocalReply>(pipe, ReplyLimit, timeout.Token).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("控制台暂时未连接，请检查服务端是否就绪。");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("等待指令结果超时。请核对运行日志，避免重复执行。");
        }
        catch (IOException)
        {
            throw new InvalidOperationException("控制台连接中断，请核对服务状态和执行结果。");
        }
    }

    public static bool IsLauncher(NamedPipeServerStream pipe, string server)
    {
        var root = Directory.GetParent(Path.TrimEndingDirectorySeparator(Path.GetFullPath(server)));
        return root != null && GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid)
            && IsPeer(pid, Path.Combine(root.FullName, "SnowbreakLocalLauncher.exe"));
    }

    private static bool IsPeer(int pid, string path)
    {
        using var process = Process.GetProcessById(pid);
        return string.Equals(process.MainModule?.FileName, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
            && !process.HasExited;
    }

    public static async Task WriteAsync<T>(Stream stream, T value, int limit, CancellationToken token)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(value);
        if (data.Length > limit) throw new InvalidDataException("控制台消息过长。");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, data.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(data, token).ConfigureAwait(false);
    }

    public static async Task<T> ReadAsync<T>(Stream stream, int limit, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > limit) throw new InvalidDataException("控制台消息长度无效。");
        var data = new byte[length];
        await stream.ReadExactlyAsync(data, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(data) ?? throw new InvalidDataException("控制台消息为空。");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int processId);
}
