using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MikuSB.LocalLauncher.Design;

namespace MikuSB.LocalLauncher.Preview;

// Run against the real WPF visual tree and clocks, with local example models only.
internal static class MotionChecks
{
    private static LauncherSurface Frame(string scene, int width = 1088, int height = 644)
    {
        var view = new LauncherSurface { DataContext = new Example(scene), Width = width, Height = height };
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
        return view;
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    internal static void Verify(string dir)
    {
        var path = Path.Combine(dir, "motion");
        Directory.CreateDirectory(path);
        using var results = File.CreateText(Path.Combine(path, "checks.txt"));
        var console = Frame("console");
        var tools = Frame("tools-stats");
        var picker = Frame("tools-picker");
        var sheet = Frame("login-help");
        var menu = Frame("menu");
        var toast = Frame("warning");
        var layers = new (LauncherSurface View, MotionLayer Layer)[]
        {
            (sheet,sheet.SheetLayer), (menu,menu.OptionsLayer), (toast,toast.ToastLayer),
            (console,console.ConsoleLayer), (console,console.Terminal.CategoryLayer),
            (tools,tools.Terminal.FormLayer), (picker,picker.Terminal.PickerLayer),
            (sheet,(MotionLayer)sheet.LoginHelp.Parent), (menu,menu.Home)
        };
        foreach (var (w,h) in new[] { (830,500), (1088,644), (1440,810), (2560,1080) })
        {
            var a = Frame("console",w,h);
            var b = Frame("tools-stats",w,h);
            var options = Frame("menu",w,h);
            var right = options.LaunchGroup.TranslatePoint(new Point(options.LaunchGroup.ActualWidth,0),options).X;
            var menuRight = options.LaunchOptions.TranslatePoint(new Point(options.LaunchOptions.ActualWidth,0),options).X;
            var tip = a.Terminal.ToolHint;
            if (tip.TranslatePoint(new Point(0,tip.ActualHeight),a.Terminal).Y > a.Terminal.ActualHeight+0.5)
                throw new Exception($"Tool hint clipped at {w}x{h}");
            var list = a.Terminal.Presets;
            if (list.TranslatePoint(new Point(0, list.ActualHeight), a.Terminal).Y > a.Terminal.ActualHeight + 0.5)
                throw new Exception($"Last preset clipped at {w}x{h}, bottom {list.TranslatePoint(new Point(0, list.ActualHeight), a.Terminal).Y} / {a.Terminal.ActualHeight}");
            if (Math.Abs(a.Terminal.Output.ActualWidth - b.Terminal.Output.ActualWidth) > 0.5 ||
                Math.Abs(a.Terminal.Input.ActualWidth - b.Terminal.Input.ActualWidth) > 0.5 ||
                Math.Abs(right - menuRight) > 1.5 || a.Home.Visibility != Visibility.Collapsed)
                throw new Exception($"Columns or menu shifted at {w}x{h}: {right} {menuRight}");
            results.WriteLine($"{w}x{h} output={a.Terminal.Output.ActualWidth:0.0} menu drift={Math.Abs(right-menuRight):0.0}");
        }
        foreach (var (_,layer) in layers)
        {
            layer.Transition(false,false);
            if (layer.Visibility != Visibility.Collapsed || layer.HasAnimatedProperties)
                throw new Exception("Reduced motion did not snap closed.");
            layer.Transition(true,false);
            if (layer.Visibility != Visibility.Visible || layer.HasAnimatedProperties)
                throw new Exception("Reduced motion did not snap open.");
            layer.Transition(false,false);
            layer.Transition(true,true);
        }
        Pump(65);
        var samples = layers.Select(tuple => tuple.Layer.Opacity).ToArray();
        if (samples.All(value => value is <= 0 or >= 1)) throw new Exception("No active WPF animation clock.");
        results.WriteLine("Entrance samples " + string.Join(", ",samples.Select(x => x.ToString("0.00"))));
        foreach (var (view,layer) in layers.Take(4))
        {
            view.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1088,644,96,96,PixelFormats.Pbgra32);
            bitmap.Render(view);
            var jpg = new JpegBitmapEncoder { QualityLevel = 90 };
            jpg.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(path,layer.Kind+".jpg"));
            jpg.Save(output);
        }
        foreach (var (_,layer) in layers)
        {
            layer.Transition(false,true);
            if (layer.Kind != LayerStyle.Home && (layer.IsHitTestVisible ||
                KeyboardNavigation.GetTabNavigation(layer) != KeyboardNavigationMode.None))
                throw new Exception($"Closing layer still active: {layer.Kind}");
        }
        Pump(40);
        foreach (var (_,layer) in layers)
        {
            var current = layer.Opacity;
            for (var i=0; i<8; i++) layer.Transition(i%2==0,true);
            layer.Transition(true,true);
            if (Math.Abs(current - layer.Opacity) > .04) throw new Exception($"Abrupt reversal {layer.Kind}");
        }
        Pump(320);
        foreach (var (_,layer) in layers)
        {
            if (layer.Visibility != Visibility.Visible || layer.Opacity < 1 || layer.HasAnimatedProperties ||
                layer.Kind != LayerStyle.Home && !layer.IsHitTestVisible ||
                layer.Children[layer.Children.Count-1].RenderTransform is TranslateTransform t &&
                (t.HasAnimatedProperties || t.X != 0 || t.Y != 0))
                throw new Exception($"Transition {layer.Kind}, visibility={layer.Visibility} opacity={layer.Opacity} clocks={layer.HasAnimatedProperties} hits={layer.IsHitTestVisible} offset={layer.Children[layer.Children.Count-1].RenderTransform.Value} offsetBusy={layer.Children[layer.Children.Count-1].RenderTransform.HasAnimatedProperties}");
        }
        // Verify children before hiding their parent, which disables all descendant input.
        foreach (var (_,layer) in layers) layer.Transition(false,true);
        Pump(230);
        if (layers.Any(x=>x.Layer.Visibility != Visibility.Collapsed || x.Layer.HasAnimatedProperties))
            throw new Exception("Exit did not collapse.");
        results.WriteLine($"PASS {layers.Length} layers, animated entry, fast reversals, exit and reduced motion");
    }
}
