using System.Windows;
using MikuSB.Configuration;
using MikuSB.LocalLauncher.Design;
using MikuSB.LocalLauncher.Services;

namespace MikuSB.LocalLauncher;

internal sealed partial class LauncherModel
{
    private static readonly Dictionary<string, (string Id, string Label)[]> Methods = new()
    {
        ["help"] = [("", "全部"), ("account", "账号"), ("girl", "角色"), ("giveall", "发放物品"), ("reward", "本地领奖"), ("solo", "单机玩法"), ("debug", "调试"), ("game", "启动游戏")],
        ["account"] = [("list", "列出账号"), ("create", "创建账号"), ("delete", "删除账号")],
        ["girl"] = [("level", "等级"), ("neuronic", "神经元"), ("break", "天启"), ("add", "添加")],
        ["giveall"] = [("weapon", "武器"), ("card", "后勤"), ("weaponskin", "武器外观"), ("profile", "个人资料"),
            ("skinpart", "时装部件"), ("call", "通讯道具"), ("weaponpart", "武器配件"), ("skin", "时装"), ("furniture", "家具")],
        ["reward"] = RewardTools.Choices,
        ["solo"] = SoloTools.Choices,
        ["debug"] = DebugTools.Choices,
        ["game"] = [("", "启动客户端")]
    };
    private string _category = "", _method = "", _generated = "", _formError = "";
    private bool _all;
    private uint _rewardId = 1;
    private LocalPlayer? _target;
    private LocalSoloChoice? _solo;
    private LocalCharacter? _role;
    private CatalogItem? _item;
    private string _roleName = "";

    public bool FormOpen => _category.Length != 0;
    public bool ShowCategories => !FormOpen;
    public bool CanEditForm => !ReadOnlySession && !_sending && !Confirming;
    public string InputPrompt => FormOpen ? "选好参数后，在这里预览指令" : "输入指令，例如 /help";
    public string FormTitle => _category switch
    {
        "help" => "指令帮助", "account" => "账号管理", "girl" => "角色管理",
        "giveall" => "发放物品", "reward" => "本地领奖", "solo" => "单机玩法", "debug" => "调试输出", "game" => "启动游戏", _ => ""
    };
    public int FormColumns => _category switch { "girl" => 4, "game" => 1, _ => 3 };
    public FormChoice[] FormActions { get; private set; } = [];
    public FormChoice[] FormScopes { get; private set; } = [];
    public CommandField[] FormFields { get; private set; } = [];
    private string MethodLabel => Methods[_category].First(m => m.Id == _method).Label;
    public string FormHelp => _category switch
    {
        "account" => _method switch
        {
            "create" => "新 UID 留空时自动分配。账号名和 UID 都应唯一。",
            "delete" => "只能选择离线账号。删除会移除这个账号及其全部本地存档，执行前需要再次确认。",
            _ => "列出本地账号和对应的 UID。"
        },
        "girl" => _method switch
        {
            "add" => "从本地角色库选择未拥有的角色。等级 1–80，初始星级 1–9。",
            "neuronic" => "神经元等级为 0–6。选择「全部」会修改该玩家所有已拥有的角色。",
            "break" => "天启 / 武格等级为 0–45。选择「全部」会修改该玩家所有已拥有的角色。",
            _ => "选择在线玩家和已拥有的角色。等级范围为 1–80。"
        },
        "giveall" when _all => $"将向所选玩家发放全部{MethodLabel}。执行前需要再次确认。",
        "giveall" when _method == "card" => "按姓名、小队或分工搜索。等级上限自动调整。",
        "giveall" => "从本地资源中搜索并选择要发放的物品。相同名称可通过右侧编号区分。",
        "reward" => RewardTools.Hint(_method),
        "solo" => _solo?.Detail ?? SoloTools.Hint(_method),
        "debug" when _method == "stats" => DebugTools.SummaryHelp,
        "debug" => _method=="file" ? "切换个人调试文件输出，再执行一次可还原。" : "调整本次服务的调试输出，不改动配置文件。",
        "help" => "选择一个指令分类，点击「执行」查看服务端提供的用法、别名和权限。",
        "game" => "使用本次连接和登录回环设置启动游戏。没有额外启动参数时留空即可。",
        _ => ""
    };

    private void OpenForm(string category)
    {
        ClosePicker();
        _category = category;
        _rewardId = 1;
        _target = null;
        _method = FormOpen ? Methods[category][0].Id : "";
        _all = false;
        IsRuntimeLog = false;
        RebuildForm();
        _window(FormOpen ? "form" : "input");
    }

    private void RebuildForm()
    {
        _item = null;
        _solo = null;
        _role = null;
        _roleName = "";
        _generated = _formError = "";
        if (!FormOpen)
        {
            FormFields = [];
            FormActions = FormScopes = [];
            return;
        }

        FormActions = _category == "solo" ? SoloTools.Buttons(_method) : Methods[_category].Select(m => new FormChoice(m.Label, "method:" + m.Id, m.Id == _method)).ToArray();
        FormScopes = _category == "reward" ? RewardTools.Options(_method, _rewardId) : _category is "girl" or "giveall"
            ? [new("指定单个", "scope:one", !_all), new("全部", "scope:all", _all)] : [];
        var fields = new List<CommandField>();
        void Add(string id, string label, string value = "", int min = 0, int max = 0, bool pick = false) =>
            fields.Add(new(id, label, value, FormEdited, min, max, pick));

        switch (_category)
        {
            case "account" when _method == "create":
                Add("name", "账号 / 邮箱");
                Add("uid", "新 UID");
                break;
            case "account" when _method == "delete":
                Add("account", "离线账号", pick: true);
                break;
            case "game": Add("args", "额外参数"); break;
            case "reward":
            case "solo":
                Add("player", "在线玩家", TargetDisplay, pick: true);
                if (_category == "solo") Add("solo", "选择项目", "查看当前进度", pick: true);
                break;
            case "girl":
            case "giveall":
                Add("player", "在线玩家", TargetDisplay, pick: true);
                if (!_all)
                {
                    if (_category == "girl" && _method != "add") Add("owned", "已拥有角色", pick: true);
                    else Add("item", _category == "girl" ? "新增角色" : MethodLabel, pick: true);
                }
                switch (_method)
                {
                    case "add": Add("star", "初始星级", "1", 1, 9); goto case "level";
                    case "level": Add("level", "目标等级", "1", 1, 80); break;
                    case "neuronic": Add("level", "神经元等级", "1", 0, 6); break;
                    case "break": Add("level", "天启等级", "1", 0, 45); break;
                    case "weapon": Add("level", "武器等级", "1", 1, 90); break;
                    case "card": Add("level", "后勤等级", "1", 1, 16); break;
                }
                break;
        }
        FormFields = fields.ToArray();
        ComposeForm();
    }

    private string TargetDisplay => _target == null ? "" : $"{_target.Account}   ·   {_target.Uid}";
    private CommandField? Field(string id) => FormFields.FirstOrDefault(f => f.Id == id);
    private string FieldText(string id) => Field(id)?.Value.Trim() ?? "";

    private void FormEdited()
    {
        ComposeForm();
        InputChanged();
    }

    private void ComposeForm()
    {
        _generated = "";
        _formError = FormFields.Select(f => f.Error).FirstOrDefault(e => e.Length != 0) ?? "";
        if (_formError.Length != 0 || !FormOpen) return;
        var prefix = ("/" + _category + " " + _method).TrimEnd();
        switch (_category)
        {
            case "account" when _method == "create":
                var name = FieldText("name");
                var uid = FieldText("uid");
                if (name.Length == 0 || name[0] == '@' || name.Any(char.IsWhiteSpace))
                {
                    _formError = "请输入不带空格的账号或邮箱。"; return;
                }
                if (uid.Length != 0 && (!int.TryParse(uid, out var number) || number <= 0))
                {
                    _formError = "新 UID 应为正整数，留空可自动分配。"; return;
                }
                _generated = $"{prefix} {name} {(uid.Length == 0 ? "auto" : uid)}";
                break;
            case "account" when _method == "delete":
                if (_target == null) { _formError = "请选择要删除的离线账号。"; return; }
                _generated = $"{prefix} {_target.Uid}";
                break;
            case "girl":
            case "giveall":
                if (_target == null) { _formError = "请先选择在线玩家。"; return; }
                var level = FieldText("level");
                if (_category == "girl" && _method != "add")
                {
                    if (!_all && _role == null) { _formError = "请选择玩家已拥有的角色。"; return; }
                    _generated = $"{prefix} {(_all ? "-1" : _role!.Guid.ToString())} {level}";
                }
                else
                {
                    if (!_all && _item == null) { _formError = "请选择" + (_category == "girl" ? "要添加的角色" : MethodLabel) + "。"; return; }
                    _generated = _all ? prefix + " -1" : $"{prefix} {_item!.Detail} -p{_item.Particular}";
                    _generated += _method switch
                    {
                        "add" => $" -l{level} -s{FieldText("star")}",
                        "weapon" => $" -l{level}",
                        "card" => (_all ? "" : $" -t{_item!.Level}") + $" -l{level}",
                        "weaponskin" => "",
                        _ => _all ? "" : $" -g{_item!.Genre} -l{_item.Level}"
                    };
                }
                _generated += $" @{_target.Uid}";
                break;
            case "game": _generated = (prefix + " " + FieldText("args")).TrimEnd(); break;
            case "solo":
                if (_target is not { Online: true }) { _formError = "请先选择在线玩家。"; return; }
                if (_solo == null) { _formError = "点击「查看当前进度」选择项目。"; return; }
                _generated = $"{prefix} {_solo.Id} {_solo.Key} @{_target.Uid}";
                break;
            case "reward":
                if (_target is not { Online: true }) { _formError = "请先选择在线玩家。"; return; }
                _generated = prefix + (_method == "status" ? "" : $" {_rewardId}") + $" @{_target.Uid}";
                break;
            default: _generated = prefix; break;
        }
    }

    private async Task FormActionAsync(string action)
    {
        var pair = action.Split(':', 2);
        if (pair.Length != 2) return;
        var key = pair[1];
        switch (pair[0])
        {
            case "preset" when Methods.ContainsKey(key):
                OpenForm(key);
                break;
            case "method" when FormOpen && Methods[_category].Any(m => m.Id == key):
                if (key == _method) return;
                ClosePicker();
                if (_category == "account") _target = null;
                _method = key;
                _rewardId = 1;
                _all = false;
                RebuildForm();
                break;
            case "reward" when _category == "reward" && FormScopes.Any(choice => choice.Key == action) &&
                uint.TryParse(key, out var reward):
                if (_rewardId == reward) return;
                _rewardId = reward;
                RebuildForm();
                break;
            case "scope":
                if (_all == (key == "all")) return;
                ClosePicker();
                _all = key == "all";
                RebuildForm();
                break;
            case "plus": case "minus": case "max": Field(key)?.Step(pair[0]); break;
            case "pick": await OpenPickerAsync(key); break;
            case "choose": SelectOption(action); break;
        }
    }
}
