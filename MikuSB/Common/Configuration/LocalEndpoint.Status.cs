using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

namespace MikuSB.Configuration;

public sealed partial record LocalEndpoint
{
    // A public view cannot become a command session, even if a sender appends a SessionId.
    private sealed record View(int GamePort, int HttpPort, int HttpsPort, int ProxyPort, string Phase, bool Admin);
    [JsonIgnore] public bool? ObservedAdmin { get; private init; }
    [JsonIgnore] public bool DisplayOnly => ObservedAdmin.HasValue || Phase == "syncing";
    public static bool IsAdministrator { get; } = CheckAdmin();

    private static bool CheckAdmin()
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var user = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public byte[] EncodeView() => JsonSerializer.SerializeToUtf8Bytes(
        new View(GamePort, HttpPort, HttpsPort, ProxyPort, Phase, IsAdministrator));

    [SupportedOSPlatform("windows")]
    public static NamedPipeServerStream CreateViewPipe(string channel)
    {
        // The account SID is the same for both UAC tokens. The default owner can be Administrators.
        using var user = WindowsIdentity.GetCurrent();
        var sid = user.User ?? throw new UnauthorizedAccessException();
        var acl = new PipeSecurity();
        acl.SetOwner(sid);
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.Read | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(channel + ".view", PipeDirection.Out, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 512, acl);
    }

    // Only the launcher may use this fallback for display. Game launch and commands need the original channel.
    public static async Task<LocalEndpoint?> ReadForDisplayAsync(string serverDirectory, CancellationToken token = default)
    {
        var state = await ReadAsync(serverDirectory, token).ConfigureAwait(false);
        if (state != null || !OperatingSystem.IsWindows() || !IsHosted(serverDirectory)) return state;
        var view = await ReadViewAsync(serverDirectory, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!IsHosted(serverDirectory)) return null;
        // If both sides have the same token type, a busy primary pipe is a temporary miss.
        return view != null && view.ObservedAdmin != IsAdministrator
            ? view : new LocalEndpoint(0, 0, 0, 0, "syncing");
    }

    [SupportedOSPlatform("windows")]
    internal static async Task<LocalEndpoint?> ReadViewAsync(string serverDirectory, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(750);
        using var pipe = new NamedPipeClientStream(".", Channel(serverDirectory) + ".view", PipeDirection.In,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(450, timeout.Token).ConfigureAwait(false);
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User is not { } sid || !sid.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier))) ||
                !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid)) return null;
            // MainModule needs process-memory access, which a standard launcher lacks for an elevated server.
            using var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
            var expected = Path.GetFullPath(Path.Combine(serverDirectory, "MikuSB.exe"));
            var size = Math.Max(512, expected.Length + 1);
            var image = new StringBuilder(size);
            if (process.IsInvalid || !QueryFullProcessImageName(process, 0, image, ref size) ||
                !string.Equals(image.ToString(), expected, StringComparison.OrdinalIgnoreCase)) return null;
            var data = new byte[256];
            var count = 0;
            while (count < data.Length)
            {
                var read = await pipe.ReadAsync(data.AsMemory(count), timeout.Token).ConfigureAwait(false);
                if (read == 0) break;
                count += read;
            }
            if (count is 0 or 256 || !GetExitCodeProcess(process, out var code) || code != 259 /* STILL_ACTIVE */)
                return null;
            var view = JsonSerializer.Deserialize<View>(data.AsSpan(0, count));
            if (view == null) return null;
            var result = new LocalEndpoint(view.GamePort, view.HttpPort, view.HttpsPort, view.ProxyPort, view.Phase)
                { ObservedAdmin = view.Admin };
            return result.IsValid() ? result : null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
                                   or System.ComponentModel.Win32Exception or ArgumentException or InvalidOperationException or JsonException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
}
