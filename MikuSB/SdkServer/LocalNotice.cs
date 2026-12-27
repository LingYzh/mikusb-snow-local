using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using MikuSB.Configuration;

namespace MikuSB.SdkServer;

/// <summary>Use only the existing local endpoints. The launcher also embeds this text offline.</summary>
internal static class LocalNotice
{
    internal const string Route = "/privacy/tgame/tgame_pc_jinshan_privacy.html";
    private static readonly byte[] Page = Encoding.UTF8.GetBytes(LocalLoginNotice.Text);

    internal static async Task Serve(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if (request.Path != Route)
        {
            await next(context);
            return;
        }

        var response = context.Response;
        if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote))
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            response.Headers.Allow = "GET, HEAD";
            return;
        }
        response.ContentType = "text/plain; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.ContentLength = Page.Length;
        if (HttpMethods.IsGet(request.Method))
            await response.Body.WriteAsync(Page, context.RequestAborted);
    }
}
