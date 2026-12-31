using System.Globalization;
using System.Windows.Data;

namespace StatMonitor.Converters;

public sealed class PercentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not IConvertible)
        {
            return "N/A";
        }

        try
        {
            var percent = System.Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return double.IsNaN(percent) || double.IsInfinity(percent)
                ? "N/A"
                : percent.ToString("0.0", culture) + " %";
        }
        catch
        {
            return "N/A";
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
