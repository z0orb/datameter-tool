using System.IO;
using DataMeter.Core.Attribution;
using DataMeter.Core.Models;
using DataMeter.Storage;

namespace DataMeter.Tests;

public sealed class SessionRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;
    private readonly SchemaMigrator _migrator;
    private readonly SessionRepository _repository;

    public SessionRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"datameter-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "test.db");
        _factory = new SqliteConnectionFactory(_dbPath);
        _migrator = new SchemaMigrator(_factory);
        _repository = new SessionRepository(_factory, _migrator, new ActionClassifier(), new SpikeDetector());
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors on Windows if a file handle is releasing.
        }
    }

    [Fact]
    public void SchemaMigrator_SetsUserVersion_EnablesWal_AndIsIdempotent()
    {
        Assert.Equal(0, _migrator.CurrentVersion);

        _migrator.Migrate();
        Assert.Equal(1, _migrator.CurrentVersion);

        // Second run should be a safe no-op.
        _migrator.Migrate();
        Assert.Equal(1, _migrator.CurrentVersion);

        using var conn = _factory.CreateOpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        var mode = cmd.ExecuteScalar()?.ToString();
        Assert.Equal("wal", mode, ignoreCase: true);
    }

    [Fact]
    public void CompleteSession_RoundTripsAppsDomainsTimelineSparseSamplesAndActions()
    {
        _repository.Initialize();

        var started = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var metadata = new SessionMetadata(
            started,
            AdapterSelectionMode.SpecificAdapter,
            "wifi-1",
            "Wi-Fi — PhoneHotspot",
            AdapterKind.Wifi,
            WasMetered: true);

        var sessionId = _repository.CreateSession(metadata);

        var domains = new List<DomainTrafficSummary>
        {
            new("v.redd.it", "Reddit Video (v.redd.it)", 6_000_000, 100_000, 12),
            new("i.redd.it", "Reddit Images (i.redd.it)", 1_000_000, 50_000, 4),
        };

        var appSummary = new AppTrafficSummary(
            AppKey: @"c:\apps\thorium.exe",
            DisplayName: "Thorium Browser",
            ExecutablePath: @"C:\Apps\thorium.exe",
            IsService: false,
            ServiceNames: [],
            RxBytes: 7_000_000,
            TxBytes: 150_000,
            RateRxBps: 0,
            RateTxBps: 0,
            PeakRxBps: 4_000_000,
            PeakTxBps: 80_000,
            TcpRxBytes: 7_000_000,
            TcpTxBytes: 150_000,
            UdpRxBytes: 0,
            UdpTxBytes: 0,
            FirstSeenSecond: 1,
            LastSeenSecond: 3,
            AllProcessesExited: false,
            Processes: [],
            ForegroundBytes: 7_150_000,
            BackgroundBytes: 0,
            TopDomains: domains);

        var ticks = new List<SecondTickSnapshot>
        {
            // Tick 1: tiny sample (500 B) should be excluded from sparse session_app_samples.
            new(
                1,
                started.AddSeconds(1),
                SessionState.Running,
                400,
                100,
                400,
                100,
                0,
                [appSummary],
                @"c:\apps\thorium.exe",
                "r/pathofexile2 - Reddit",
                [new AppSecondSample(1, @"c:\apps\thorium.exe", "Thorium Browser", false, 400, 100, 0, 0, true, "r/pathofexile2 - Reddit", domains)]),
            // Tick 2: large sample (4 MB) should be included.
            new(
                2,
                started.AddSeconds(2),
                SessionState.Running,
                4_000_000,
                80_000,
                4_000_400,
                80_100,
                0,
                [appSummary],
                @"c:\apps\thorium.exe",
                "r/pathofexile2 - Reddit",
                [new AppSecondSample(2, @"c:\apps\thorium.exe", "Thorium Browser", false, 4_000_000, 80_000, 0, 0, true, "r/pathofexile2 - Reddit", domains)]),
            // Tick 3: large sample (3 MB) should be included.
            new(
                3,
                started.AddSeconds(3),
                SessionState.Running,
                2_999_600,
                69_900,
                7_000_000,
                150_000,
                0,
                [appSummary],
                @"c:\apps\thorium.exe",
                "r/pathofexile2 - Reddit",
                [new AppSecondSample(3, @"c:\apps\thorium.exe", "Thorium Browser", false, 2_999_600, 69_900, 0, 0, true, "r/pathofexile2 - Reddit", domains)]),
        };

        _repository.FlushBatch(sessionId, ticks.Take(2).ToList());

        var attribution = new ActionClassifier().Classify(ticks);
        var ended = started.AddSeconds(3);
        _repository.CompleteSession(sessionId, ended, ticks.Skip(2).ToList(), attribution);

        var report = _repository.GetSessionReport(sessionId);
        Assert.NotNull(report);
        Assert.Equal(SessionStatus.Completed, report.Session.Status);
        Assert.Equal(3, report.Session.ActiveSeconds);
        Assert.Equal(7_000_000, report.Session.TotalRxBytes);
        Assert.Equal(150_000, report.Session.TotalTxBytes);
        Assert.Equal("Wi-Fi — PhoneHotspot", report.Session.AdapterName);
        Assert.True(report.Session.WasMetered);

        Assert.Single(report.Apps);
        Assert.Equal("Thorium Browser", report.Apps[0].DisplayName);
        Assert.Equal(2, report.Apps[0].Domains.Count);
        Assert.Equal("v.redd.it", report.Apps[0].Domains[0].Domain);

        // Timeline has all 3 seconds; sparse app samples only has seconds 2 and 3.
        Assert.Equal(3, report.Timeline.Count);
        Assert.Equal(2, report.AppSamples.Count);
        Assert.All(report.AppSamples, s => Assert.True(s.TotalBytes >= 1024));

        Assert.NotEmpty(report.TopActions);
        Assert.Equal("Thorium Browser", report.TopActions[0].DisplayName);
    }

    [Fact]
    public void RecoverInterruptedSessions_MarksActiveAsRecovered_AndPreservesData()
    {
        _repository.Initialize();

        var started = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        var sessionId = _repository.CreateSession(new SessionMetadata(
            started,
            AdapterSelectionMode.AllInternetAdapters,
            null,
            "All Internet Adapters",
            AdapterKind.Other,
            WasMetered: false));

        var app = new AppTrafficSummary(
            @"c:\windows\system32\curl.exe",
            "curl.exe",
            @"C:\Windows\System32\curl.exe",
            false,
            [],
            2_500_000,
            10_000,
            0,
            0,
            2_500_000,
            10_000,
            2_500_000,
            10_000,
            0,
            0,
            1,
            1,
            true,
            []);

        var tick = new SecondTickSnapshot(
            1,
            started.AddSeconds(1),
            SessionState.Running,
            2_500_000,
            10_000,
            2_500_000,
            10_000,
            0,
            [app],
            null,
            null,
            [new AppSecondSample(1, app.AppKey, app.DisplayName, false, 2_500_000, 10_000, 0, 0, false, null, [])]);

        _repository.FlushBatch(sessionId, [tick]);

        var recoveredAt = started.AddMinutes(5);
        var recovered = _repository.RecoverInterruptedSessions(recoveredAt);

        Assert.Single(recovered);
        Assert.Equal(sessionId, recovered[0].Id);
        Assert.Equal(SessionStatus.Recovered, recovered[0].Status);
        Assert.Equal(2_500_000, recovered[0].TotalRxBytes);
        Assert.Equal(1, recovered[0].ActiveSeconds);

        var report = _repository.GetSessionReport(sessionId);
        Assert.NotNull(report);
        Assert.Equal(SessionStatus.Recovered, report.Session.Status);
        Assert.NotEmpty(report.TopActions);
    }

    [Fact]
    public void UpdateNote_AndDeleteSession_CascadeDeletesChildRows()
    {
        _repository.Initialize();

        var sessionId = _repository.CreateSession(new SessionMetadata(
            DateTimeOffset.UtcNow,
            AdapterSelectionMode.AllInternetAdapters,
            null,
            "All Internet Adapters",
            AdapterKind.Other,
            false));

        _repository.UpdateSessionNote(sessionId, "PoE2 solo on USB tether");
        var sessions = _repository.ListSessions();
        Assert.Single(sessions);
        Assert.Equal("PoE2 solo on USB tether", sessions[0].Note);

        _repository.DeleteSession(sessionId);
        Assert.Empty(_repository.ListSessions());
        Assert.Null(_repository.GetSessionReport(sessionId));
    }
}
