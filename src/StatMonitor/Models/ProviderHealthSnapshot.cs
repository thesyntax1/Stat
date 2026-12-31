namespace StatMonitor.Models;

public sealed record ProviderHealthSnapshot(
    string Name,
    bool IsHealthy,
    DateTime? LastSuccessfulTimestamp,
    string? LastError,
    int ConsecutiveFailures,
    TimeSpan LastDuration)
{
    public string StatusText => IsHealthy ? "Sağlıklı" : "Hata";

    public string LastSuccessfulText => LastSuccessfulTimestamp is { } timestamp
        ? timestamp.ToString("dd.MM.yyyy HH:mm:ss")
        : "Henüz başarılı ölçüm yok";
}
