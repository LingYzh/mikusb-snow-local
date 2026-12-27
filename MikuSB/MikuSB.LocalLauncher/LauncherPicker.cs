using MikuSB.Configuration;
using MikuSB.LocalLauncher.Design;
using MikuSB.LocalLauncher.Services;

namespace MikuSB.LocalLauncher;

internal sealed partial class LauncherModel
{
    private sealed record Option(PickerItem Row, object Value, string Extra);
    private CommandCatalog? _catalog;
    private int _pickerVersion;
    private string _picker = "", _search = "", _pickerStatus = "";
    private List<Option> _options = [];
    public bool Choosing => _picker != "";
    public string PickerTitle => _picker switch
    {
        "owned" => "选择已有角色", "player" => "选择在线玩家", "account" => "选择离线账号",
        "solo" when FormOpen => MethodLabel,
        "item" when FormOpen => "选择" + (_category == "girl" ? "新增角色" : MethodLabel), _ => ""
    };
    public string PickerPrompt => _picker is "account" or "player" ? "搜索账号、昵称或 @UID" :
        _picker == "solo" ? "搜索项目、奖励或条件" :
        _picker == "owned" ? "搜索角色名或 #GUID" :
        _method == "card" ? "搜索后勤、所属小队或编号" : "搜索名称或编号";
    public string PickerMessage => _pickerStatus.Length > 0 ? _pickerStatus : FilteredOptions.Length == 0 ? "没有匹配项，请尝试其他名称或编号。" : "";
    public string PickerCount => FilteredOptions.Length > 6 ? $"{FilteredOptions.Length} 项  ·  可滚动" : $"{FilteredOptions.Length} 项";
    public PickerItem[] FilteredOptions { get; private set; } = [];
    public string SearchText
    {
        get => _search;
        set
        {
            if (_search == value) return;
            _search = value;
            FilterOptions();
            Changed(nameof(FilteredOptions), nameof(PickerMessage), nameof(PickerCount));
            _window("filter");
        }
    }

    private void FilterOptions()
    {
        var query = new PickerSearch(_search);
        FilteredOptions = _options.Where(option => query.Matches(option.Row, option.Extra))
            .Select(option => option.Row).ToArray();
    }

    private void ClosePicker()
    {
        ++_pickerVersion;
        _picker = _search = _pickerStatus = "";
        _options = [];
        FilteredOptions = [];
    }

    private async Task OpenPickerAsync(string key)
    {
        if (Field(key)?.IsPick != true) return;
        ClosePicker();
        // Opening either picker retires the old quote even if the new request fails or is canceled.
        if (_category == "solo" && _solo != null) RebuildForm();
        var version = _pickerVersion;
        _picker = key;
        _pickerStatus = "正在读取…";
        Refresh();
        _window("picker");
        var options = new List<Option>();
        void Add(object value, string title, string detail, string badge = "", string extra = "",
            string identity = "", string template = "") =>
            options.Add(new(new(title, detail, $"choose:{version}:{options.Count}", badge, identity, template, key == "solo"), value, extra));

        var session = _session;
        async Task<LocalReply> Query(string kind, int uid = 0)
        {
            if (session?.DisplayOnly == true) throw new InvalidOperationException(AccessHint);
            if (session?.Ready != true) throw new InvalidOperationException("请先启动服务端。");
            var answer = await LocalControl.SendAsync(_workspace.Server, new(session.SessionId, kind, kind == "solo" ? _method : "", uid), _close.Token);
            if (!answer.Ok) throw new InvalidOperationException(answer.Text);
            return answer;
        }

        try
        {
            string empty;
            if (key is "account" or "player")
            {
                var accounts = await Query(key == "player" ? "players" : "accounts");
                if (version != _pickerVersion || _close.IsCancellationRequested) return;
                if (_category == "solo" && _target is { } current &&
                    accounts.Players?.Any(p => p.Online && p.Uid == current.Uid) != true)
                {
                    _target = null;
                    RebuildForm();
                }
                foreach (var player in accounts.Players ?? [])
                {
                    if ((key == "player") != player.Online) continue;
                    var display = player.DisplayName.Length == 0 || player.DisplayName == player.Account
                        ? player.Account : player.DisplayName + "  ·  " + player.Account;
                    Add(player, display, "UID  " + player.Uid, player.Online ? "在线   " : "", player.Account, $"@{player.Uid}");
                }
                empty = key == "player" ? "暂无在线玩家。请先进入游戏，再重新选择。" : "没有可删除的离线账号。";
            }
            else if (key == "solo")
            {
                if (_target is not { Online: true }) throw new InvalidOperationException("请先在右侧选择在线玩家。");
                var answer = await Query("solo", _target.Uid);
                if (version != _pickerVersion || _close.IsCancellationRequested) return;
                if (!string.IsNullOrWhiteSpace(answer.Text))
                    AppendOutput($"单机玩法  ·  {MethodLabel}  ·  @{_target.Uid}\n{answer.Text}");
                foreach (var entry in answer.Choices ?? [])
                    Add(entry, entry.Label, entry.Detail);
                empty = answer.Text.Length > 0 ? answer.Text : "当前没有可操作的项目。";
            }
            else
            {
                var role = _category == "girl";
                var method = _method;
                var target = _target;
                LocalCharacter[] owned = [];
                if (role)
                {
                    if (target == null) throw new InvalidOperationException("请先在右侧选择在线玩家。");
                    owned = (await Query("characters", target.Uid)).Characters ?? [];
                    if (version != _pickerVersion) return;
                }
                var catalog = _catalog ??= new(_workspace.ResourcePath);
                var items = await Task.Run(() => catalog.Get(role ? "girl" : method), _close.Token);
                if (key == "owned")
                {
                    var lookup = items.ToDictionary(t => t.TemplateId);
                    foreach (var value in owned.OrderByDescending(c => c.Level).ThenBy(c => c.Guid))
                    {
                        var entry = lookup.GetValueOrDefault(value.TemplateId);
                        Add(value, entry?.Name ?? "未命名角色", $"Lv. {value.Level}     GUID  {value.Guid}",
                            extra: $"{entry?.Code} {entry?.Reference} {value.TemplateId} {entry?.Icon}",
                            identity: $"#{value.Guid}", template: entry?.Code ?? "");
                    }
                    empty = "该玩家没有可选择的角色。";
                }
                else
                {
                    var alreadyOwned = owned.Select(c => c.TemplateId).ToHashSet();
                    foreach (var item in items)
                    {
                        if (role && alreadyOwned.Contains(item.TemplateId)) continue;
                        Add(item, item.Name, $"{item.Kind}  {item.Code}".TrimStart(),
                            extra: $"{item.Reference} {item.TemplateId} {item.Icon}", template: item.Code);
                    }
                    empty = role ? "该玩家已拥有本地角色库中的全部角色。" : "本地资源中没有这个类别的物品。";
                }
            }
            if (version != _pickerVersion || _close.IsCancellationRequested) return;
            _options = options;
            _pickerStatus = options.Count == 0 ? empty : "";
            FilterOptions();
        }
        catch (Exception ex)
        {
            if (version != _pickerVersion || _close.IsCancellationRequested) return;
            _pickerStatus = ex.GetBaseException().Message;
        }
    }

    private void SelectOption(string key)
    {
        if (!Choosing || !FilteredOptions.Any(o => o.Key == key)) return;
        var option = _options.First(o => o.Row.Key == key);
        switch (option.Value)
        {
            case LocalPlayer player:
                if (player.Uid != _target?.Uid)
                {
                    _target = player;
                    RebuildForm();
                }
                Field(_picker)!.Value = TargetDisplay;
                break;
            case LocalSoloChoice entry:
                _solo = entry;
                Field(_picker)!.Value = entry.Label;
                break;
            case LocalCharacter character:
                _role = character;
                _roleName = option.Row.Title;
                Field(_picker)!.Value = $"{_roleName}   ·   #{character.Guid}";
                if (_method == "level" && Field("level") is { } input) input.Value = Math.Clamp(character.Level, 1, 80).ToString();
                break;
            case CatalogItem item:
                _item = item;
                Field(_picker)!.Value = $"{item.Name}   ·   {item.Code}";
                if (_method == "card") Field("level")?.SetLimit(item.MaxLevel);
                break;
        }
        ClosePicker();
        ComposeForm();
        _window("form");
    }
}
