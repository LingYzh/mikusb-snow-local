using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MikuSB.Util;

namespace MikuSB.SdkServer.Utils;

public class RequestLoggingMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, Logger logger)
    {
        var request = context.Request;
        var path = request.Path.Value ?? "";
        if (!ConfigManager.Config.HttpServer.EnableLog ||
            path.StartsWith("/report", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/log/", StringComparison.OrdinalIgnoreCase) || path == "/alive")
        {
            await next(context);
            return;
        }

        // UseRouting has already matched the request. Only log the route template, never
        // account identifiers in path segments, query parameters, or the login body.
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "<unmatched>";
        await next(context);
        var status = context.Response.StatusCode;
        var message = $"{request.Method} {route} => {status}";
        if (status < 400) logger.Info(message);
        else if (status < 500) logger.Warn(message);
        else logger.Error(message);
    }
}
