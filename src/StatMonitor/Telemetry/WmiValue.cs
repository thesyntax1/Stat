using System.Globalization;
using System.Management;

namespace StatMonitor.Telemetry;

internal static class WmiValue
{
    public static object? GetProperty(ManagementObject item, string name)
    {
        return item.Properties[name]?.Value;
    }

    public static string StringValue(ManagementObject item, string name, string fallback = "")
    {
        var value = GetProperty(item, name);
        return value is null
            ? fallback
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? fallback;
    }

    public static double DoubleValue(ManagementObject item, string name)
    {
        var value = GetProperty(item, name);
        return value is null or DBNull
            ? 0
            : Convert.ToDouble(value, CultureInfo.InvariantCulture);
    }

    public static long LongValue(ManagementObject item, string name)
    {
        var value = GetProperty(item, name);
        return value is null or DBNull
            ? 0
            : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    public static DateTime DateTimeValue(ManagementObject item, string name)
    {
        var value = GetProperty(item, name);
        if (value is DateTime dateTime)
        {
            return dateTime;
        }

        if (value is DateTimeOffset dateTimeOffset)
        {
            return dateTimeOffset.DateTime;
        }

        if (value is string text && DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed))
        {
            return parsed;
        }

        return default;
    }
}
