using System.Globalization;
using System.Windows.Data;

namespace StatMonitor.Converters;

public sealed class BytesConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not IConvertible)
        {
            return "N/A";
        }

        double bytes;
        try
        {
            bytes = System.Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return "N/A";
        }

        if (double.IsNaN(bytes) || double.IsInfinity(bytes) || bytes <= 0)
        {
            return "0 B";
        }

        string[] units = { "B", "KB", "MB", "GB", "TB" };
        var order = Math.Clamp((int)Math.Floor(Math.Log(bytes, 1024)), 0, units.Length - 1);
        var scaled = bytes / Math.Pow(1024, order);
        return scaled.ToString("0.0", culture) + " " + units[order];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
