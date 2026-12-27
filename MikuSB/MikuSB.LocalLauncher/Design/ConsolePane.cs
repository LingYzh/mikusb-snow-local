using System.Windows.Controls;

namespace MikuSB.LocalLauncher.Design;

public partial class ConsolePane : UserControl
{
    public ConsolePane() => InitializeComponent();
}

public partial class CommandForm : UserControl
{
    public CommandForm() => InitializeComponent();
}

public partial class OptionPicker : UserControl
{
    public OptionPicker() => InitializeComponent();
}

public sealed record FormChoice(string Label, string Key, bool Selected)
{
    public override string ToString() => Label;
}

public sealed record PickerItem(string Title, string Detail, string Key, string Badge = "",
    string Identity = "", string Template = "", bool Expanded = false)
{
    // WPF uses the item text for the accessible name of virtualized rows.
    public override string ToString() => Badge.Length == 0
        ? $"{Title}，{Detail}" : $"{Title}，{Detail}，{Badge.Trim()}";

    public string Tooltip => $"{Title}    {Detail}";
}

public static class RewardTools
{
    public static readonly (string Id, string Label)[] Choices =
        [("status", "查看进度"), ("meal", "体力补给"), ("house", "基地领奖")];

    public static FormChoice[] Options(string method, uint selected) => method switch
    {
        "meal" => Configuration.LocalRewardOptions.Meals.Select(x =>
            new FormChoice(x.Label, "reward:" + x.Id, x.Id == selected)).ToArray(),
        "house" => Configuration.LocalRewardOptions.Areas.Select(x =>
            new FormChoice(x.Label, "reward:" + x.Id, x.Id == selected)).ToArray(),
        _ => []
    };

    public static string Hint(string method) => method switch
    {
        "meal" => "午餐 11:00，晚餐 17:00（北京时间）。\n每天各领一次，23:59 截止。",
        "house" => "选择已完成的基地任务。每项奖励只可领取一次。",
        _ => "查看所选玩家的补给和基地任务进度。查询不会领取奖励。"
    };
}

public static class SoloTools
{
    public static readonly (string Id, string Label)[] Choices =
    [
        ("pass", "通行证"), ("resign", "补签"), ("wish", "星愿"),
        ("board", "棋盘"), ("boss", "世界首领"), ("dark", "暗区"),
        ("records", "战绩里程"), ("survey", "本地问卷"), ("inbox", "反馈箱")
    ];

    public static FormChoice[] Buttons(string method) => Choices.Select(c =>
        new FormChoice(c.Label, "method:" + c.Id, c.Id == method)).ToArray();

    public static string Hint(string method) => method switch
    {
        "pass" => "查看任务、训练和等级奖励。已有高级或特级凭证的玩家可用本地数据金购买等级。",
        "resign" => "签到间隔产生的漏签可免费补签。每期每天一次，按北京时间计算。",
        "wish" => "按已完成的日常进度推进星愿，每天一次。",
        "board" => "查看棋盘任务进度，按完成情况领取奖励。",
        "boss" => "查看本地挑战和个人任务。发起挑战后请在游戏内确认。",
        "dark" => "在暗区首张地图兑换积分，每 30 分解锁一档本地奖励，共十档。",
        "records" => "查看个人战绩、首通里程和本地欢迎礼。仅统计已验证的通关记录。",
        "survey" => "每天可选一项记录单机体验。仅保存到本地，不参与官方问卷或领奖。",
        "inbox" => "按类别查看本地反馈或标记已读。只保存次数，不保存姓名或聊天内容。",
        _ => ""
    };
}

public static class DebugTools
{
    public static (string Id, string Label)[] Choices { get; } =
    [
        ("on", "开启"), ("off", "关闭"), ("simple", "简洁"),
        ("detail", "详细"), ("file", "切换文件输出"), ("stats", "本机诊断")
    ];

    public const string SummaryHelp = "查看运行统计和资源检查结果，不改变调试开关。";
}

public sealed record CommandPreset(string Label, string Name, string Hint)
{
    public override string ToString() => Label;
    public string FillAction => "preset:" + Name;
    public string Example => "/" + Name;

    public static CommandPreset[] All { get; } =
    [
        new("帮助", "help", "查看全部指令和用法"),
        new("账号", "account", "查询、新建或删除本地账号"),
        new("角色", "girl", "添加角色、升级、神经与突破"),
        new("发放物品", "giveall", "按名称选择武器、后勤和外观等"),
        new("本地领奖", "reward", "查看进度，领取体力补给和基地奖励"),
        new("单机玩法", "solo", "按当前进度选择任务、奖励和反馈"),
        new("调试", "debug", "本机诊断、调试开关与文件输出"),
        new("启动游戏", "game", "连接当前服务并启动客户端")
    ];
}
