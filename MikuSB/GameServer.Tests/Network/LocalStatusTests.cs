using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using MikuSB.Configuration;
using Xunit;

namespace MikuSB.GameServer.Tests.Network;

public sealed class LocalStatusTests
{
    [Fact]
    public void PublicViewDoesNotExportASessionOrCommands()
    {
        var state = new LocalEndpoint(24131, 21501, 31444, 18889, "ready") { SessionId = Guid.NewGuid() };
        using var view = JsonDocument.Parse(state.EncodeView());
        var fields = view.RootElement;
        Assert.Equal(new[] { "Admin", "GamePort", "HttpPort", "HttpsPort", "Phase", "ProxyPort" },
            fields.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(24131, fields.GetProperty("GamePort").GetInt32());
        Assert.Equal(31444, fields.GetProperty("HttpsPort").GetInt32());
        Assert.Equal("ready", fields.GetProperty("Phase").GetString());
        Assert.Equal(LocalEndpoint.IsAdministrator, fields.GetProperty("Admin").GetBoolean());
        var primary = JsonSerializer.Serialize(state);
        Assert.DoesNotContain("ObservedAdmin", primary);
        Assert.DoesNotContain("DisplayOnly", primary);
        Assert.Equal(state, JsonSerializer.Deserialize<LocalEndpoint>(primary));
    }

    [Fact]
    public void StatusChannelIsOutboundOnlyAndScopedToItsLocalAccount()
    {
        if (OperatingSystem.IsWindows()) CheckAcl();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CheckAcl()
    {
        using var server = LocalEndpoint.CreateViewPipe("Snow.Test." + Guid.NewGuid().ToString("N"));
        using var user = WindowsIdentity.GetCurrent();
        var acl = server.GetAccessControl();
        Assert.False(server.CanRead);
        Assert.True(server.CanWrite);
        Assert.Equal(user.User, acl.GetOwner(typeof(SecurityIdentifier)));
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToArray();
        var allow = Assert.Single(rules, r => r.AccessControlType == AccessControlType.Allow);
        Assert.Equal(user.User, allow.IdentityReference);
        Assert.True(allow.PipeAccessRights.HasFlag(PipeAccessRights.ReadData));
        Assert.False(allow.PipeAccessRights.HasFlag(PipeAccessRights.WriteData));
        Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Deny &&
            ((SecurityIdentifier)r.IdentityReference).IsWellKnown(WellKnownSidType.NetworkSid));
    }

    [Fact]
    public async Task GuardWithoutAnAuthenticatedHostBlocksLaunchButCannotStopAnything()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Null(await LocalEndpoint.ReadForDisplayAsync(path));
        using (var guard = new Mutex(false, LocalEndpoint.Channel(path) + ".host"))
        {
            using var notTheServer = LocalEndpoint.CreateViewPipe(LocalEndpoint.Channel(path));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var connected = notTheServer.WaitForConnectionAsync(timeout.Token);
            var read = await LocalEndpoint.ReadForDisplayAsync(path, timeout.Token);
            await connected;
            Assert.NotNull(read);
            Assert.True(read.DisplayOnly);
            Assert.Null(read.ObservedAdmin);
            Assert.Equal("syncing", read.Phase);
            Assert.Equal(0, read.GamePort);
            Assert.Equal(Guid.Empty, read.SessionId);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                LocalControl.SendAsync(path, new(read.SessionId, "shutdown", Confirmed: true), timeout.Token));
        }
        Assert.Null(await LocalEndpoint.ReadForDisplayAsync(path));
    }
}
