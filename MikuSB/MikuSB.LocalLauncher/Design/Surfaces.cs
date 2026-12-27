using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MikuSB.LocalLauncher.Design;

public partial class LauncherSurface : UserControl
{
    private readonly ScaleTransform _scale = new();

    public LauncherSurface()
    {
        InitializeComponent();
        CanvasRoot.LayoutTransform = _scale;
        SizeChanged += (_, e) =>
        {
            var size = e.NewSize;
            if (size.Width < 1 || size.Height < 1) return;
            // Crop around the subject on the right while keeping the title area clear.
            var aspect = size.Width / size.Height;
            var visible = Math.Min(1, aspect * 941 / 1672);
            Hero.Viewbox = new Rect(0.71 * (1 - visible), 0, visible, 1);
            Veil.Opacity = Math.Clamp((1.52 - aspect) * 1.25, 0, 0.82);
            var factor = Math.Min(size.Width / 1000, size.Height / 590);
            if (factor > 1) factor = Math.Max(1, Math.Min(size.Width / 1120, size.Height / 650));
            _scale.ScaleX = _scale.ScaleY = Math.Min(factor, 1.65);
        };
    }
}

public partial class SettingsPane : UserControl
{
    public SettingsPane() => InitializeComponent();
}

public partial class LoginNoticePane : UserControl
{
    public LoginNoticePane() => InitializeComponent();
}

public partial class JournalPane : UserControl
{
    public JournalPane() => InitializeComponent();
}
