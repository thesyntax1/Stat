using System.Management;
using StatMonitor.Models;

namespace StatMonitor.Telemetry;

public sealed class SensorTelemetryProvider : ITelemetryProvider<IReadOnlyList<SensorReading>>
{
    public string Name => "Temperature";

    public IReadOnlyList<SensorReading> CreateFallback()
    {
        return new[]
        {
            new SensorReading("Temperature", double.NaN, "°C", "Hardware", false)
        };
    }

    public IReadOnlyList<SensorReading> Read(CancellationToken cancellationToken, ICollection<string> warnings)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var readings = new List<SensorReading>();
        string? probeError = null;

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, CurrentTemperature FROM Win32_TemperatureProbe");
            using var results = searcher.Get();

            foreach (ManagementObject item in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (item)
                {
                    var raw = WmiValue.DoubleValue(item, "CurrentTemperature");
                    if (raw <= 0)
                    {
                        continue;
                    }

                    // Win32_TemperatureProbe normally uses tenths of a degree C.
                    var celsius = raw >= 200 ? raw / 10.0 : raw;
                    if (!IsPlausibleTemperature(celsius))
                    {
                        continue;
                    }

                    readings.Add(new SensorReading(
                        WmiValue.StringValue(item, "Name", "Temperature sensor"),
                        celsius,
                        "°C",
                        "Hardware"));
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            probeError = ex.Message;
        }

        if (readings.Count == 0)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var scope = new ManagementScope(@"root\wmi");
                scope.Connect();
                using var searcher = new ManagementObjectSearcher(
                    scope,
                    new SelectQuery("SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"));
                using var results = searcher.Get();

                foreach (ManagementObject item in results)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using (item)
                    {
                        var raw = WmiValue.DoubleValue(item, "CurrentTemperature");
                        if (raw <= 0)
                        {
                            continue;
                        }

                        // ACPI thermal zones use tenths of a Kelvin.
                        var celsius = raw / 10.0 - 273.15;
                        if (!IsPlausibleTemperature(celsius))
                        {
                            continue;
                        }

                        readings.Add(new SensorReading(
                            $"Thermal zone {readings.Count + 1}",
                            celsius,
                            "°C",
                            "ACPI"));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                warnings.Add($"Thermal zone: {ex.Message}");
            }
        }

        if (readings.Count == 0)
        {
            if (probeError is not null)
            {
                warnings.Add($"Temperature probe: {probeError}");
            }

            readings.AddRange(CreateFallback());
        }

        return readings;
    }

    private static bool IsPlausibleTemperature(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value) && value >= -50 && value <= 200;
    }
}
