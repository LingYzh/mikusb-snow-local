using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace MikuSB.Configuration;

/// <summary>Shared by the local server and both launchers. Never contains user or login data.</summary>
public sealed partial record LocalEndpoint(int GamePort, int HttpPort, int HttpsPort, int ProxyPort, string Phase)
{
    public const int DefaultGamePort = 24130;
    public const int DefaultLoginPort = 31443;
    public const int DefaultHttpPort = 21500;
    public const int DefaultProxyPort = 18888;
    public const string GameVariable = "SNOW_LOCAL_GAME_PORT";
    public const string HttpsVariable = "SNOW_LOCAL_LOGIN_PORT";
    public const string HttpVariable = "SNOW_LOCAL_HTTP_PORT";
    public const string ProxyVariable = "SNOW_LOCAL_PROXY_PORT";
    public Guid SessionId { get; init; }
    public bool Ready => Phase == "ready";

    public static bool IsPort(int port) => port is >= 1024 and <= 65535;
    public static bool IsLoginAlias(int port) => port is 443 or 11443 or 13443 or 18443 or 19443 or DefaultLoginPort;

    public static bool ValidGamePort(int port, int http, int proxy) =>
        IsPort(port) && !IsLoginAlias(port) && port != http && port != proxy && port != DefaultProxyPort;

    private bool IsValid() =>
        Phase is "starting" or "stopping" ||
        (Phase is "ready" or "loading" && ValidGamePort(GamePort, HttpPort, ProxyPort) &&
         IsPort(HttpPort) && IsPort(HttpsPort) && (ProxyPort == 0 || IsPort(ProxyPort)) &&
         HttpsPort != GamePort && HttpsPort != HttpPort && HttpsPort != ProxyPort && HttpPort != ProxyPort);

    public static async Task<LocalEndpoint> RequireReadyAsync(string serverDirectory, CancellationToken token = default)
    {
        var wait = Stopwatch.StartNew();
        do
        {
            var state = await ReadAsync(serverDirectory, token).ConfigureAwait(false);
            if (state is { Ready: true }) return state;
            if (state?.Phase == "stopping" || !IsHosted(serverDirectory)) break;
            await Task.Delay(300, token).ConfigureAwait(false);
        } while (wait.Elapsed < TimeSpan.FromSeconds(120));
        throw new InvalidOperationException("本目录的服务端尚未就绪，请先启动服务端并等待读取存档完成。");
    }

    public static string Channel(string serverDirectory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(serverDirectory)).ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root)), 0, 12);
        return "Snowbreak.Local." + id;
    }

    public static bool IsHosted(string serverDirectory) =>
        OperatingSystem.IsWindows() && HasGuard(Channel(serverDirectory));

    private static bool HasGuard(string channel)
    {
        try
        {
            if (!Mutex.TryOpenExisting(channel + ".host", out var guard)) return false;
            guard.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }
    }

    // A process with a listening TCP socket alone cannot qualify as the active local server.
    public static async Task<LocalEndpoint?> ReadAsync(string serverDirectory, CancellationToken token = default)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var channel = Channel(serverDirectory);
        token.ThrowIfCancellationRequested();
        if (!HasGuard(channel)) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(900);
        using var pipe = new NamedPipeClientStream(".", channel, PipeDirection.In,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(600, timeout.Token).ConfigureAwait(false);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid)) return null;
            using var owner = Process.GetProcessById(pid);
            var expected = Path.GetFullPath(Path.Combine(serverDirectory, "MikuSB.exe"));
            if (!string.Equals(owner.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase))
                return null;
            using var reader = new StreamReader(pipe, Encoding.UTF8);
            var line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            if (line is not { Length: > 0 and <= 256 } || owner.HasExited) return null;
            var state = JsonSerializer.Deserialize<LocalEndpoint>(line);
            if (state is null || !state.IsValid())
                return null;
            return state;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
                                   or System.ComponentModel.Win32Exception or ArgumentException or InvalidOperationException or JsonException)
        {
            // The host can exit between opening its mutex and reading the single status line.
            return null;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int processId);
}
