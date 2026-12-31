using System.IO;
using System.Text.Json;
using StatMonitor.Models;

namespace StatMonitor.Services;

public interface IAlertHistoryService
{
    Task<IReadOnlyList<AlertEntry>> LoadAsync();
    Task AppendAsync(AlertEntry alert);
    Task ClearAsync();
}

/// <summary>
/// Stores alert history as JSON Lines. The file is deliberately append-only during
/// normal operation and is trimmed to a bounded number of records after writes.
/// </summary>
public sealed class AlertHistoryService : IAlertHistoryService
{
    private const int MaxStoredAlerts = 500;
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AlertHistoryService()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "StatMonitor",
            "alert-history.jsonl"))
    {
    }

    internal AlertHistoryService(string filePath)
    {
        _filePath = filePath;
    }

    public async Task<IReadOnlyList<AlertEntry>> LoadAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!File.Exists(_filePath))
            {
                return Array.Empty<AlertEntry>();
            }

            var lines = await File.ReadAllLinesAsync(_filePath);
            var alerts = new List<AlertEntry>();
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var alert = JsonSerializer.Deserialize<AlertEntry>(line);
                    if (alert is not null)
                    {
                        alerts.Add(alert);
                    }
                }
                catch (JsonException)
                {
                    // Ignore a damaged line without losing the remaining history.
                }
            }

            return alerts.TakeLast(MaxStoredAlerts).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<AlertEntry>();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AppendAsync(AlertEntry alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        await _gate.WaitAsync();
        try
        {
            var directory = Path.GetDirectoryName(_filePath)
                ?? throw new InvalidOperationException("The alert history directory could not be resolved.");
            Directory.CreateDirectory(directory);

            await using (var stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                await using var writer = new StreamWriter(stream);
                await writer.WriteLineAsync(JsonSerializer.Serialize(alert));
            }

            var lines = await File.ReadAllLinesAsync(_filePath);
            if (lines.Length > MaxStoredAlerts)
            {
                await File.WriteAllLinesAsync(_filePath, lines.TakeLast(MaxStoredAlerts).ToArray());
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (File.Exists(_filePath))
            {
                File.Delete(_filePath);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
