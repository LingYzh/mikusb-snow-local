using MikuSB.Data;
using MikuSB.Database;
using MikuSB.MikuSB.Tool;
using MikuSB.GameServer.Command;
using MikuSB.GameServer.Server;
using MikuSB.Internationalization;
using MikuSB.MikuSB.Update;
using MikuSB.TcpSharp;
using MikuSB.Util;
using System.Globalization;

namespace MikuSB.MikuSB.Program;

public class MikuSB
{
    public static readonly Logger Logger = new("MikuSB");
    public static readonly DatabaseHelper DatabaseHelper = new();
    public static readonly Listener Listener = new();
    public static readonly CommandManager CommandManager = new();

    // for exit signal
    private static readonly CancellationTokenSource _cts = new();
    private static int _exitCode = 0;

    public static async Task Main(string[] args)
    {
        Logger.ConsoleEnabled = args is not ["--launcher"];
        try { await RunAsync(); }
        catch (Exception ex)
        {
            Logger.Fatal("服务端启动或运行失败。", ex);
            Environment.ExitCode = 1;
        }
    }

    private static async Task RunAsync()
    {
        using var session = new LocalSession();
        if (!session.IsOwner)
        {
            if (Logger.ConsoleEnabled) Console.WriteLine("本目录已有服务端正在运行。");
            return;
        }
        var time = DateTime.Now;
        if (Logger.ConsoleEnabled) IConsole.InitConsole();
        LoaderManager.InitConfig();
        ShowAntiScamWarning();
        if (Logger.ConsoleEnabled && await UpdateService.TryStartSelfUpdateAsync())
            return;

        RegisterExitEvent();
        using var sdk = await LoaderManager.InitSdkServer();
        session.Publish("loading", ConfigManager.Config);
        LoaderManager.InitPacket();

        await LoaderManager.InitDatabase();
        Logger.Warn(I18NManager.Translate("Server.ServerInfo.WaitForAllDone"));

        await LoaderManager.InitResource();
        ResourceManager.IsLoaded = true;

        LoaderManager.InitCommand();
        HandbookGenerator.GenerateAll();
        var commands = new LocalCommands(session, () => RequestShutdown(0)).RunAsync(_cts.Token);
        session.Publish("ready", ConfigManager.Config);

        var elapsed = DateTime.Now - time;
        Logger.Info(I18NManager.Translate("Server.ServerInfo.ServerStarted",
            Math.Round(elapsed.TotalSeconds, 2).ToString(CultureInfo.InvariantCulture)));

        try
        {
            if (Logger.ConsoleEnabled) await IConsole.ListenConsole(_cts.Token);
            else await Task.Delay(Timeout.Infinite, _cts.Token);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { }
        finally
        {
            _cts.Cancel();
            await commands;
        }

        session.Publish("stopping", ConfigManager.Config);
        try { await sdk.StopAsync(); }
        catch (Exception ex) { Logger.Warn($"SDK shutdown: {ex.Message}"); }
        finally { await ProcessExit(Volatile.Read(ref _exitCode)); }
    }

    private static void ShowAntiScamWarning()
    {
        Logger.Warn("============================================================");
        Logger.Warn("MikuSB is completely free and open source.");
        Logger.Warn("If you paid anyone for this server, you were scammed.");
        Logger.Warn("Request a refund immediately and report the seller to us.");
        Logger.Warn("Discord: https://discord.gg/aMwCu9JyUR");
        Logger.Warn("============================================================");
    }

    #region Exit

    private static void RegisterExitEvent()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            Logger.Info(I18NManager.Translate("Server.ServerInfo.Shutdown"));
            RequestShutdown(0);
        };
        AppDomain.CurrentDomain.UnhandledException += (obj, arg) =>
        {
            Logger.Error(I18NManager.Translate("Server.ServerInfo.UnhandledException", obj.GetType().Name),
                (Exception)arg.ExceptionObject);
            Logger.Info(I18NManager.Translate("Server.ServerInfo.Shutdown"));
            RequestShutdown(1);
        };

        if (!Logger.ConsoleEnabled) return;
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            Logger.Info(I18NManager.Translate("Server.ServerInfo.CancelKeyPressed"));
            eventArgs.Cancel = true;
            RequestShutdown(0);
        };
    }

    private static void RequestShutdown(int exitCode)
    {
        Interlocked.Exchange(ref _exitCode, exitCode);
        _cts.Cancel();
    }

    private static async Task ProcessExit(int exitCode)
    {
        SocketConnection[] connections;
        lock (SocketListener.Connections) connections = [.. SocketListener.Connections.Values];
        foreach (var connection in connections) connection.Stop(true);

        DatabaseHelper.Stop();          // notify stop
        await DatabaseHelper.WaitAsync(); // wait AutoSave thread exit

        if (!DatabaseHelper.TrySaveDatabase()) exitCode = 1;

        Environment.Exit(exitCode);
    }

    # endregion
}
