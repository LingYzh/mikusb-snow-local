using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MikuSB.LocalLauncher.Services;

namespace MikuSB.LocalLauncher;

public partial class MainWindow : Window
{
    private readonly LauncherModel _model;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1600) };
    private IInputElement? _returnFocus;

    internal MainWindow(Workspace workspace)
    {
        InitializeComponent();
        var screen = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, screen.Width);
        MinHeight = Math.Min(MinHeight, screen.Height);
        Width = Math.Min(Width, screen.Width);
        Height = Math.Min(Height, screen.Height);
        DataContext = _model = new LauncherModel(workspace, WindowAction);
        var output = View.Terminal.Output;
        var follow = true;
        output.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
                follow = e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 2;
            else if (follow && e.ExtentHeightChange != 0 && output.IsVisible)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, output.ScrollToEnd);
        }));
        _timer.Tick += async (_, _) => await _model.PollAsync();
        ContentRendered += async (_, _) =>
        {
            _timer.Start();
            await _model.PollAsync();
        };
        StateChanged += (_, _) =>
        {
            _model.Maximized = WindowState == WindowState.Maximized;
            _model.Refresh();
        };
        Closed += (_, _) => { _timer.Stop(); _model.Dispose(); };
    }

    internal void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var terminal = View.Terminal;
        if (_model.ShowConsole && terminal.Input.IsKeyboardFocused && Keyboard.Modifiers == ModifierKeys.None)
        {
            var handled = e.Key switch
            {
                Key.Up => _model.Recall(-1),
                Key.Down => _model.Recall(1),
                Key.Tab when terminal.Input.CaretIndex == terminal.Input.Text.Length => _model.Complete(),
                _ => false
            };
            if (handled) { e.Handled = true; return; }
        }
        var action = (Keyboard.Modifiers, e.Key) switch
        {
            (ModifierKeys.None, Key.F1) => "loginHelp",
            (ModifierKeys.Control, Key.K) => "console",
            (ModifierKeys.None, Key.Enter) when terminal.Picker.Search.IsKeyboardFocused =>
                _model.FilteredOptions.FirstOrDefault()?.Key,
            (ModifierKeys.None, Key.Enter) when terminal.Input.IsKeyboardFocused => "send",
            (ModifierKeys.Control, Key.Enter) when _model.ShowConsole => "send",
            (ModifierKeys.Control, Key.L) => "logs",
            (ModifierKeys.Control, Key.OemComma) => "settings",
            (ModifierKeys.None, Key.Escape) => "back",
            (ModifierKeys.None, Key.F5) when _model.ShowSettings => "prepare",
            (ModifierKeys.None, Key.F5) when _model.HomeEnabled => "start",
            (ModifierKeys.None, Key.Enter) when View.Settings.PortInput.IsKeyboardFocused => "save",
            _ => null
        };
        if (action == null) return;
        e.Handled = true;
        if (!e.IsRepeat) _model.Execute(action);
    }

    private void WindowAction(string action)
    {
        switch (action)
        {
            case "close": Close(); return;
            case "minimize": SystemCommands.MinimizeWindow(this); return;
            case "maximize":
                if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
                else SystemCommands.MaximizeWindow(this);
                return;
        }

        if (action is "settings" or "routing" or "logs" or "loginHelp" or "menu" or "console" && View.Home.IsKeyboardFocusWithin)
            _returnFocus = Keyboard.FocusedElement;
        KeyboardNavigation.SetTabNavigation(View.Home, _model.HomeEnabled ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!IsVisible) return;
            switch (action)
            {
                case "console":
                    View.Terminal.Output.ScrollToEnd();
                    if (_model.FormOpen) View.Terminal.Form.Categories.Focus();
                    else View.Terminal.Input.Focus();
                    break;
                case "input":
                    View.Terminal.Input.Focus();
                    View.Terminal.Input.CaretIndex = View.Terminal.Input.Text.Length;
                    break;
                case "form":
                    View.Terminal.Form.Body.ScrollToHome();
                    View.Terminal.Form.Categories.Focus();
                    break;
                case "picker": View.Terminal.Picker.Search.Focus(); break;
                case "filter":
                    var options = View.Terminal.Picker.Options;
                    (options.Template?.FindName("ListScroll", options) as ScrollViewer)?.ScrollToHome();
                    break;
                case "tail": View.Terminal.Output.ScrollToEnd(); break;
                case "confirm": View.Terminal.Cancel.Focus(); break;
                case "menu":
                    if (!View.OnlyServerButton.Focus())
                        View.OnlyServerButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                    break;
                case "routing":
                    View.Settings.PrepareButton.BringIntoView();
                    View.Settings.PrepareButton.Focus();
                    break;
                case "about":
                    if (_model.ShowAbout) View.Settings.Scroll.ScrollToEnd();
                    break;
                case "settings": case "port":
                    View.Settings.Scroll.ScrollToHome();
                    View.Settings.PortInput.Focus();
                    View.Settings.PortInput.SelectAll();
                    break;
                case "loginHelp":
                    View.LoginHelp.Scroll.ScrollToHome();
                    View.BackButton.Focus();
                    break;
                case "logs":
                    View.Journal.Scroll.ScrollToHome();
                    View.BackButton.Focus();
                    break;
                case "back":
                    if (_returnFocus?.Focus() != true) View.LaunchButton.Focus();
                    _returnFocus = null;
                    break;
            }
        });
    }

    // Read-only smoke check for the packaged WPF resources. Never opens a console or launches a game.
    internal static int CheckLayout(Workspace workspace)
    {
        var window = new MainWindow(workspace);
        try
        {
            var view = window.View;
            double consoleWidth = 0;
            foreach (var page in new[] { "back", "menu", "settings", "logs", "loginHelp", "back",
                "console", "preset:girl", "categories", "preset:debug", "categories", "preset:reward",
                "method:meal", "reward:2", "method:house", "reward:6", "categories", "back" })
            {
                window._model.Execute(page);
                var size = new Size(1088, 644);
                view.Measure(size);
                view.Arrange(new Rect(size));
                view.UpdateLayout();
                var target = new RenderTargetBitmap(1088, 644, 96, 96, PixelFormats.Pbgra32);
                target.Render(view);
                if (page == "console") consoleWidth = view.Terminal.Output.ActualWidth;
                if (view.Hero.ImageSource is not BitmapSource { PixelWidth: > 0 }
                    || view.LaunchButton.Command == null || view.LaunchButton.ActualWidth < 100
                    || (page == "console" && (view.Terminal.Input.ActualWidth < 400 || view.Terminal.Presets.Items.Count != 8))
                    || (page == "loginHelp" && (view.LoginHelp.Choice.ActualHeight < 38 ||
                        window._model.SheetTitle != MikuSB.Configuration.LocalLoginNotice.Title))
                    || (page == "back" && (view.Home.Visibility != Visibility.Visible ||
                        view.ConsoleLayer.Visibility != Visibility.Collapsed || view.SheetLayer.Visibility != Visibility.Collapsed))
                    || (page.StartsWith("preset:") && (view.Terminal.FormLayer.Visibility != Visibility.Visible ||
                        Math.Abs(consoleWidth - view.Terminal.Output.ActualWidth) > 0.5))
                    || (page == "preset:girl" && view.Terminal.Form.Fields.Items.Count != 3)
                    || (page == "preset:reward" && (window._model.FormActions.Length != 3 ||
                        window._model.FormScopes.Length != 0 || view.Terminal.Form.Fields.Items.Count != 1))
                    || (page.StartsWith("reward:") && (!window._model.FormScopes.Any(s => s.Key == page && s.Selected)
                        || window._model.CommandText.Length != 0))
                    || (page == "settings" && view.Settings.PortInput.Text.Length == 0)) return 2;
            }
            return 0;
        }
        finally { window.Close(); }
    }
}
