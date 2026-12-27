using System.Windows;
using MikuSB.Configuration;
using MikuSB.LocalLauncher.Services;

namespace MikuSB.LocalLauncher;

internal sealed partial class LauncherModel
{
    private sealed record Pending(Guid Session, string Command, bool Stop);
    private readonly List<string> _history = [];
    private ServerLog _serverLog = new();
    private string _runtime = "", _transcript = "", _manual = "", _draft = "";
    private int _historyIndex;
    private bool _sending, _readingLog, _cleared;
    private Pending? _pending;

    public bool ShowConsole => _page == "console";
    public bool IsRuntimeLog { get; private set; }
    public bool Confirming => _pending != null;
    public bool ShowCommandInput => !Confirming;
    public string ConfirmLabel => _pending?.Stop == true ? "确认停止" :
        LocalControl.IsPassPurchase(_pending?.Command ?? "") ? "确认购买" :
        LocalControl.Words(_pending?.Command ?? "") is ["account", "delete", ..] ? "确认删除" : "确认执行";
    public string ConfirmMessage
    {
        get
        {
            if (_pending == null) return "";
            if (_pending.Stop) return "保存进度并停止本地服务？";
            if (LocalControl.IsPassPurchase(_pending.Command) && _solo != null && _target != null)
                return $"玩家 {_target.Uid} 确认{_solo.Label}？";
            var words = LocalControl.Words(_pending.Command);
            if (words is ["account", "delete", var name, ..])
                return $"删除账号 {(FormOpen ? TargetDisplay : name)} 及其全部存档？";
            return FormOpen ? $"对 {TargetDisplay} 执行「{MethodLabel}」，范围为全部？" : "确认整批执行 " + _pending.Command + "？";
        }
    }
    public string SendLabel => _sending ? "处理中" : FormOpen ? "执行" : "发送";
    public bool CommandReadOnly => ReadOnlySession || FormOpen;
    public string PowerLabel => _session?.Phase == "stopping" ? "正在停止…" :
        ReadOnlySession ? AccessLabel : Online ? "保存并停止" : Waiting ? "启动中…" : "启动服务端";
    public string PowerHint => ReadOnlySession ? StartHint : _playing || Requested ? "先退出游戏再停止服务" :
        Online ? "保存存档并停止本次服务。关闭启动器会保留服务。" : "仅启动服务端，不打开游戏。";
    public string ConsoleHint => ReadOnlySession ? AccessHint : Confirming ? "按 Esc 取消" :
        _sending ? "等待服务端返回，请勿重复操作。" :
        !Online ? Waiting ? "正在等待服务端就绪…" : "服务就绪后即可发送指令。" :
        Choosing ? "选中一项填入表单，按 Esc 取消。" :
        FormOpen ? _formError.Length > 0 ? _formError : "确认右侧参数后点击「执行」。按 Esc 返回指令分类。" :
        "↑ ↓  浏览历史       Tab  补全指令       Enter  发送";
    public string CommandText
    {
        get => FormOpen ? _generated : _manual;
        set
        {
            if (CommandReadOnly || _manual == value) return;
            _manual = value;
            _historyIndex = _history.Count;
            InputChanged();
        }
    }
    public string ConsoleOutput => IsRuntimeLog ? _runtime : _cleared || _transcript.Length != 0 ? _transcript :
        ReadOnlySession ? AccessHint : Online ? "已连接到 MikuSB。选择右侧指令工具，或输入 /help 查看用法。" :
        Waiting ? "正在启动服务端，等待资源和存档加载完成…" :
        "服务尚未启动。\n\n点击右上角「启动服务端」，就绪后即可发送指令。\n也可以先选择右侧的指令工具，或在下方输入指令。";

    private void Changed(params string[] properties)
    {
        foreach (var name in properties) PropertyChanged?.Invoke(this, new(name));
    }

    private void InputChanged()
    {
        Changed(nameof(CommandText), nameof(ConsoleHint));
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    private void AppendOutput(string message, bool reveal = true)
    {
        if (reveal) IsRuntimeLog = false;
        _cleared = false;
        _transcript += (_transcript.Length == 0 ? "" : "\n\n") + message.TrimEnd();
        if (_transcript.Length > 64000)
        {
            var start = _transcript.Length - 62000;
            var next = _transcript.IndexOf('\n', start);
            _transcript = "… 已省略较早的输出\n" + _transcript[(next < 0 ? start : next + 1)..];
        }
        Changed(nameof(ConsoleOutput), nameof(IsRuntimeLog));
        if (ShowConsole && !IsRuntimeLog) _window("tail");
    }

    private async Task ReadLogAsync()
    {
        if (_readingLog || !ShowConsole || !IsRuntimeLog || _close.IsCancellationRequested) return;
        var reader = _serverLog;
        var path = _config.LogPath;
        _readingLog = true;
        try
        {
            var text = await Task.Run(() => reader.Read(path), _close.Token);
            if (reader != _serverLog || _close.IsCancellationRequested || _runtime == text) return;
            _runtime = text;
            if (IsRuntimeLog) Changed(nameof(ConsoleOutput));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _runtime = "运行日志暂时无法读取。" + ex.Message;
            Changed(nameof(ConsoleOutput));
        }
        finally { _readingLog = false; }
    }

    private void ResetSessionTools(LocalEndpoint? current, LocalEndpoint? previous)
    {
        if (previous?.SessionId == current?.SessionId) return;
        _pending = null;
        _serverLog = new();
        _runtime = "";
        _catalog = null;
        ClosePicker();
        if (_target != null)
        {
            _target = null;
            RebuildForm();
        }
    }

    private void BeginConfirmation(bool stop)
    {
        if (_session is not { Ready: true, DisplayOnly: false } current) return;
        _pending = new(current.SessionId, stop ? "" : CommandText.Trim(), stop);
        _window("confirm");
    }

    private async Task SendCommandAsync(Pending? confirmed = null)
    {
        if (_session is not { Ready: true, DisplayOnly: false } session) return;
        var text = confirmed?.Command ?? CommandText.Trim();
        if (LocalControl.IsPassPurchase(text) && (_category != "solo" || _solo == null || text != _generated))
        {
            AppendOutput("请在「单机玩法 → 通行证」里查看当前费用和余额后再购买。");
            return;
        }
        if (confirmed == null && LocalControl.NeedsConfirmation(text)) { BeginConfirmation(false); return; }
        _pending = null;
        _sending = true;
        Refresh();
        try
        {
            if (confirmed != null)
            {
                var actual = await LocalEndpoint.ReadAsync(_workspace.Server, _close.Token);
                if (actual?.Ready != true || session.SessionId != confirmed.Session || actual.SessionId != confirmed.Session)
                    throw new InvalidOperationException("服务会话已经变化，本次操作已取消。");
            }
            if (confirmed?.Stop == true)
            {
                if (Requested || Workspace.IsGameRunning(_config.GamePath))
                    throw new InvalidOperationException("请先退出游戏。");
                var reply = await LocalControl.SendAsync(_workspace.Server, new(session.SessionId, "shutdown", Confirmed: true), _close.Token);
                if (!reply.Ok) throw new InvalidOperationException(reply.Text);
                Log(reply.Text, Green);
                AppendOutput(reply.Text);
                if (_session?.SessionId == session.SessionId) Publish(session with { Phase = "stopping" });
                for (var i = 0; i < 80 && LocalEndpoint.IsHosted(_workspace.Server); ++i)
                    await Task.Delay(125, _close.Token);
                if (!LocalEndpoint.IsHosted(_workspace.Server))
                {
                    Publish(null);
                    AppendOutput("本地服务已停止。");
                }
                else AppendOutput("已收到保存确认，正在等待服务退出。");
                return;
            }

            if (text.Length is 0 or > LocalControl.CommandLimit || text.Any(char.IsControl))
                throw new ArgumentException("请使用不超过 1024 字的单行指令。");
            var launch = LocalControl.Words(text) is ["game", ..];
            if (launch)
            {
                Reload();
                _workspace.CheckClient(_config);
                if (Requested) throw new InvalidOperationException("游戏正在启动，请稍候。");
            }
            if (_category != "solo" && _history.LastOrDefault() != text) _history.Add(text);
            if (_history.Count > 48) _history.RemoveAt(0);
            _historyIndex = _history.Count;
            _draft = "";
            if (!FormOpen) CommandText = "";
            AppendOutput("> " + text);
            string response;
            if (launch)
            {
                response = await _workspace.StartGameAsync(session, string.Join(' ', LocalControl.Words(text).Skip(1)), _close.Token);
                _launchUntil = Environment.TickCount64 + 9000;
                Log(response, Green);
            }
            else
            {
                var reply = await LocalControl.SendAsync(_workspace.Server, new(session.SessionId, "command", text,
                    Confirmed: confirmed != null), _close.Token);
                response = reply.Text;
                if (!reply.Ok) Log(reply.Text, Sand);
            }
            AppendOutput(response);
            if (FormOpen && (_method == "delete" || _method == "add" || _all))
            {
                if (_method == "delete") _target = null;
                _all = false;
                RebuildForm();
            }
        }
        finally
        {
            _sending = false;
            // A timeout does not tell us whether a charge committed. Ask for a fresh offer on every retry.
            if (_category == "solo" && _solo != null && confirmed?.Stop != true) RebuildForm();
            if (ShowConsole && !_close.IsCancellationRequested) _window(FormOpen ? "form" : "input");
        }
    }

    public bool Recall(int delta)
    {
        if (CommandReadOnly || _history.Count == 0 || Confirming) return false;
        if (_historyIndex == _history.Count) _draft = _manual;
        _historyIndex = Math.Clamp(_historyIndex + delta, 0, _history.Count);
        _manual = _historyIndex == _history.Count ? _draft : _history[_historyIndex];
        InputChanged();
        _window("input");
        return true;
    }

    public bool Complete()
    {
        if (CommandReadOnly || _manual.Length == 0 || Confirming) return false;
        var text = LocalControl.Normalize(_manual);
        var space = text.IndexOf(' ');
        var command = space < 0 ? text : text[..space];
        IEnumerable<string> keys = Methods.Keys;
        var prefix = "";
        if (space >= 0)
        {
            if (!Methods.TryGetValue(command, out var methods)) return false;
            keys = methods.Select(m => m.Id).Where(id => id.Length != 0);
            prefix = command + " ";
        }
        var choices = keys.Where(k => k.StartsWith(text[prefix.Length..], StringComparison.OrdinalIgnoreCase)).ToArray();
        if (choices.Length != 1) return false;
        CommandText = "/" + prefix + choices[0] + " ";
        _window("input");
        return true;
    }

    private async Task ConsoleActionAsync(string action)
    {
        switch (action)
        {
            case "consolePower":
                if (Online) BeginConfirmation(true);
                else await RunAsync("server");
                break;
            case "cancel":
                _pending = null;
                _window(FormOpen ? "form" : "input");
                break;
            case "send": await SendCommandAsync(); break;
            case "confirm" when _pending != null: await SendCommandAsync(_pending); break;
            case "categories": OpenForm(""); break;
            case "pickerBack": ClosePicker(); _window("form"); break;
            case "transcript": IsRuntimeLog = false; _window("tail"); break;
            case "runtime":
                IsRuntimeLog = true;
                Refresh();
                await ReadLogAsync();
                _window("tail");
                break;
            case "consoleClear":
                if (IsRuntimeLog) { _serverLog.Clear(); _runtime = ""; }
                else { _transcript = ""; _cleared = true; }
                break;
            case "consoleCopy":
                Clipboard.SetText(ConsoleOutput);
                Notify("控制台内容已复制。");
                break;
            default: await FormActionAsync(action); break;
        }
    }
}
