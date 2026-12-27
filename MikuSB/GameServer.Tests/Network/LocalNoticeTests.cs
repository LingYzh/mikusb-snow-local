using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using MikuSB.Configuration;
using MikuSB.SdkServer;
using Xunit;

namespace MikuSB.GameServer.Tests.Network;

public sealed class LocalNoticeTests
{
    [Theory]
    [InlineData("127.0.0.1", "GET", LocalNotice.Route, 200)]
    [InlineData("127.0.0.1", "HEAD", LocalNotice.Route, 200)]
    [InlineData("::1", "GET", LocalNotice.Route, 200)]
    [InlineData("127.0.0.1", "POST", LocalNotice.Route, 405)]
    [InlineData("127.0.0.1", "PUT", LocalNotice.Route, 405)]
    [InlineData("127.0.0.1", "OPTIONS", LocalNotice.Route, 405)]
    [InlineData("192.0.2.1", "GET", LocalNotice.Route, 404)]
    [InlineData(null, "GET", LocalNotice.Route, 404)]
    [InlineData("127.0.0.1", "GET", "/getGameConfig", 204)]
    [InlineData("127.0.0.1", "POST", "/login", 204)]
    [InlineData("127.0.0.1", "GET", LocalNotice.Route + ".old", 204)]
    [InlineData("127.0.0.1", "GET", LocalNotice.Route + "/child", 204)]
    public async Task Only_the_exact_loopback_notice_is_readable(string? remote, string method, string path, int expected)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.LocalPort = 31009;
        ctx.Connection.RemoteIpAddress = remote == null ? null : IPAddress.Parse(remote);
        ctx.Request.Host = new HostString("127.0.0.1", 31009);
        ctx.Request.Path = path;
        ctx.Request.Method = method;
        ctx.Request.QueryString = new QueryString("?private=not-reflected");
        using var output = new MemoryStream();
        ctx.Response.Body = output;
        await LocalNotice.Serve(ctx, next =>
        {
            next.Response.StatusCode = 204;
            return Task.CompletedTask;
        });
        Assert.Equal(expected, ctx.Response.StatusCode);
        if (expected == 200)
        {
            Assert.Equal("text/plain; charset=utf-8", ctx.Response.ContentType);
            Assert.Equal(Encoding.UTF8.GetByteCount(LocalLoginNotice.Text), ctx.Response.ContentLength);
            Assert.Equal("no-store", ctx.Response.Headers.CacheControl);
            Assert.Equal("nosniff", ctx.Response.Headers["X-Content-Type-Options"]);
        }
        if (expected == 405) Assert.Equal("GET, HEAD",ctx.Response.Headers.Allow);
        var text = Encoding.UTF8.GetString(output.ToArray());
        Assert.Equal(method == "GET" && expected == 200 ? LocalLoginNotice.Text : "", text);
        Assert.DoesNotContain("not-reflected", text);
        Assert.False(ctx.Response.Headers.ContainsKey("Set-Cookie"));
    }
}
