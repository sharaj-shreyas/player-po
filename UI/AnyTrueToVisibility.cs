using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PlayerPo.UI;

/// <summary>
/// Visible when any bound value is true (or the string "select"). Used for the card checkbox:
/// shown on hover, when the card is selected, or when the library is in select mode.
/// </summary>
public sealed class AnyTrueToVisibility : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Any(v => v is true || (v is string s && s == "select")) ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
