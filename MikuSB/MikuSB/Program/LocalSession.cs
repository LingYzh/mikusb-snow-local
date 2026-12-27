using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using MikuSB.Configuration;

namespace MikuSB.MikuSB.Program;

/// <summary>A per-installation lifetime guard and an outbound-only, current-user status pipe.</summary>
internal sealed class LocalSession : IDisposable
{
    private readonly Mutex? _instance;
    private readonly CancellationTokenSource _close = new();
    private readonly Task _serving = Task.CompletedTask;
    private sealed record Status(byte[] Session, byte[] View);
    private Status _message;
    public Guid Id { get; } = Guid.NewGuid();
    public bool IsOwner { get; } = true;

    public LocalSession()
    {
        _message = Encode(new LocalEndpoint(0, 0, 0, 0, "starting") { SessionId = Id });
        if (!OperatingSystem.IsWindows()) return;
        var channel = LocalEndpoint.Channel(AppContext.BaseDirectory);
        _instance = new Mutex(false, channel + ".host", out var first);
        IsOwner = first;
        if (first)
        {
            _serving = Task.WhenAll(ServeAsync(channel, false, _close.Token), ServeAsync(channel, true, _close.Token));
        }
    }

    private static Status Encode(LocalEndpoint endpoint) =>
        new(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(endpoint) + "\n"), endpoint.EncodeView());

    public void Publish(string phase, ConfigContainer config) =>
        Volatile.Write(ref _message, Encode(new LocalEndpoint(config.GameServer.Port,
            config.HttpServer.Port, config.HttpServer.HttpsPort, config.Proxy.Enabled ? config.Proxy.Port : 0, phase) { SessionId = Id }));

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task ServeAsync(string channel, bool view, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = view ? LocalEndpoint.CreateViewPipe(channel) :
                    new NamedPipeServerStream(channel, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                var status = Volatile.Read(ref _message);
                await pipe.WriteAsync(view ? status.View : status.Session, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (token.IsCancellationRequested) break;
                await Task.Delay(200).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        _close.Cancel();
        // Close both pipe instances before another server can acquire this directory.
        try { _serving.GetAwaiter().GetResult(); }
        finally
        {
            _instance?.Dispose();
            _close.Dispose();
        }
    }
}
