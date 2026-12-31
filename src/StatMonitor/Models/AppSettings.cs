namespace StatMonitor.Models;

public sealed class AppSettings
{
    public int SampleIntervalSeconds { get; set; } = 2;
    public int MaxHistoryPoints { get; set; } = 60;
    public int MaxProcesses { get; set; } = 0;
    public double CpuWarningPercent { get; set; } = 85;
    public double MemoryWarningPercent { get; set; } = 85;
    public double DiskWarningPercent { get; set; } = 90;
    public double TemperatureWarningCelsius { get; set; } = 85;
    public bool AlertOnNewListener { get; set; } = true;
    public bool AlertOnUnknownProcess { get; set; } = false;
    public bool DarkMode { get; set; } = true;

    public void Normalize()
    {
        SampleIntervalSeconds = Math.Clamp(SampleIntervalSeconds, 1, 60);
        MaxHistoryPoints = Math.Clamp(MaxHistoryPoints, 20, 300);
        MaxProcesses = Math.Clamp(MaxProcesses, 0, 1000);
        CpuWarningPercent = Math.Clamp(CpuWarningPercent, 1, 100);
        MemoryWarningPercent = Math.Clamp(MemoryWarningPercent, 1, 100);
        DiskWarningPercent = Math.Clamp(DiskWarningPercent, 1, 100);
        TemperatureWarningCelsius = Math.Clamp(TemperatureWarningCelsius, 40, 120);
    }
}
