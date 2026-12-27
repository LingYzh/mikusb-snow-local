using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using MikuSB.Configuration;
using MikuSB.LocalLauncher.Services;

namespace MikuSB.LocalLauncher;

internal sealed partial class LauncherModel
{
    public bool CanExecute(object? parameter) => parameter switch
    {
        "reopenAdmin" => ShowReopen && !_busy && !_sending,
        "start" or "client" => !ReadOnlySession && !_busy && !_sending && !_playing && !Requested && _session?.Phase != "stopping",
        "server" => !_busy && !_sending && _session == null,
        "consolePower" => !ReadOnlySession && ShowConsole && !_busy && !_sending && !Confirming && !Choosing &&
            (_session == null || Online && !_playing && !Requested),
        "send" => !ReadOnlySession && ShowConsole && Online && !_sending && !_busy && !Choosing && !Confirming &&
            !string.IsNullOrWhiteSpace(CommandText) && CommandText.Length <= LocalControl.CommandLimit,
        "confirm" => !ReadOnlySession && ShowConsole && Confirming && !_sending && Online,
        "cancel" => Confirming,
        "consoleCopy" => ConsoleOutput.Length != 0,
        "consoleClear" => !_readingLog,
        "categories" => CanEditForm,
        string key when key.Contains(':') => CanEditForm,
        "prepare" => !Syncing && !_busy && !_testing,
        "defaults" or "save" => !_busy && !_testing,
        _ => true
    };

    public async void Execute(object? parameter)
    {
        if (parameter is string action) await RunAsync(action);
    }

    public async Task RunAsync(string action)
    {
        if (!CanExecute(action) || _close.IsCancellationRequested) return;
        try
        {
            switch (action)
            {
                case "close": case "minimize": case "maximize":
                    _window(action); return;
                case "settings": case "routing": case "menu": case "logs": case "loginHelp": case "console": case "back":
                    Navigate(action); break;
                case "consoleHome":
                    ClosePicker();
                    _pending = null;
                    _page = "";
                    Notice = "";
                    _window("back");
                    break;
                case "dismiss": Notice = ""; break;
                case "about": ShowAbout = !ShowAbout; _window("about"); break;
                case "folder": Workspace.Reveal(RootPath); break;
                case "saves": Workspace.Reveal(SavePath); break;
                case "openlog":
                    var file = Path.Combine(_config.LogPath, "Server.log");
                    Workspace.Reveal(File.Exists(file) ? file : _config.LogPath);
                    break;
                case "copy":
                    var lines = Entries.Select(x => $"{x.At}  {x.Message}");
                    Clipboard.SetText(string.Join(Environment.NewLine, lines));
                    Notify("启动记录已复制。");
                    break;
                case "defaults":
                    _preferred = LocalEndpoint.DefaultGamePort.ToString();
                    _auto = true;
                    Edited();
                    _window("port");
                    break;
                case "save":
                    var port = EditedPort();
                    if (!_auto && !Online && Workspace.Probe(_config.GameAddress, port) != "可用")
                        throw new InvalidOperationException("所选固定端口当前不可用，请更换端口或开启自动切换。");
                    var loopbackChanged = _loginLoopback != _config.LoginLoopback;
                    _config = _workspace.Save(port, _auto, _loginLoopback);
                    _configError = "";
                    _probe = null;
                    Navigate("back");
                    Notify(loopbackChanged ? "回环设置已保存，下次启动游戏时生效。" :
                        Online ? "设置已保存，下次启动服务端时生效。" : "启动设置已保存。");
                    break;
                case "prepare":
                    Reload();
                    await PollAsync();
                    if (_close.IsCancellationRequested) return;
                    if (_session is { Ready: true, ProxyPort: > 0 } current && LoginLoopback)
                    {
                        _testing = true;
                        SettingsMessage = "";
                        Refresh();
                        try
                        {
                            await LocalLogin.CheckAsync(current, _close.Token);
                            if (_session == current && !_close.IsCancellationRequested)
                                Notify($"回环连通。代理 {current.ProxyPort} → 登录 {current.HttpsPort}。");
                        }
                        finally { _testing = false; }
                        break;
                    }
                    if (Allocated)
                    {
                        Notify($"游戏 {ActiveGame}  ·  登录 {ActiveLogin}  ·  HTTP {ActiveHttp}  ·  代理 {ActiveProxy}");
                        break;
                    }
                    CheckPorts();
                    break;
                case "reopenAdmin":
                    await ReopenAdminAsync();
                    break;
                case "server": case "client": case "start":
                    if (!ShowConsole) Navigate("back");
                    _busy = true;
                    _probe = null;
                    Refresh();
                    try
                    {
                        Reload();
                        await _flow.RunAsync(action, _config, Publish, text =>
                        {
                            Log(text);
                            AppendOutput(text, false);
                        }, _close.Token);
                        if (action != "server") _launchUntil = Environment.TickCount64 + 9000;
                    }
                    finally { _busy = false; }
                    break;
                default:
                    if (ShowConsole) await ConsoleActionAsync(action);
                    break;
            }
        }
        catch (OperationCanceledException) when (_close.IsCancellationRequested) { return; }
        catch (Exception ex) { Report(ex); }
        if (!_close.IsCancellationRequested) Refresh();
    }

    // Only this explicit button requests UAC. Do not transfer console input or pending operations.
    private async Task ReopenAdminAsync()
    {
        _busy = true;
        Refresh();
        try
        {
            var state = await LocalEndpoint.ReadForDisplayAsync(_workspace.Server, _close.Token);
            if (_close.IsCancellationRequested) return;
            Publish(state);
            if (!ShowReopen) return;
            var path = Path.Combine(_workspace.Root, "SnowbreakLocalLauncher.exe");
            if (!string.Equals(Environment.ProcessPath, path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请从本地服务根目录以管理员身份打开启动器。");
            using var next = Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = _workspace.Root
            });
            if (next != null) _window("close");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Notify("已取消重开，继续只读查看。本地服务保持运行。", Sand);
        }
        finally { _busy = false; }
    }

    private void Navigate(string action)
    {
        if (ShowConsole && action == "back")
        {
            if (Confirming) { _pending = null; _window(FormOpen ? "form" : "input"); return; }
            if (Choosing) { ClosePicker(); _window("form"); return; }
            if (FormOpen) { OpenForm(""); return; }
        }
        if (ShowConsole && action != "console")
        {
            ClosePicker();
            _pending = null;
        }
        if (action == "back" && HomeEnabled) { Notice = ""; return; }
        _page = action == "back" ? "" : action;
        Notice = "";
        if (ShowSheet)
            SheetTitle = ShowLoginHelp ? LocalLoginNotice.Title : ShowLogs ? "启动记录" : "启动设置";
        if (ShowSettings)
        {
            _probe = null;
            try { Reload(); }
            finally { ResetEditor(); }
        }
        _window(action);
    }

    private void CheckPorts()
    {
        if (!int.TryParse(_preferred, out var port) || !LocalEndpoint.IsPort(port))
            throw new ArgumentException("请输入 1024–65535 之间的端口。");
        _testedGame = port;
        _probe = [
            Workspace.Probe(_config.GameAddress, port),
            Workspace.Probe(_config.HttpAddress, _config.Login),
            Workspace.Probe(_config.HttpAddress, _config.Http),
            Workspace.Probe("127.0.0.1", _config.Proxy)
        ];
        if (_probe[0] == "可用" &&
            (!LocalEndpoint.ValidGamePort(port, _config.Http, _config.Proxy) || port == _config.Login))
            _probe[0] = "冲突";
        SettingsMessage = "";
        var result = $"{GameDetail}，{LoginDetail}，{HttpDetail}，{ProxyDetail}。";
        if (Conflict)
        {
            var fixedConflict = !_auto && _probe[0] != "可用";
            var message = fixedConflict ? "固定游戏端口不可用，请更改端口或开启自动切换。" :
                "检测到占用或限制，启动时将自动选择空闲端口。";
            if (fixedConflict) SettingsMessage = message;
            else Notify(message, Sand);
            Log(result, Sand);
        }
        else { Log(result, Green); Notify("检测完成，当前端口可用。"); }
    }

    private void Publish(LocalEndpoint? session)
    {
        if (_session == session) return;
        var previous = _session;
        _session = session;
        ResetSessionTools(session, previous);
        _probe = null;
        switch (session?.Phase)
        {
            case "syncing": Log(AccessHint, Sand); break;
            case "starting": Log("本地服务端正在初始化。"); break;
            case "loading": Log("正在加载本地资源与存档…"); break;
            case "stopping": Log("服务端正在保存并退出。"); break;
            case "ready":
                var changes = new List<string>();
                void Record(string label, int preferred, int actual)
                {
                    if (preferred != actual) changes.Add($"{label} {preferred} → {actual}");
                }
                Record("游戏", _config.Game, session.GamePort);
                Record("登录", _config.Login, session.HttpsPort);
                Record("HTTP", _config.Http, session.HttpPort);
                Record("代理", _config.Proxy, session.ProxyPort);
                if (changes.Count > 0) Notify("本次端口调整  " + string.Join("，", changes), Sand);
                else if (_busy) Notify("本地服务端已就绪。");
                AppendOutput(ReadOnlySession
                    ? $"已同步正在运行的本地服务。游戏端口 {ActiveGame}，登录端口 {ActiveLogin}。\n\n{AccessHint}"
                    : $"已连接到 MikuSB。游戏端口 {ActiveGame}，登录端口 {ActiveLogin}。使用 /help 查看可用指令。", false);
                Log($"端口已同步。{GameDetail}，{LoginDetail}，{HttpDetail}，{ProxyDetail}。", Green);
                break;
            case null when previous != null:
                Log("本地服务端会话已结束。", Gray);
                _launchUntil = 0;
                break;
        }
        Refresh();
    }

    public async Task PollAsync()
    {
        if (_polling || _close.IsCancellationRequested) return;
        _polling = true;
        try
        {
            var changed = false;
            var now = Environment.TickCount64;
            if (_launchUntil != 0 && now >= _launchUntil) { _launchUntil = 0; changed = true; }
            if (Notice.Length > 0 && now >= _noticeUntil) { Notice = ""; changed = true; }
            if (!_busy)
            {
                var observed = _session;
                var state = await LocalEndpoint.ReadForDisplayAsync(_workspace.Server, _close.Token);
                if (!_busy && !_close.IsCancellationRequested && ReferenceEquals(observed, _session))
                {
                    if (state is { Phase: not "syncing" } || _session == null || Syncing || ++_misses >= 2)
                    {
                        _misses = 0;
                        Publish(state);
                    }
                }
            }
            if (!_close.IsCancellationRequested && (Online || _playing || Requested || now >= _nextGameCheck))
            {
                _nextGameCheck = now + 10000;
                var path = _config.GamePath;
                var game = await Task.Run(() => Workspace.IsGameRunning(path));
                if (_close.IsCancellationRequested || path != _config.GamePath) return;
                if (_playing != game)
                {
                    _playing = game;
                    if (game) _launchUntil = 0;
                    Log(game ? "游戏客户端已启动。" : "游戏客户端已退出。", game ? Green : Gray);
                    changed = true;
                }
            }
            if (changed && !_close.IsCancellationRequested) Refresh();
            await ReadLogAsync();
        }
        catch (OperationCanceledException) when (_close.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (Entries.FirstOrDefault()?.Message != ex.Message) Log(ex.Message, Sand);
        }
        finally { _polling = false; }
    }
}
