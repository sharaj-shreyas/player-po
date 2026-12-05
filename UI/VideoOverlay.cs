using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>
/// A transparent window that sits exactly on top of the mpv video area.
/// WPF can't draw over a native (HWND) child window, so mouse clicks on the video and the
/// floating fullscreen controls live in this separate window instead.
/// Its background is 1/255 opaque: invisible, but it still receives mouse clicks.
/// </summary>
public sealed class VideoOverlay : Window
{
    public VideoOverlay(Window owner)
    {
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        FontFamily = new FontFamily("Segoe UI");
        Content = Root;
    }

    /// <summary>Holds the floating controls in fullscreen.</summary>
    public Grid Root { get; } = new();

    /// <summary>Moves and resizes the overlay to cover <paramref name="target"/> on screen.</summary>
    public void Cover(FrameworkElement target)
    {
        if (!target.IsVisible || target.ActualWidth < 1 || target.ActualHeight < 1)
        {
            Hide();
            return;
        }

        var source = PresentationSource.FromVisual(target);
        if (source?.CompositionTarget is null) return;

        // PointToScreen gives device pixels; Window.Left/Top/Width/Height are in DIPs.
        Matrix toDip = source.CompositionTarget.TransformFromDevice;
        Point topLeft = toDip.Transform(target.PointToScreen(new Point(0, 0)));
        Point bottomRight = toDip.Transform(target.PointToScreen(new Point(target.ActualWidth, target.ActualHeight)));

        Left = topLeft.X;
        Top = topLeft.Y;
        Width = Math.Max(1, bottomRight.X - topLeft.X);
        Height = Math.Max(1, bottomRight.Y - topLeft.Y);

        if (!IsVisible) Show();
    }
}
