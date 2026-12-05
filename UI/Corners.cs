using System.Windows;
using System.Windows.Controls;

namespace PlayerPo.UI;

/// <summary>
/// Rounds a Border's corners to <c>Radius</c>, but never more than half its height (or width).
/// WPF doesn't clamp CornerRadius itself, so a big radius on a small button draws warped shapes.
/// With this, a theme can ask for 999 and get clean pills at any size.
/// Usage in XAML: ui:Corners.Radius="{DynamicResource ControlRadius}"
/// </summary>
public static class Corners
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius", typeof(double), typeof(Corners), new PropertyMetadata(0.0, OnRadiusChanged));

    public static double GetRadius(DependencyObject element) => (double)element.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject element, double value) => element.SetValue(RadiusProperty, value);

    private static void OnRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border border) return;
        border.SizeChanged -= OnSizeChanged; // avoid double subscription when the theme changes
        border.SizeChanged += OnSizeChanged;
        Update(border);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Update((Border)sender);

    private static void Update(Border border)
    {
        double wanted = GetRadius(border);
        double height = border.ActualHeight, width = border.ActualWidth;
        double limit = height > 0 && width > 0 ? Math.Min(height, width) / 2 : wanted;
        border.CornerRadius = new CornerRadius(Math.Max(0, Math.Min(wanted, limit)));
    }
}
