using System.Diagnostics;
using System.Threading;
using System.Windows;
using MikuSB.Configuration;
using MikuSB.LocalLauncher.Services;

namespace MikuSB.LocalLauncher;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var check = args is ["--check-ui"];
        try
        {
            var app = new Application();
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("Design/Controls.xaml", UriKind.Relative)
            });
            var workspace = Workspace.Locate();
            if (check) return MainWindow.CheckLayout(workspace);

            var key = LocalEndpoint.Channel(workspace.Server) + (LocalEndpoint.IsAdministrator ? ".launcher.admin" : ".launcher");
            using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, key, out var first);
            if (!first) { signal.Set(); return 0; }

            var window = new MainWindow(workspace);
            var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
            {
                if (!app.Dispatcher.HasShutdownStarted)
                    app.Dispatcher.BeginInvoke(window.BringToFront);
            }, null, Timeout.Infinite, false);
            try { return app.Run(window); }
            finally { wait.Unregister(null); }
        }
        catch (Exception ex)
        {
            if (!check)
                MessageBox.Show("启动器无法打开。\n" + ex.GetBaseException().Message,
                    "尘白禁区 · 本地启动器", MessageBoxButton.OK, MessageBoxImage.Error);
            Trace.WriteLine(ex);
            return 1;
        }
    }
}
