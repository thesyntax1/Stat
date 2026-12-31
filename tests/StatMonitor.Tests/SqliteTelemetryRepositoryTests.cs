using System.IO;
using StatMonitor.Models;
using StatMonitor.Services;

namespace StatMonitor.Tests;

[TestClass]
public sealed class SqliteTelemetryRepositoryTests
{
    [TestMethod]
    public async Task AppendIntegrityAndRetentionWorkTogether()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"StatMonitor.Tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "telemetry.db");
        var repository = new SqliteTelemetryRepository(databasePath);

        try
        {
            await repository.InitializeAsync();
            Assert.IsTrue(await repository.CheckIntegrityAsync());

            await repository.AppendAsync(CreateSnapshot(DateTime.UtcNow.AddDays(-3)));
            Assert.AreEqual(1, await repository.GetSampleCountAsync());

            var deleted = await repository.PruneAsync(TimeSpan.FromDays(1));
            Assert.IsTrue(deleted >= 1);
            Assert.AreEqual(0, await repository.GetSampleCountAsync());

            await repository.AppendAsync(CreateSnapshot(DateTime.UtcNow));
            Assert.AreEqual(1, await repository.GetSampleCountAsync());
            Assert.IsTrue(await repository.CheckIntegrityAsync());

            var recent = await repository.LoadRecentAsync(DateTime.UtcNow.AddDays(-1), 10);
            Assert.AreEqual(1, recent.Count);
            Assert.AreEqual(25, recent[0].CpuPercent);
            Assert.AreEqual(1, recent[0].ProcessCount);
            Assert.IsTrue(recent[0].IsComplete);
        }
        finally
        {
            repository.Dispose();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [TestMethod]
    public async Task RecoveryBacksUpCorruptDatabaseAndCreatesCleanSchema()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"StatMonitor.Tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "telemetry.db");
        File.WriteAllText(databasePath, "not a sqlite database");
        var repository = new SqliteTelemetryRepository(databasePath);

        try
        {
            Assert.IsTrue(await repository.RecoverAsync());
            Assert.AreEqual(0, await repository.GetSampleCountAsync());
            Assert.IsTrue(await repository.CheckIntegrityAsync());
            Assert.AreEqual(1, Directory.GetFiles(directory, "*.bak").Length);
        }
        finally
        {
            repository.Dispose();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    private static SystemSnapshot CreateSnapshot(DateTime timestamp)
    {
        return new SystemSnapshot(
            timestamp,
            new CpuSnapshot(25, 2400, 8),
            new MemorySnapshot(1024, 4096, 3072),
            new[]
            {
                new DiskSnapshot("C:", "System", "NTFS", 1000, 400, 10, 20)
            },
            Array.Empty<SensorReading>(),
            new[]
            {
                new ProcessSnapshot("browser.exe", 42, 1.5, 1024, "Running")
            },
            Array.Empty<string>())
        {
            Networks = new[]
            {
                new NetworkSnapshot("Ethernet", 100, 50, 2, 1, 1000)
            }
        };
    }
}
