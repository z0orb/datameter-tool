using System.IO;
using DataMeter.Core.Engine;
using DataMeter.Core.Models;
using DataMeter.Storage;

namespace DataMeter.Tests;

public sealed class SessionAlertPersistenceTests : IDisposable
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SessionRepository _repository;

    public SessionAlertPersistenceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"datameter-alert-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _connectionFactory = new SqliteConnectionFactory(Path.Combine(_tempDir, "test.db"));
        _repository = new SessionRepository(_connectionFactory);
        _repository.Initialize();
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void RecordAlerts_PersistsAndReloadsInChronologicalOrder()
    {
        var metadata = new SessionMetadata(
            BaseTime,
            AdapterSelectionMode.AllInternetAdapters,
            null,
            "All Internet Adapters",
            AdapterKind.Wifi,
            WasMetered: true);
        var sessionId = _repository.CreateSession(metadata);

        var later = new SessionAlertRecord(
            0,
            45,
            "budget_exceeded",
            null,
            "Session usage reached 250 MB.",
            250_000_000,
            BaseTime.AddSeconds(45));
        var earlier = new SessionAlertRecord(
            0,
            12,
            "background_spike",
            "steam",
            "Steam used 12 MB in the background.",
            12_000_000,
            BaseTime.AddSeconds(12));

        _repository.RecordAlerts(sessionId, [later, earlier]);

        var report = _repository.GetSessionReport(sessionId);
        Assert.NotNull(report);
        Assert.Equal(2, report.Alerts.Count);

        Assert.Equal(12, report.Alerts[0].SecondOffset);
        Assert.Equal("background_spike", report.Alerts[0].RuleType);
        Assert.Equal("steam", report.Alerts[0].AppKey);
        Assert.Equal("Steam used 12 MB in the background.", report.Alerts[0].Message);
        Assert.Equal(12_000_000, report.Alerts[0].TriggerBytes);
        Assert.Equal(BaseTime.AddSeconds(12), report.Alerts[0].CreatedAtUtc);

        Assert.Equal(45, report.Alerts[1].SecondOffset);
        Assert.Equal("budget_exceeded", report.Alerts[1].RuleType);
        Assert.Null(report.Alerts[1].AppKey);
        Assert.Equal(250_000_000, report.Alerts[1].TriggerBytes);
    }

    [Fact]
    public void SessionStorageWriter_RecordAlert_PersistsToSqliteAndInMemoryReport()
    {
        var metadata = new SessionMetadata(
            BaseTime,
            AdapterSelectionMode.AllInternetAdapters,
            null,
            "All Internet Adapters",
            AdapterKind.UsbTethering,
            WasMetered: true);
        var alert = new AlertEvent(
            18,
            WatchdogRuleType.BackgroundUploadPingKiller,
            "dosvc",
            "Delivery Optimization",
            "Background Upload: Delivery Optimization",
            "Delivery Optimization sustained 150 KB/s background upload for 10s.",
            1_500_000,
            BaseTime.AddSeconds(18));

        using (var sqliteWriter = new SessionStorageWriter(_repository))
        {
            sqliteWriter.BeginSession(metadata);
            sqliteWriter.RecordAlert(alert);
            var sqliteReport = sqliteWriter.CompleteSession(BaseTime.AddSeconds(20), metadata);

            var persisted = Assert.Single(sqliteReport.Alerts);
            Assert.Equal("background_upload", persisted.RuleType);
            Assert.Equal("dosvc", persisted.AppKey);
            Assert.Equal(18, persisted.SecondOffset);
            Assert.Equal(1_500_000, persisted.TriggerBytes);
        }

        using (var memoryWriter = new SessionStorageWriter())
        {
            memoryWriter.BeginSession(metadata);
            memoryWriter.RecordAlert(alert);
            var memoryReport = memoryWriter.CompleteSession(BaseTime.AddSeconds(20), metadata);

            var recorded = Assert.Single(memoryReport.Alerts);
            Assert.Equal("background_upload", recorded.RuleType);
            Assert.Equal("dosvc", recorded.AppKey);
            Assert.Equal(18, recorded.SecondOffset);
        }
    }
}
