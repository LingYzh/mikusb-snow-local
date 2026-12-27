using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MikuSB.LocalLauncher.Design;

namespace MikuSB.LocalLauncher.Preview;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var dir = Path.GetFullPath(args.Length > 0 ? args[0] : "docs");
        Directory.CreateDirectory(dir);
        try
        {
            var sample = new PickerItem("示例后勤 · 情报小队", "3/2/2/1", "example", "在线", Template: "3/2/2/1");
            if (sample.ToString() != "示例后勤 · 情报小队，3/2/2/1，在线" ||
                (sample with { Badge = "" }).ToString() != "示例后勤 · 情报小队，3/2/2/1" ||
                new FormChoice("指定单个", "scope:one", true).ToString() != "指定单个" ||
                CommandPreset.All.Any(p => p.ToString() != p.Label))
                throw new Exception("Accessible list labels must exclude command and picker keys.");
            foreach (var input in new[] { "", "情报 后勤", "示例 3-2-2-1", "3,2,2,1  情报", "在线 3，2，2，1", "TEST.9" })
                if (!new PickerSearch(input).Matches(sample, "245 test.9")) throw new Exception("Search failed " + input);
            foreach (var input in new[] { "后勤 3-1-2-1", "离线", "#245", "@245" })
                if (new PickerSearch(input).Matches(sample, "245 test.9")) throw new Exception("Wrong target " + input);
            var roles = Enumerable.Range(1, 44).Select(i =>
                new PickerItem("角色 " + i, "Lv. 40   GUID  " + i, "select:" + i, Identity: "#" + i)).ToArray();
            foreach (var text in new[] { "#4", "＃4", "角色 #4" })
                if (roles.Single(role => new PickerSearch(text).Matches(role)) != roles[3]) throw new Exception(text);
            var account = new PickerItem("91004", "UID  910040", "user", Identity: "@910040");
            if (new PickerSearch("@91004").Matches(account) || new PickerSearch("#910040").Matches(account) ||
                !new PickerSearch("＠910040 91004").Matches(account) || new PickerSearch("#").Matches(roles[3]) ||
                new PickerSearch("3/2/2/1").Matches(sample with { Template = "13/2/2/10" }))
                throw new Exception("Qualified filter matched unrelated fields.");
            var app = new Application();
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("Design/Controls.xaml", UriKind.Relative) });
            var errors = new TextWriterTraceListener(Path.Combine(dir,"bindings.log"));
            PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            foreach (var screen in new[] { "home", "readonly", "readonly-small", "console-readonly", "sync", "menu", "settings", "settings-bottom", "logs", "login-help", "login-help-small", "starting", "playing", "playing-small", "warning", "small", "wide", "narrow", "console", "console-offline", "console-log", "console-confirm", "tools-role", "tools-items", "tools-account", "tools-picker", "tools-reward", "tools-meal", "tools-house", "tools-solo", "tools-solo-list", "tools-solo-small", "tools-solo-confirm", "tools-stats", "tools-stats-small" })
            {
                int width = screen == "narrow" ? 830 : screen is "small" or "readonly-small" or "console-readonly" or "console-confirm" or "tools-items" or "tools-stats-small" or "login-help-small" or "tools-house" or "playing-small" or "tools-solo-small" or "tools-solo-confirm" ? 830 : screen == "wide" ? 1440 : 1088;
                int height = screen == "narrow" ? 895 : screen is "small" or "readonly-small" or "console-readonly" or "console-confirm" or "tools-items" or "tools-stats-small" or "login-help-small" or "tools-house" or "playing-small" or "tools-solo-small" or "tools-solo-confirm" ? 500 : screen == "wide" ? 810 : 644;
                var model = new Example(screen);
                var view = new LauncherSurface { DataContext = model, Width = width, Height = height };
                view.Measure(new Size(width,height));
                view.Arrange(new Rect(0,0,width,height));
                view.UpdateLayout();
                view.Measure(new Size(width,height));
                view.Arrange(new Rect(0,0,width,height));
                view.UpdateLayout();
                if (model.Playing || screen == "starting")
                {
                    if (view.LaunchButton.IsEnabled || !view.MenuButton.IsEnabled || view.LaunchButton.Opacity < 0.99 ||
                        view.PlayingMark.IsVisible && !model.Playing ||
                        (view.PlayingMark.Visibility == Visibility.Visible) != model.Playing ||
                        ((FrameworkElement)view.LaunchButton.Content).ActualWidth > view.LaunchButton.ActualWidth - 20 ||
                        !ReferenceEquals(view.LaunchBackdrop.Background, view.FindResource(model.Playing ? "RunningFill" : "Blue")))
                        throw new Exception("Launch status layout: " + screen);
                }
                if (model.ReadOnlySession)
                {
                    if (!model.Online || model.RouteState != "只读同步" || !view.LaunchButton.IsEnabled ||
                        view.LaunchButton.CommandParameter as string != "reopenAdmin" || !model.ShowConsole &&
                        ((FrameworkElement)view.LaunchButton.Content).ActualWidth > view.LaunchButton.ActualWidth - 8)
                        throw new Exception("Read-only layout: " + screen);
                    if (model.ShowConsole && (!view.Terminal.Input.IsReadOnly || view.Terminal.Submit.IsEnabled ||
                        view.Terminal.Power.CommandParameter as string != "reopenAdmin"))
                        throw new Exception("Read-only control routing: " + screen);
                }
                if (model.ShowConsole)
                {
                    var pane = view.Terminal;
                    if (model.IsStatsPreview && !pane.Submit.IsEnabled) throw new Exception("Stats submit disabled");
                    if (pane.Presets.Items.Count != 8 || pane.Output.ActualHeight < 205 ||
                        pane.Output.ActualWidth < 476 || pane.Output.Text.Length == 0 ||
                        (model.Confirming ? pane.Cancel.ActualWidth < 45 : pane.Input.ActualWidth < 350))
                        throw new Exception($"Console layout: {screen} {pane.Output.ActualWidth} {pane.Output.ActualHeight}");
                }
                if (model.ShowMenu)
                {
                    var top = view.LaunchOptions.TranslatePoint(new Point(view.LaunchOptions.ActualWidth,0),view);
                    var bottom = view.LaunchGroup.TranslatePoint(new Point(view.LaunchGroup.ActualWidth,0),view);
                    if (Math.Abs(top.X-bottom.X)>1.5) throw new Exception("Misaligned launch menu");
                }
                if (model.ShowLoginHelp)
                {
                    var help = view.LoginHelp;
                    var text = help.Choice;
                    if (text.ActualHeight < 38 || text.Text != MikuSB.Configuration.LocalLoginNotice.Consent ||
                        help.Scroll.ScrollableHeight > 0.5 || text.TranslatePoint(new Point(0,text.ActualHeight),help).Y > help.ActualHeight + 0.5)
                        throw new Exception($"Login help layout: {screen} {text.ActualHeight} {help.Scroll.ScrollableHeight}");
                }
                if (model.ShowHome && (view.LoginHelpButton.ActualWidth < 90 ||
                    view.LoginHelpButton.TranslatePoint(new Point(view.LoginHelpButton.ActualWidth,0),view).X + 20 >=
                    view.ConsoleButton.TranslatePoint(new Point(0,0),view).X))
                    throw new Exception($"Login help button geometry: {screen}");
                if (model.Choosing)
                {
                    var options = view.Terminal.Picker.Options;
                    var scroll = (ScrollViewer)options.Template.FindName("ListScroll", options);
                    var rail = (ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
                    if (scroll.ScrollableHeight <= 0 || rail.ActualWidth != 14)
                        throw new Exception("Picker scroll range missing.");
                    rail.BeginAnimation(UIElement.OpacityProperty, null);
                    rail.SetCurrentValue(UIElement.OpacityProperty,1d);
                }
                if (screen=="settings" && (view.Settings.Scroll.VerticalOffset!=0 ||
                    view.Settings.PortInput.ActualHeight<30 ||
                    view.Settings.PortInput.TranslatePoint(new Point(),view.Settings).Y < 0))
                    throw new Exception("First settings field clipped");
                if (model.ShowAbout)
                {
                    var scroll = view.Settings.Scroll;
                    var rail = (ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar",scroll);
                    var content = (ScrollContentPresenter)scroll.Template.FindName("PART_ScrollContentPresenter",scroll);
                    var track = (Track)rail.Template.FindName("PART_Track",rail);
                    var areaWidth = content.ActualWidth;
                    var cardWidth = ((FrameworkElement)scroll.Content).ActualWidth;
                    if (Math.Abs(areaWidth - scroll.ActualWidth) > 0.5 || scroll.ScrollableHeight <= 0 ||
                        rail.ActualWidth != 14 || track.Thumb.ActualHeight < 24)
                        throw new Exception($"Rail layout failed. {areaWidth} {scroll.ActualWidth} {rail.ActualWidth} {track.Thumb.ActualHeight}");
                    scroll.ScrollToEnd();
                    view.UpdateLayout();
                    if (scroll.VerticalOffset <= 0 || Math.Abs(rail.Value-scroll.VerticalOffset)>0.5)
                        throw new Exception($"Scroll offset mismatch {rail.Value} and {scroll.VerticalOffset}");
                    scroll.ScrollToHome();
                    scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
                    view.UpdateLayout();
                    if (Math.Abs(areaWidth - content.ActualWidth) > 0.5 || Math.Abs(cardWidth-((FrameworkElement)scroll.Content).ActualWidth)>0.5)
                        throw new Exception("Scroll bar changed card width.");
                    scroll.ClearValue(ScrollViewer.VerticalScrollBarVisibilityProperty);
                    scroll.ScrollToEnd();
                    view.UpdateLayout();
                    File.WriteAllText(Path.Combine(dir,"scroll.log"),
                        $"PASS content={areaWidth} viewport={scroll.ActualWidth} card={cardWidth} target={rail.ActualWidth} thumb={track.Thumb.ActualHeight}");
                    // Capture the scroll indicator's active state for the static component gallery.
                    rail.BeginAnimation(UIElement.OpacityProperty,null);
                    rail.SetCurrentValue(UIElement.OpacityProperty,1d);
                }
                var bmp = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                bmp.Render(view);
                var jpg = new JpegBitmapEncoder { QualityLevel = 93 };
                jpg.Frames.Add(BitmapFrame.Create(bmp));
                using var file = File.Create(Path.Combine(dir,screen+".jpg"));
                jpg.Save(file);
            }
            MotionChecks.Verify(dir);
            errors.Flush();
            errors.Close();
            return 0;
        }
        catch(Exception ex)
        {
            File.WriteAllText(Path.Combine(dir,"error.log"),ex.ToString());
            return 1;
        }
    }
}

internal sealed class Example(string view)
{
    public ICommand Action { get; } = new MockCommand(view);
    public string SizeLabel => "最大化";
    public bool Maximized => false;
    public bool HomeEnabled => !ShowConsole && !ShowSheet && !ShowMenu;
    public bool ShowHome => !ShowConsole;
    public bool ShowConsole => view.StartsWith("console") || FormOpen;
    public bool IsStatsPreview => view.StartsWith("tools-stats");
    public bool FormOpen => view.StartsWith("tools-");
    public bool CanEditForm => !ReadOnlySession;
    public bool ShowCategories => !FormOpen;
    public bool Choosing => view is "tools-picker" or "tools-items" or "tools-solo-list" or "tools-solo-small";
    public string InputPrompt => ReadOnlySession ? "当前只能查看服务状态和日志" : FormOpen ? "选好参数后，在这里预览指令" : "输入指令，例如 /help";
    private string RewardMethod => view switch
    {
        "tools-reward" => "status", "tools-meal" => "meal", "tools-house" => "house", _ => ""
    };
    private bool IsSolo => view.StartsWith("tools-solo");
    private bool IsReward => RewardMethod.Length > 0;
    private bool IsStats => view is "tools-stats" or "tools-stats-small";
    public string FormTitle => IsSolo ? "单机玩法" : IsReward ? "本地领奖" : IsStats ? "调试输出" : view=="tools-items" ? "发放物品" : view=="tools-account" ? "账号管理" : "角色管理";
    public int FormColumns => IsSolo || IsReward || IsStats || view=="tools-items" || view=="tools-account" ? 3 : 4;
    public FormChoice[] FormActions => IsSolo ? SoloTools.Buttons("pass") : IsReward ? RewardTools.Choices.Select(c =>
        new FormChoice(c.Label, "method:" + c.Id, c.Id == RewardMethod)).ToArray() : IsStats
        ? DebugTools.Choices.Select(c => new FormChoice(c.Label, "method:" + c.Id, c.Id == "stats")).ToArray()
        : (view=="tools-items" ?
        new[] { "武器","后勤","武器外观","个人资料","时装部件","通讯道具","武器配件","时装","家具" } :
        view=="tools-account" ? ["列出账号","创建账号","删除账号"] : ["等级","神经元","天启","添加"])
        .Select((s,i)=>new FormChoice(s,"action"+i,i==(view is "tools-account" or "tools-items"?1:0))).ToArray();
    public FormChoice[] FormScopes => IsSolo ? [] : IsReward ? RewardTools.Options(RewardMethod, RewardMethod=="meal"?2u:3u) : IsStats || view=="tools-account" ? [] : [new("指定单个","only",true),new("全部","all",false)];
    public ExampleField[] FormFields => IsSolo ? [new("在线玩家","pick","测试玩家   ·   10240"), new("选择项目","pick",Choosing ? "查看当前进度" : "购买 1 级 · 200 数据金")] : IsReward ? [new("在线玩家","pick","测试玩家   ·   10240")] : IsStats ? [] : view=="tools-account" ? [new("账号 / 邮箱","text","demo@example.test"),new("新 UID","text","10240")] :
        [new("在线玩家","pick","测试玩家   ·   10240"),new(view=="tools-items"?"后勤":"已拥有角色","pick", Choosing ? "点击选择" : "演示角色   ·   Lv. 60"),
        new(view=="tools-items"?"后勤等级":"目标等级","number",view=="tools-items"?"10":"70")];
    public string FormHelp => IsSolo ? Choosing ? SoloTools.Hint("pass") : "第 24 期本地回放 · 当前 8 级，确认后扣除 200 本地数据金，余额 2000，提升至 9 级。仅限已有高级或特级凭证。" : IsReward ? RewardTools.Hint(RewardMethod) : IsStats ? DebugTools.SummaryHelp : view=="tools-account" ? "账号和 UID 都应唯一。创建后可用该账号登录本地服务。" :
        view=="tools-items" ? "按姓名、小队或分工搜索。等级上限自动调整。" : "选择在线玩家和已拥有的角色。等级范围为 1–80。";
    public string PickerTitle => IsSolo ? "通行证" : view=="tools-items" ? "选择后勤" : "选择角色";
    public string PickerCount => IsSolo ? "5 项  ·  本地进度" : "30 项  ·  可滚动";
    public string SearchText {get;set;} = "";
    public string PickerPrompt => IsSolo ? "搜索项目、奖励或条件" : view=="tools-items" ? "搜索后勤、所属小队或编号" : "搜索角色名或 #GUID";
    public string PickerMessage => "";
    public PickerItem[] FilteredOptions
    {
        get
        {
            var query = new PickerSearch(SearchText);
            if (IsSolo) return new PickerItem[]
            {
                new("领取任务经验","已完成日常或周常任务，按记录发放本期通行证经验。","pick:0",Expanded:true),
                new("领取等级奖励","第 24 期本地回放 · 当前 8 级，按已有凭证领取。","pick:1",Expanded:true),
                new("训练任务 · 3 场","本期已通关 4 场。与原任务共享领取标记，每期只能领取一次。","pick:2",Expanded:true),
                new("购买 1 级 · 200 数据金","第 24 期本地回放 · 当前 8 级，确认后扣除 200 本地数据金，余额 2000，提升至 9 级。仅限已有高级或特级凭证。","pick:3",Expanded:true),
                new("购买 5 级 · 1000 数据金","当前 8 级，确认后扣除 1000 本地数据金，余额 2000，提升至 13 级。","pick:4",Expanded:true)
            }.Where(item=>query.Matches(item)).ToArray();
            return Enumerable.Range(1,30).Select(i=>new PickerItem(
                view=="tools-items" ? $"示例后勤 {i}  ·  示例小队-情报后勤" : i==1 ? "用于验证窄窗口截断与提示的长名称示例" : "示例角色  "+i,
                view=="tools-items" ? $"3/{i}/2/1" : $"Lv. {Math.Min(i*6+30,80)}     GUID  {i}","pick:"+i,
                Identity: view=="tools-items" ? "" : "#"+i, Template: view=="tools-items" ? $"3/{i}/2/1" : ""))
                .Where(item=>query.Matches(item)).ToArray();
        }
    }
    public sealed class ExampleField(string label,string kind,string value)
    {
        public override string ToString() => Label;
        public string Label => label;
        public string Value {get;set;} = value;
        public string Display => Value;
        public bool IsPick => kind=="pick";
        public bool IsText => kind=="text";
        public bool IsNumber => kind=="number";
        public string Maximum => "max";
        public string Plus => "plus";
        public string Minus => "minus";
        public string Pick => "pick";
    }
    public bool Confirming => view is "console-confirm" or "tools-solo-confirm";
    public bool ShowCommandInput => !Confirming;
    public string ConfirmMessage => IsSolo ? "玩家 10240 购买 1 级，扣除 200 本地数据金？" : "保存进度并停止本地服务？";
    public string ConfirmLabel => IsSolo ? "确认购买" : "确认停止";
    public bool ReadOnlySession => view is "readonly" or "readonly-small" or "console-readonly";
    public bool ShowReopen => ReadOnlySession;
    public string LaunchAction => ShowReopen ? "reopenAdmin" : "start";
    public string PowerAction => ShowReopen ? "reopenAdmin" : "consolePower";
    public bool CommandReadOnly => FormOpen || ReadOnlySession;
    public string PowerLabel => ReadOnlySession ? "以管理员重开" : Online ? "保存并停止" : "启动服务端";
    public string PowerHint => ReadOnlySession ? StartHint : "关闭启动器后，服务会继续运行。";
    public string SendLabel => FormOpen ? "执行" : "发送";
    public bool IsRuntimeLog => view=="console-log";
    public string CommandText { get;set; } = view switch
    {
        "tools-solo" or "tools-solo-confirm" => "/solo pass 1 2800_B-2800-18-514C-1F40-1-1-C8-7D0 @10240",
        "tools-reward" => "/reward status @10240",
        "tools-meal" => "/reward meal 2 @10240",
        "tools-house" => "/reward house 3 @10240",
        "tools-stats" or "tools-stats-small" => "/debug stats",
        "console" => "/account list", "tools-role" => "/girl level 6 70 @10240",
        "tools-account" => "/account create demo@example.test 10240", _ => ""
    };
    public string ConsoleHint => ReadOnlySession ? "服务以管理员权限运行。管理服务或发送指令请以管理员身份重开启动器。" : Confirming ? "按 Esc 取消" : FormOpen ? Choosing ? "选择一项，或按 Esc 取消。" : "确认右侧参数后点击「执行」。" : !Online ? "服务就绪后即可发送指令。" :
        "↑ ↓  浏览历史       Tab  补全指令       Enter  发送";
    public string ConsoleOutput => ReadOnlySession ? "已同步正在运行的本地服务。游戏端口 24131，登录端口 31443。\n\n切换到管理员模式后可管理此服务，无需重启服务端。" : IsSolo ? "单机玩法  ·  通行证\n\n第 24 期本地回放  ·  已有高级凭证资格\n本周训练已完成 4/10 场，每场 100 训练分。\n本期训练已完成 4/10 场，与原任务共享领取标记。" : IsReward ?
        "> /reward status @10240\n\n体力补给  ·  北京时间\n午餐  11:00–23:59  已领取\n晚餐  17:00–23:59  可领取\n\n基地总览\n拼图  已领取     按摩  未完成     水枪  可领取\n摄影  未完成     酒馆  已领取     投掷  未完成" :
        IsStats ?
        "> /debug stats\n\n本机诊断  ·  本次运行\n资源表  399 / 399 通过，跳过 2 份可选测试表\n战斗日志  12 次，动态记录 12 次\n通讯  3 次，展示 5 次，分享 1 次\n语言  简体中文，语音  日语\n\n仅统计本机数据，不保存上报原文。" :
        !Online ?
        "服务尚未启动。\n\n点击右上角「启动服务端」，就绪后即可发送指令。\n使用 /help 查看可用指令，或用 /help girl 查看角色指令。" :
        IsRuntimeLog ? string.Join("\n",Enumerable.Range(0,4).Select(i=>
        $"[17:18:{40+i*3}] [INFO] [Server] 正在读取本地配置\n[17:18:{41+i*3}] [INFO] [Database] 已载入玩家数据\n[17:18:{42+i*3}] [INFO] [Server] 本地服务已就绪")) :
        "已连接到 MikuSB。使用 /help 查看可用指令。\n\n> /help account\n/account - 账号管理\n/account create <账号> <UID>\n/account delete <用户名>\n/account list\n\n> /help game\n/game - 启动游戏";
    public bool ShowMenu => view=="menu";
    public bool ShowSheet => ShowSettings || ShowLogs || ShowLoginHelp;
    public bool ShowLoginHelp => view.StartsWith("login-help");
    public string SheetTitle => ShowLoginHelp ? MikuSB.Configuration.LocalLoginNotice.Title : ShowLogs ? "启动记录" : "启动设置";
    public bool ShowLogs => view=="logs";
    public bool ShowSettings => view is "settings" or "settings-bottom";
    public bool ShowAbout => view=="settings-bottom";
    public string About => LauncherGuide.About("2.4.1");
    public string RootPath => @"D:\Snow";
    public string SavePath => @"D:\Snow\Server\Config\Database";
    public string ModeLabel => "默认全解锁";
    public bool HasNotice => view=="warning";
    public string NoticeText => Notice;
    public string Notice => "首选端口 24130 已占用，已自动切换到 24131。";
    public Thickness NoticeMargin => new(0,0,0,161);
    public bool Playing => view is "playing" or "playing-small";
    public bool ShowPlay => !Playing && !ReadOnlySession && view is not ("starting" or "sync");
    public string StartLabel => ReadOnlySession ? "以管理员重开" : view=="sync" ? "同步中…" : Playing ? "游戏运行中" : view=="starting" ? "启动中…" : "启动游戏";
    public string StartHint => ReadOnlySession ? "以管理员身份重开启动器，继续管理当前服务。" : Playing ? "退出游戏后可再次启动" : "自动启动本地服务端和游戏";
    public bool Online => ReadOnlySession || Playing || (ShowConsole && view!="console-offline") || view is "menu" or "wide" or "warning" or "logs";
    public string ServerState => view=="sync" ? "同步中" : Online ? "运行中" : view=="starting" ? "加载中" : "未启动";
    public string Address => view=="sync" ? "正在核实服务状态" : Online ? "127.0.0.1 : 24131" : "127.0.0.1 : 24130";
    public string AddressHint => "启动时自动避让占用的端口";
    public string ServerHint => ServerState;
    public string ServerColor => Online ? "#087957" : view=="starting" ? "#1968BC" : "#546C87";
    public bool RouteReady => true;
    public string RouteState => ReadOnlySession ? "只读同步" : view=="sync" ? "同步中" : Online ? "已同步" : "自动";
    public string RouteCaption => view=="sync" ? "等候实际端口" : Online ? "登录端口  31443" : "VPN / TUN 回环已开启";
    public string RouteHint => RouteState;
    public string RouteColor => ReadOnlySession ? "#A75205" : Online ? "#087957" : "#1968BC";
    public string PreferredPort { get;set; } = "24130";
    public bool AutoPort { get;set; } = true;
    public string PortHelp => "1024–65535，下次启动生效";
    public bool CanSetLoopback => true;
    public bool LoginLoopback { get; set; } = true;
    public string LoopbackHelp => "游戏通过本机代理登录，系统设置保持不变。";
    public string AutoHelp => "登录、HTTP 和代理始终自动避让。";
    public string SettingsMessage => "";
    public string ConfigureLabel => "检测端口";
    public string GameDetail => "游戏  24130";
    public string LoginDetail => "登录  31443";
    public string HttpDetail => "HTTP  21500";
    public string ProxyDetail => "代理  18888";
    public object[] Entries { get; } = [
        new { At="17:18:54",Tint="#087957",Message="已发送游戏启动请求。"},
        new { At="17:18:53",Tint="#087957",Message="服务端已就绪，正在监听 127.0.0.1:24131。"},
        new { At="17:18:50",Tint="#1968BC",Message="正在加载本地资源与存档…"},
        new { At="17:18:49",Tint="#A75205",Message="端口 24130 被占用，已切换到 24131。"},
        new { At="17:18:48",Tint="#087957",Message="本地连接已同步，登录端口 31443。"}
    ];

    private sealed class MockCommand(string screen) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) =>
            parameter is "start" or "client" ? screen is not ("playing" or "playing-small" or "starting" or "sync" or "readonly" or "readonly-small" or "console-readonly") :
            parameter is not "send" || screen is "tools-solo" or "tools-reward" or "tools-meal" or "tools-house" or "console" or "tools-role" or "tools-account" or "tools-stats" or "tools-stats-small";
        public void Execute(object? parameter) { }
    }
}
