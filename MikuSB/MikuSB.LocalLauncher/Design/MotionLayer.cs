using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MikuSB.LocalLauncher.Design;

public enum LayerStyle { Home, Drawer, Console, Menu, Tools, List, Page, Toast }

/// <summary>Fade the layer and move only its last child. The backdrop and layout stay in place.</summary>
public sealed class MotionLayer : Grid
{
    public static readonly DependencyProperty OpenProperty = DependencyProperty.Register(
        nameof(Open), typeof(bool), typeof(MotionLayer), new PropertyMetadata(false, Changed));

    public bool Open { get => (bool)GetValue(OpenProperty); set => SetValue(OpenProperty, value); }
    public LayerStyle Kind { get; set; }
    private TranslateTransform? _offset;
    private int _revision;
    private KeyboardNavigationMode? _navigation;

    public MotionLayer() => Visibility = Visibility.Collapsed;

    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var layer = (MotionLayer)sender;
        layer.Transition((bool)args.NewValue, layer.IsLoaded && SystemParameters.ClientAreaAnimation);
    }

    // An interrupted transition resumes at its current position. A superseded completion
    // never collapses the newly opened surface, even if both events land on the same tick.
    internal void Transition(bool show, bool animate)
    {
        var revision = ++_revision;
        var hidden = Visibility != Visibility.Visible;
        if (Kind != LayerStyle.Home)
        {
            _navigation ??= KeyboardNavigation.GetTabNavigation(this);
            KeyboardNavigation.SetTabNavigation(this, show ? _navigation.Value : KeyboardNavigationMode.None);
            IsHitTestVisible = show;
        }
        var (dx, dy) = Kind switch
        {
            LayerStyle.Drawer => (36, 0),
            LayerStyle.Console => (0, 16),
            LayerStyle.Menu => (0, 9),
            LayerStyle.Tools => (14, 0),
            LayerStyle.List => (-10, 0),
            LayerStyle.Toast => (0, 7),
            _ => (0, 0)
        };
        void Finish()
        {
            if (revision != _revision) return;
            Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            BeginAnimation(OpacityProperty, null);
            _offset?.BeginAnimation(TranslateTransform.XProperty, null);
            _offset?.BeginAnimation(TranslateTransform.YProperty, null);
        }
        if (!animate || Children.Count == 0 || !show && hidden)
        {
            Finish();
            return;
        }

        var duration = (Duration)FindResource(!show ? "MotionExit" :
            Kind is LayerStyle.Console or LayerStyle.Drawer ? "MotionEnter" : "MotionQuick");
        var ease = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn };
        DoubleAnimation Tween(double start, double end) =>
            new(start, end, duration) { EasingFunction = ease };

        var opacity = Tween(hidden ? 0 : Opacity, show ? 1 : 0);
        if (dx != 0 || dy != 0)
        {
            if (_offset == null)
            {
                _offset = new TranslateTransform();
                Children[Children.Count - 1].RenderTransform = _offset;
            }
            var axis = dx != 0 ? TranslateTransform.XProperty : TranslateTransform.YProperty;
            var distance = dx != 0 ? dx : dy;
            _offset.BeginAnimation(axis, Tween(hidden ? distance : (double)_offset.GetValue(axis), show ? 0 : distance));
        }
        opacity.Completed += (_, _) => Finish();
        Visibility = Visibility.Visible;
        BeginAnimation(OpacityProperty, opacity);
    }
}
