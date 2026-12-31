namespace StatMonitor.Models;

public sealed record ProcessSnapshot(
    string Name,
    int Id,
    double CpuPercent,
    long MemoryBytes,
    string Status)
{
    public string CommandLine { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public int ParentProcessId { get; init; }
    public int ThreadCount { get; init; }
    public int Priority { get; init; }
    public DateTime? StartTime { get; init; }
    public bool? IsBackground { get; init; }

    public string ProcessKind => IsBackground is null
        ? "Bilinmiyor"
        : IsBackground.Value ? "Arka plan" : "Etkileşimli";
    public string StartTimeText => StartTime?.ToString("dd.MM.yyyy HH:mm:ss") ?? "N/A";
    public string CommandLineText => string.IsNullOrWhiteSpace(CommandLine) ? "N/A" : CommandLine;
    public string ExecutablePathText => string.IsNullOrWhiteSpace(ExecutablePath) ? "N/A" : ExecutablePath;
    public string ParentProcessIdText => ParentProcessId > 0 ? ParentProcessId.ToString() : "N/A";
    public string ThreadCountText => ThreadCount > 0 ? ThreadCount.ToString() : "N/A";
    public string PriorityText => Priority > 0 ? Priority.ToString() : "N/A";
}
