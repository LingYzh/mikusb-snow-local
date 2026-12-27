using System.Diagnostics;
using MikuSB.Configuration;

namespace MikuSB.LocalLauncher.Services;

internal sealed class LaunchFlow(Workspace workspace)
{
    public async Task RunAsync(string action, Preferences settings, Action<LocalEndpoint?> publish,
        Action<string> log, CancellationToken cancellation)
    {
        var client = action != "server";
        if (client) workspace.CheckClient(settings);
        async Task<LocalEndpoint?> CheckSessionAsync(bool startingHere = false)
        {
            var current = await LocalEndpoint.ReadForDisplayAsync(workspace.Server, cancellation);
            if (current?.DisplayOnly != true || (startingHere && current.Phase == "syncing")) return current;
            publish(current);
            throw new InvalidOperationException(current.Phase == "syncing"
                ? "检测到本目录的服务，正在核实状态，请稍后再试。"
                : "已同步正在运行的服务，请使用与服务端相同的权限打开启动器。");
        }

        var state = await CheckSessionAsync();
        if (state?.Phase == "stopping") throw new InvalidOperationException("服务端正在关闭，请稍后再试。");
        var startHost = state == null && !LocalEndpoint.IsHosted(workspace.Server);
        if (startHost)
        {
            if (action == "client") throw new InvalidOperationException("请先启动本地服务端，或直接选择「启动游戏」。");
            if (!LocalEndpoint.IsPort(settings.Game))
                throw new InvalidOperationException("首选游戏端口无效，请在设置中修改。");
            if (!settings.Auto)
            {
                var status = Workspace.Probe(settings.GameAddress, settings.Game);
                if (status != "可用" || !LocalEndpoint.ValidGamePort(settings.Game, settings.Http, settings.Proxy)
                    || settings.Login == settings.Game)
                    throw new InvalidOperationException($"固定游戏端口 {settings.Game} 不可用，请更换端口或开启自动切换。");
            }
            cancellation.ThrowIfCancellationRequested();
            log("正在启动本地服务端…");
        }
        using var started = startHost ? workspace.StartServer() : null;

        var time = Stopwatch.StartNew();
        var seen = state != null;
        var missing = 0;
        while (state is not { Ready: true })
        {
            if (state?.Phase == "stopping")
                throw new InvalidOperationException("服务端已开始关闭，已取消本次启动。");
            if (started is { HasExited: true } && !LocalEndpoint.IsHosted(workspace.Server))
                throw new InvalidOperationException("服务端启动失败，请在控制台的「运行日志」中查看原因。");
            if (time.Elapsed > TimeSpan.FromSeconds(120))
                throw new TimeoutException("等待服务端加载超时，请查看控制台或服务端日志。");
            if (state != null)
            {
                publish(state);
                seen = true;
                missing = 0;
            }
            else if (!LocalEndpoint.IsHosted(workspace.Server) && ++missing >= (seen ? 3 : 40))
            {
                throw new InvalidOperationException("未收到服务端就绪信号，请打开控制台查看运行日志。");
            }
            await Task.Delay(350, cancellation);
            state = await CheckSessionAsync(started is { HasExited: false });
        }
        publish(state);
        if (!client) return;
        cancellation.ThrowIfCancellationRequested();
        workspace.CheckClient(settings);
        log("正在检查本地登录连接并启动游戏…");
        log(await workspace.StartGameAsync(state, "", cancellation));
    }
}
