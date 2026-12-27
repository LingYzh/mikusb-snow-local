using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using MikuSB.Configuration;
using MikuSB.LocalLauncher.Services;

namespace MikuSB.LocalLauncher;

internal sealed record Entry(string At, string Tint, string Message);

internal sealed partial class LauncherModel : INotifyPropertyChanged, ICommand, IDisposable
{
    private const string Green = "#087957", Blue = "#1968BC", Sand = "#A75205", Red = "#B83B23", Gray = "#546C87";
    private readonly Workspace _workspace;
    private readonly LaunchFlow _flow;
    private readonly CancellationTokenSource _close = new();
    private readonly Action<string> _window;
    private Preferences _config;
    private LocalEndpoint? _session;
    private string _page = "";
    private string[]? _probe;
    private int _testedGame;
    private string _preferred = "";
    private bool _auto, _loginLoopback, _testing;
    private bool _busy, _polling, _playing;
    private long _noticeUntil, _launchUntil, _nextGameCheck;
    private int _misses;
    private string _configError = "";

    public LauncherModel(Workspace workspace, Action<string> window)
    {
        _workspace = workspace;
        _flow = new(workspace);
        _window = window;
        _config = new(LocalEndpoint.DefaultGamePort, true, LocalEndpoint.DefaultLoginPort, LocalEndpoint.DefaultHttpPort,
            LocalEndpoint.DefaultProxyPort, false, "127.0.0.1", "127.0.0.1", "",
            Path.Combine(workspace.Server, "Config", "Database"), Path.Combine(workspace.Server, "Config", "Logs"));
        if (LocalEndpoint.IsHosted(_workspace.Server)) _session = new(0, 0, 0, 0, "syncing");
        Log("本地目录  " + RootPath);
        try { Reload(); }
        catch (Exception ex) { Report(ex); }
        ResetEditor();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? CanExecuteChanged;
    public ICommand Action => this;
    public ObservableCollection<Entry> Entries { get; } = [];
    public bool Maximized { get; set; }
    public string SizeLabel => Maximized ? "还原" : "最大化";
    public bool ShowMenu => _page == "menu";
    public bool ShowLogs => _page == "logs";
    public bool ShowSettings => _page is "settings" or "routing";
    public bool ShowHome => !ShowConsole;
    public bool ShowLoginHelp => _page == "loginHelp";
    public bool ShowSheet => ShowLogs || ShowSettings || ShowLoginHelp;
    // Keep the previous title and toast copy in place until their exit animations finish.
    public string SheetTitle { get; private set; } = "启动设置";
    public bool HomeEnabled => _page.Length == 0;
    public bool ShowAbout { get; private set; }
    public string About { get; } = LauncherGuide.About(typeof(LauncherModel).Assembly.GetName().Version!.ToString(3));
    public string RootPath => _workspace.Root;
    public string SavePath => _config.DatabasePath;
    public string ModeLabel => _configError.Length > 0 ? "待检查配置" : _config.Progressive ? "渐进解锁" : "默认全解锁";
    public string Notice { get; private set; } = "";
    public string NoticeText { get; private set; } = "";
    public bool HasNotice => Notice.Length != 0 && !ShowMenu;
    public Thickness NoticeMargin => ShowConsole ? new(0, 0, 0, 152) : ShowSheet ? new(12, 0, 433, 28) : new(0, 0, 0, 161);
    public string PreferredPort
    {
        get => _preferred;
        set { if (_preferred == value) return; _preferred = value; Edited(); }
    }
    public bool AutoPort
    {
        get => _auto;
        set { if (_auto == value) return; _auto = value; Edited(); }
    }
    public string SettingsMessage { get; private set; } = "";
    public string PortHelp => Online ? "下次启动服务端时生效" : "1024–65535，下次启动生效";
    public string AutoHelp => "登录、HTTP 和代理始终自动避让。";
    public bool CanSetLoopback => _config.Proxy != 0;
    public bool LoginLoopback
    {
        get => _loginLoopback && CanSetLoopback;
        set { if (!CanSetLoopback || _loginLoopback == value) return; _loginLoopback = value; Edited(); }
    }
    public string LoopbackHelp => !CanSetLoopback ? "配置中已关闭本机代理，回环不可用。" :
        !LoginLoopback ? "下次启动游戏时使用原有网络设置。" :
        Online && ActiveProxy == 0 ? "本次服务未启用代理，请重启服务端。" :
        "游戏通过本机代理登录，系统设置保持不变。";
    public string ConfigureLabel => _testing ? "检测中…" :
        Online ? LoginLoopback && ActiveProxy > 0 ? "检测回环" : "刷新状态" : "检测端口";
    public bool Online => _session?.Ready == true;
    private bool Syncing => _session?.Phase == "syncing";
    private bool ReadOnlySession => _session?.DisplayOnly == true;
    public bool ShowReopen => _session is { ObservedAdmin: true, Phase: not "stopping" } && !LocalEndpoint.IsAdministrator;
    public string LaunchAction => ShowReopen ? "reopenAdmin" : "start";
    public string PowerAction => ShowReopen ? "reopenAdmin" : "consolePower";
    private string AccessHint => Syncing ? "检测到本目录的服务，正在核实状态。请稍候，或用启动服务时的权限重开。" :
        _session?.Phase == "stopping" ? "服务端正在保存并退出，请稍候。" :
        _session?.ObservedAdmin == true ? "服务以管理员权限运行。管理服务或发送指令请以管理员身份重开启动器。" :
        "服务以普通权限运行。请关闭此窗口，以普通权限重新打开启动器。";
    private string AccessLabel => Syncing ? "同步中…" : ShowReopen ? "以管理员重开" : "请用普通权限";
    private bool Waiting => !Online && (_busy || _session != null);
    private bool Requested => _launchUntil != 0 && !_playing;
    public bool Playing => !ReadOnlySession && _playing && !_busy && _session?.Phase != "stopping";
    public bool ShowPlay => !ReadOnlySession && !_busy && !_playing && !Requested && _session?.Phase != "stopping";
    public string StartLabel => _session?.Phase == "stopping" ? "保存中…" : ReadOnlySession ? AccessLabel :
        _busy ? Online ? "正在进入…" : "启动中…" : _playing ? "游戏运行中" : Requested ? "正在进入…" : "启动游戏";
    public string StartHint => ShowReopen ? "以管理员身份重开启动器，继续管理当前服务。" :
        ReadOnlySession ? AccessHint : Playing ? "退出游戏后可再次启动" : !ShowPlay ? StartLabel :
        Online ? "使用已就绪的本地服务进入游戏" : "自动启动本地服务端和游戏";
    public string ServerState => Syncing ? "同步中" : Online ? "运行中" : _session?.Phase == "stopping" ? "关闭中" : Waiting ? "加载中" : "未启动";
    public string ServerColor => Online ? Green : Waiting ? Blue : Gray;
    public string Address => Syncing ? "正在核实服务状态" : _configError.Length > 0 && !Online ? "检查配置文件" : $"127.0.0.1 : {ActiveGame}";
    public string AddressHint => ReadOnlySession ? AccessHint : Online ? "查看本次实际端口" : _config.Auto ? "启动时自动避让占用或受限的端口" : "游戏端口已固定";
    public string ServerHint => $"本地服务  {ServerState}  {Address}";
    private bool Conflict => _probe?.Any(result => result is not ("可用" or "已关闭")) == true;
    public bool RouteReady => _configError.Length == 0 && !Conflict;
    public string RouteState => Syncing ? "同步中" : ReadOnlySession ? "只读同步" : _configError.Length > 0 ? "需检查" : Online ? "已同步" :
        Waiting ? "同步中" : Conflict ? "有冲突" : _probe != null ? "可用" : _config.Auto ? "自动" : "固定";
    public string RouteColor => ReadOnlySession && !Syncing ? Sand : Online ? Green : !RouteReady ? Sand : Blue;
    public string RouteCaption => Syncing ? "等候实际端口" : Online ? $"登录端口  {ActiveLogin}" : _configError.Length > 0 ? "点击查看配置" :
        Conflict ? "点击查看检测结果" : _config.LoginLoopback && _config.Proxy > 0 ? "VPN / TUN 回环已开启" : "双端自动同步端口";
    public string RouteHint => $"本地连接  {RouteState}  {RouteCaption}";
    private bool Allocated => _session is { GamePort: > 0 };
    private int ActiveGame => Allocated ? _session!.GamePort : _config.Game;
    private int ActiveLogin => Allocated ? _session!.HttpsPort : _config.Login;
    private int ActiveHttp => Allocated ? _session!.HttpPort : _config.Http;
    private int ActiveProxy => Allocated ? _session!.ProxyPort : _config.Proxy;
    public string GameDetail => Detail("游戏", !Allocated && _probe != null ? _testedGame : ActiveGame, 0);
    public string LoginDetail => Detail("登录", ActiveLogin, 1);
    public string HttpDetail => Detail("HTTP", ActiveHttp, 2);
    public string ProxyDetail => Detail("代理", ActiveProxy, 3);
    private string Detail(string name, int port, int index) =>
        Syncing ? $"{name}  同步中" : port == 0 ? $"{name}  已关闭" : $"{name}  {port}" + (_probe == null ? "" : "  " + _probe[index]);

    public void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Edited()
    {
        _probe = null;
        SettingsMessage = "";
        Refresh();
    }

    private void Reload()
    {
        try { _config = _workspace.Read(); _configError = ""; }
        catch (Exception ex) { _configError = ex.Message; throw; }
    }

    private void ResetEditor()
    {
        _preferred = _config.Game.ToString(CultureInfo.InvariantCulture);
        _auto = _config.Auto;
        _loginLoopback = _config.LoginLoopback;
        SettingsMessage = _configError;
        ShowAbout = false;
    }

    private int EditedPort()
    {
        if (!int.TryParse(_preferred, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || !LocalEndpoint.ValidGamePort(port, _config.Http, _config.Proxy) || port == _config.Login)
            throw new ArgumentException("请输入 1024–65535 之间的端口，避开登录、代理和 HTTP 端口。");
        return port;
    }

    private void Log(string text, string tint = Blue)
    {
        Entries.Insert(0, new(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture), tint, text));
        if (Entries.Count > 160) Entries.RemoveAt(Entries.Count - 1);
    }

    private void Notify(string text, string tint = Green)
    {
        Log(text, tint);
        NoticeText = Notice = text;
        _noticeUntil = Environment.TickCount64 + (tint == Red ? 9000 : 5200);
    }

    private void Report(Exception error)
    {
        var message = error switch
        {
            System.Text.Json.JsonException => "Config.json 格式有误，请检查配置文件。",
            UnauthorizedAccessException => "当前账户无法访问该文件，请检查目录权限。",
            _ => error.GetBaseException().Message
        };
        if (ShowSettings) { SettingsMessage = message; Log(message, Red); }
        else if (ShowConsole) { AppendOutput(message); Log(message, Red); }
        else Notify(message, Red);
    }

    public void Dispose() { _close.Cancel(); _close.Dispose(); }
}
