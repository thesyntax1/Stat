using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StatMonitor.Models;

namespace StatMonitor.Services;

/// <summary>
/// Local, append-only telemetry storage. Writes are serialized and batched in
/// one SQLite transaction; retention and integrity checks use the same gate.
/// </summary>
public sealed class SqliteTelemetryRepository : ITelemetryRepository
{
    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS system_samples (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sample_timestamp TEXT NOT NULL,
            computer_name TEXT NOT NULL,
            cpu_percent REAL NOT NULL,
            memory_used_bytes INTEGER NOT NULL,
            memory_total_bytes INTEGER NOT NULL,
            process_count INTEGER NOT NULL,
            connection_count INTEGER NOT NULL,
            warnings TEXT NOT NULL,
            is_complete INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS cpu_samples (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            system_sample_id INTEGER NOT NULL,
            sample_timestamp TEXT NOT NULL,
            load_percent REAL NOT NULL,
            frequency_mhz REAL NOT NULL,
            core_count INTEGER NOT NULL,
            FOREIGN KEY (system_sample_id) REFERENCES system_samples(id) ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS memory_samples (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            system_sample_id INTEGER NOT NULL,
            sample_timestamp TEXT NOT NULL,
            used_bytes INTEGER NOT NULL,
            total_bytes INTEGER NOT NULL,
            available_bytes INTEGER NOT NULL,
            used_percent REAL NOT NULL
        );
        CREATE TABLE IF NOT EXISTS disk_samples (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            system_sample_id INTEGER NOT NULL,
            sample_timestamp TEXT NOT NULL,
            device_id TEXT NOT NULL,
            name TEXT NOT NULL,
            file_system TEXT NOT NULL,
            total_bytes INTEGER NOT NULL,
            free_bytes INTEGER NOT NULL,
            read_bytes_per_second REAL NOT NULL,
            write_bytes_per_second REAL NOT NULL
        );
        CREATE TABLE IF NOT EXISTS network_samples (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            system_sample_id INTEGER NOT NULL,
            sample_timestamp TEXT NOT NULL,
            name TEXT NOT NULL,
            received_bytes_per_second REAL NOT NULL,
            sent_bytes_per_second REAL NOT NULL,
            packets_received_per_second REAL NOT NULL,
            packets_sent_per_second REAL NOT NULL,
            link_speed_mbps REAL NOT NULL
        );
        CREATE TABLE IF NOT EXISTS process_samples (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            system_sample_id INTEGER NOT NULL,
            sample_timestamp TEXT NOT NULL,
            process_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            cpu_percent REAL NOT NULL,
            memory_bytes INTEGER NOT NULL,
            parent_process_id INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS gpu_samples (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            system_sample_id INTEGER NOT NULL,
            sample_timestamp TEXT NOT NULL,
            name TEXT NOT NULL,
            utilization_percent REAL,
            temperature_celsius REAL,
            vram_used_bytes INTEGER,
            vram_total_bytes INTEGER
        );
        CREATE TABLE IF NOT EXISTS alerts (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sample_timestamp TEXT NOT NULL,
            severity TEXT NOT NULL,
            message TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS diagnostic_runs (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            started_at TEXT NOT NULL,
            completed_at TEXT,
            status TEXT NOT NULL,
            summary TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_system_samples_timestamp ON system_samples(sample_timestamp);
        CREATE INDEX IF NOT EXISTS ix_cpu_samples_timestamp ON cpu_samples(sample_timestamp);
        CREATE INDEX IF NOT EXISTS ix_memory_samples_timestamp ON memory_samples(sample_timestamp);
        CREATE INDEX IF NOT EXISTS ix_disk_samples_timestamp ON disk_samples(sample_timestamp);
        CREATE INDEX IF NOT EXISTS ix_network_samples_timestamp ON network_samples(sample_timestamp);
        CREATE INDEX IF NOT EXISTS ix_process_samples_timestamp ON process_samples(sample_timestamp);
        """;

    private static readonly string[] PrunableTables =
    {
        "cpu_samples",
        "memory_samples",
        "disk_samples",
        "network_samples",
        "process_samples",
        "gpu_samples",
        "system_samples"
    };

    private readonly string _databasePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;
    private bool _disposed;

    public SqliteTelemetryRepository()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "StatMonitor",
            "telemetry.db"))
    {
    }

    public SqliteTelemetryRepository(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("A database path is required.", nameof(databasePath));
        }

        _databasePath = databasePath;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (_initialized)
        {
            return;
        }

        var directory = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await ExecuteLockedAsync(connection =>
        {
            InitializeSchema(connection);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
        _initialized = true;
    }

    public async Task AppendAsync(SystemSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await ExecuteLockedAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            var systemSampleId = InsertSystemSample(connection, transaction, snapshot);
            var timestamp = TimestampText(snapshot.Timestamp);

            using (var command = CreateCommand(connection, transaction,
                       "INSERT INTO cpu_samples (system_sample_id, sample_timestamp, load_percent, frequency_mhz, core_count) VALUES ($id, $timestamp, $load, $frequency, $cores);"))
            {
                AddParameter(command, "$id", systemSampleId);
                AddParameter(command, "$timestamp", timestamp);
                AddParameter(command, "$load", snapshot.Cpu.LoadPercent);
                AddParameter(command, "$frequency", snapshot.Cpu.FrequencyMHz);
                AddParameter(command, "$cores", snapshot.Cpu.CoreCount);
                command.ExecuteNonQuery();
            }

            using (var command = CreateCommand(connection, transaction,
                       "INSERT INTO memory_samples (system_sample_id, sample_timestamp, used_bytes, total_bytes, available_bytes, used_percent) VALUES ($id, $timestamp, $used, $total, $available, $percent);"))
            {
                AddParameter(command, "$id", systemSampleId);
                AddParameter(command, "$timestamp", timestamp);
                AddParameter(command, "$used", snapshot.Memory.UsedBytes);
                AddParameter(command, "$total", snapshot.Memory.TotalBytes);
                AddParameter(command, "$available", snapshot.Memory.AvailableBytes);
                AddParameter(command, "$percent", snapshot.Memory.UsedPercent);
                command.ExecuteNonQuery();
            }

            foreach (var disk in snapshot.Disks)
            {
                using var command = CreateCommand(connection, transaction,
                    "INSERT INTO disk_samples (system_sample_id, sample_timestamp, device_id, name, file_system, total_bytes, free_bytes, read_bytes_per_second, write_bytes_per_second) VALUES ($id, $timestamp, $device, $name, $fs, $total, $free, $read, $write);");
                AddParameter(command, "$id", systemSampleId);
                AddParameter(command, "$timestamp", timestamp);
                AddParameter(command, "$device", disk.DeviceId);
                AddParameter(command, "$name", disk.Name ?? string.Empty);
                AddParameter(command, "$fs", disk.FileSystem ?? string.Empty);
                AddParameter(command, "$total", disk.TotalBytes);
                AddParameter(command, "$free", disk.FreeBytes);
                AddParameter(command, "$read", disk.ReadBytesPerSecond);
                AddParameter(command, "$write", disk.WriteBytesPerSecond);
                command.ExecuteNonQuery();
            }

            foreach (var network in snapshot.Networks)
            {
                using var command = CreateCommand(connection, transaction,
                    "INSERT INTO network_samples (system_sample_id, sample_timestamp, name, received_bytes_per_second, sent_bytes_per_second, packets_received_per_second, packets_sent_per_second, link_speed_mbps) VALUES ($id, $timestamp, $name, $received, $sent, $packetsReceived, $packetsSent, $linkSpeed);");
                AddParameter(command, "$id", systemSampleId);
                AddParameter(command, "$timestamp", timestamp);
                AddParameter(command, "$name", network.Name ?? string.Empty);
                AddParameter(command, "$received", network.ReceivedBytesPerSecond);
                AddParameter(command, "$sent", network.SentBytesPerSecond);
                AddParameter(command, "$packetsReceived", network.PacketsReceivedPerSecond);
                AddParameter(command, "$packetsSent", network.PacketsSentPerSecond);
                AddParameter(command, "$linkSpeed", network.LinkSpeedMbps);
                command.ExecuteNonQuery();
            }

            foreach (var process in snapshot.Processes)
            {
                using var command = CreateCommand(connection, transaction,
                    "INSERT INTO process_samples (system_sample_id, sample_timestamp, process_id, name, cpu_percent, memory_bytes, parent_process_id) VALUES ($id, $timestamp, $processId, $name, $cpu, $memory, $parentId);");
                AddParameter(command, "$id", systemSampleId);
                AddParameter(command, "$timestamp", timestamp);
                AddParameter(command, "$processId", process.Id);
                AddParameter(command, "$name", process.Name ?? string.Empty);
                AddParameter(command, "$cpu", process.CpuPercent);
                AddParameter(command, "$memory", process.MemoryBytes);
                AddParameter(command, "$parentId", process.ParentProcessId);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken = default)
    {
        if (retention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retention));
        }

        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        var cutoff = TimestampText(DateTime.UtcNow.Subtract(retention));

        return await ExecuteLockedAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            var deleted = 0;
            foreach (var table in PrunableTables)
            {
                using var command = CreateCommand(connection, transaction,
                    $"DELETE FROM {table} WHERE sample_timestamp < $cutoff;");
                AddParameter(command, "$cutoff", cutoff);
                deleted += command.ExecuteNonQuery();
            }

            transaction.Commit();
            return deleted;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        return await ExecuteLockedAsync(CheckIntegrity, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> RecoverAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var backupPath = string.Empty;
        var moveAttempted = false;

        try
        {
            ThrowIfDisposed();
            if (!File.Exists(_databasePath))
            {
                return false;
            }

            var needsRecovery = await Task.Run(() =>
            {
                try
                {
                    using var connection = CreateConnection();
                    if (!CheckIntegrity(connection))
                    {
                        return true;
                    }

                    InitializeSchema(connection);
                    return false;
                }
                catch (SqliteException)
                {
                    return true;
                }
            }, cancellationToken).ConfigureAwait(false);

            if (!needsRecovery)
            {
                _initialized = true;
                return false;
            }

            backupPath = $"{_databasePath}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmssfff}.bak";
            moveAttempted = true;
            MoveDatabaseFiles(backupPath);
            _initialized = false;

            await Task.Run(() =>
            {
                using var connection = CreateConnection();
                InitializeSchema(connection);
            }, cancellationToken).ConfigureAwait(false);
            _initialized = true;
            return true;
        }
        catch
        {
            if (moveAttempted && File.Exists(backupPath))
            {
                try
                {
                    RestoreDatabaseFiles(backupPath);
                }
                catch
                {
                    // Preserve the backup for manual recovery if rollback fails.
                }
            }

            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<TelemetrySampleSummary>> LoadRecentAsync(
        DateTime since,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        var sinceText = TimestampText(since);

        return await ExecuteLockedAsync(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT sample_timestamp, computer_name, cpu_percent, memory_used_bytes,
                       memory_total_bytes, process_count, connection_count, warnings, is_complete
                FROM system_samples
                WHERE sample_timestamp >= $since
                ORDER BY sample_timestamp DESC
                LIMIT $limit;
                """;
            AddParameter(command, "$since", sinceText);
            AddParameter(command, "$limit", limit);

            var samples = new List<TelemetrySampleSummary>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var timestamp = DateTimeOffset.Parse(
                    reader.GetString(0),
                    CultureInfo.InvariantCulture).UtcDateTime;
                var warnings = JsonSerializer.Deserialize<List<string>>(reader.GetString(7))
                    ?? new List<string>();
                samples.Add(new TelemetrySampleSummary(
                    timestamp,
                    reader.GetString(1),
                    Convert.ToDouble(reader.GetValue(2), CultureInfo.InvariantCulture),
                    Convert.ToInt64(reader.GetValue(3), CultureInfo.InvariantCulture),
                    Convert.ToInt64(reader.GetValue(4), CultureInfo.InvariantCulture),
                    Convert.ToInt32(reader.GetValue(5), CultureInfo.InvariantCulture),
                    Convert.ToInt32(reader.GetValue(6), CultureInfo.InvariantCulture),
                    warnings,
                    Convert.ToInt32(reader.GetValue(8), CultureInfo.InvariantCulture) != 0));
            }

            return samples;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> GetSampleCountAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        return await ExecuteLockedAsync(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM system_samples;";
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private async Task<T> ExecuteLockedAsync<T>(
        Func<SqliteConnection, T> action,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            return await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var connection = CreateConnection();
                return action(connection);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private SqliteConnection CreateConnection()
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            // Operations are short-lived and serialized; disabling pooling also
            // releases database file handles when a connection is disposed.
            Pooling = false
        };
        var connection = new SqliteConnection(builder.ToString());
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;";
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void InitializeSchema(SqliteConnection connection)
    {
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;";
            pragma.ExecuteNonQuery();
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = SchemaSql;
            command.ExecuteNonQuery();
        }
    }

    private static bool CheckIntegrity(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        var result = Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
    }

    private void MoveDatabaseFiles(string backupPath)
    {
        File.Move(_databasePath, backupPath);
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var source = _databasePath + suffix;
            if (File.Exists(source))
            {
                File.Move(source, backupPath + suffix);
            }
        }
    }

    private void RestoreDatabaseFiles(string backupPath)
    {
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var target = _databasePath + suffix;
            if (File.Exists(target))
            {
                File.Delete(target);
            }

            var backup = backupPath + suffix;
            if (File.Exists(backup))
            {
                File.Move(backup, target);
            }
        }

        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }

        File.Move(backupPath, _databasePath);
    }

    private static SqliteCommand CreateCommand(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static long InsertSystemSample(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SystemSnapshot snapshot)
    {
        using (var command = CreateCommand(connection, transaction,
                   "INSERT INTO system_samples (sample_timestamp, computer_name, cpu_percent, memory_used_bytes, memory_total_bytes, process_count, connection_count, warnings, is_complete) VALUES ($timestamp, $computer, $cpu, $memoryUsed, $memoryTotal, $processes, $connections, $warnings, $complete);"))
        {
            AddParameter(command, "$timestamp", TimestampText(snapshot.Timestamp));
            AddParameter(command, "$computer", snapshot.SystemInfo?.ComputerName ?? Environment.MachineName);
            AddParameter(command, "$cpu", snapshot.Cpu.LoadPercent);
            AddParameter(command, "$memoryUsed", snapshot.Memory.UsedBytes);
            AddParameter(command, "$memoryTotal", snapshot.Memory.TotalBytes);
            AddParameter(command, "$processes", snapshot.Processes.Count);
            AddParameter(command, "$connections", snapshot.Connections.Count);
            AddParameter(command, "$warnings", JsonSerializer.Serialize(snapshot.Warnings));
            var isComplete = snapshot.ProviderHealth.Count == 0 || snapshot.ProviderHealth.All(item => item.IsHealthy);
            AddParameter(command, "$complete", isComplete ? 1 : 0);
            command.ExecuteNonQuery();
        }

        using var idCommand = connection.CreateCommand();
        idCommand.Transaction = transaction;
        idCommand.CommandText = "SELECT last_insert_rowid();";
        return Convert.ToInt64(idCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void AddParameter(SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }

    private static string TimestampText(DateTime value)
    {
        return value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(SqliteTelemetryRepository));
        }
    }
}
