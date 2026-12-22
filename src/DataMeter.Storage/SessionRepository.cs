using System.Globalization;
using System.Text.Json;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Engine;
using DataMeter.Core.Models;
using Microsoft.Data.Sqlite;

namespace DataMeter.Storage;

public sealed class SessionRepository : ISessionRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SchemaMigrator _schemaMigrator;
    private readonly ActionClassifier _actionClassifier;
    private readonly SpikeDetector _spikeDetector;

    public SessionRepository(
        SqliteConnectionFactory connectionFactory,
        SchemaMigrator? schemaMigrator = null,
        ActionClassifier? actionClassifier = null,
        SpikeDetector? spikeDetector = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
        _schemaMigrator = schemaMigrator ?? new SchemaMigrator(connectionFactory);
        _actionClassifier = actionClassifier ?? new ActionClassifier();
        _spikeDetector = spikeDetector ?? new SpikeDetector();
    }

    public void Initialize()
    {
        _schemaMigrator.Migrate();
    }

    public long CreateSession(SessionMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        using var connection = _connectionFactory.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sessions (
                started_at_utc,
                ended_at_utc,
                active_seconds,
                adapter_mode,
                adapter_id,
                adapter_name,
                adapter_kind,
                was_metered,
                total_rx_bytes,
                total_tx_bytes,
                status,
                note
            ) VALUES (
                $started_at_utc,
                NULL,
                0,
                $adapter_mode,
                $adapter_id,
                $adapter_name,
                $adapter_kind,
                $was_metered,
                0,
                0,
                $status,
                ''
            );
            SELECT last_insert_rowid();
            """;

        command.Parameters.AddWithValue("$started_at_utc", FormatTimestamp(metadata.StartedAtUtc));
        command.Parameters.AddWithValue("$adapter_mode", FormatAdapterMode(metadata.AdapterMode));
        command.Parameters.AddWithValue("$adapter_id", (object?)metadata.AdapterId ?? DBNull.Value);
        command.Parameters.AddWithValue("$adapter_name", metadata.AdapterName);
        command.Parameters.AddWithValue("$adapter_kind", FormatAdapterKind(metadata.AdapterKind));
        command.Parameters.AddWithValue("$was_metered", metadata.WasMetered ? 1 : 0);
        command.Parameters.AddWithValue("$status", FormatStatus(SessionStatus.Active));

        var id = command.ExecuteScalar();
        return Convert.ToInt64(id, CultureInfo.InvariantCulture);
    }

    public void FlushBatch(long sessionId, IReadOnlyList<SecondTickSnapshot> ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        if (ticks.Count == 0)
        {
            return;
        }

        using var connection = _connectionFactory.CreateOpenConnection();
        using var tx = connection.BeginTransaction();
        FlushTicksInTransaction(connection, tx, sessionId, ticks);
        tx.Commit();
    }

    public void CompleteSession(
        long sessionId,
        DateTimeOffset endedAtUtc,
        IReadOnlyList<SecondTickSnapshot> remainingTicks,
        AttributionReport attribution)
    {
        ArgumentNullException.ThrowIfNull(remainingTicks);
        ArgumentNullException.ThrowIfNull(attribution);

        using var connection = _connectionFactory.CreateOpenConnection();
        using var tx = connection.BeginTransaction();

        if (remainingTicks.Count > 0)
        {
            FlushTicksInTransaction(connection, tx, sessionId, remainingTicks);
        }

        ReplaceActionsInTransaction(connection, tx, sessionId, attribution.TopActions);

        using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.Transaction = tx;
            updateCmd.CommandText = """
                UPDATE sessions
                SET ended_at_utc = $ended_at_utc,
                    status = $status
                WHERE id = $id;
                """;
            updateCmd.Parameters.AddWithValue("$ended_at_utc", FormatTimestamp(endedAtUtc));
            updateCmd.Parameters.AddWithValue("$status", FormatStatus(SessionStatus.Completed));
            updateCmd.Parameters.AddWithValue("$id", sessionId);
            updateCmd.ExecuteNonQuery();
        }

        tx.Commit();

        try
        {
            using var checkpointCmd = connection.CreateCommand();
            checkpointCmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            checkpointCmd.ExecuteNonQuery();
        }
        catch (SqliteException)
        {
            // Best-effort checkpoint; SQLite will auto-checkpoint when readers finish.
        }
    }

    public IReadOnlyList<SessionRecord> RecoverInterruptedSessions(DateTimeOffset recoveredAtUtc)
    {
        var recoveredIds = new List<long>();

        using (var connection = _connectionFactory.CreateOpenConnection())
        {
            using (var queryCmd = connection.CreateCommand())
            {
                queryCmd.CommandText = "SELECT id FROM sessions WHERE status = 'active' ORDER BY id ASC;";
                using var reader = queryCmd.ExecuteReader();
                while (reader.Read())
                {
                    recoveredIds.Add(reader.GetInt64(0));
                }
            }

            if (recoveredIds.Count == 0)
            {
                return [];
            }

            foreach (var sessionId in recoveredIds)
            {
                using var tx = connection.BeginTransaction();

                var (maxSec, sumRx, sumTx) = ReadRecoveredTotals(connection, tx, sessionId);

                using (var updateCmd = connection.CreateCommand())
                {
                    updateCmd.Transaction = tx;
                    updateCmd.CommandText = """
                        UPDATE sessions
                        SET ended_at_utc = COALESCE(ended_at_utc, $ended_at_utc),
                            active_seconds = MAX(active_seconds, $active_seconds),
                            total_rx_bytes = MAX(total_rx_bytes, $total_rx_bytes),
                            total_tx_bytes = MAX(total_tx_bytes, $total_tx_bytes),
                            status = $status
                        WHERE id = $id;
                        """;
                    updateCmd.Parameters.AddWithValue("$ended_at_utc", FormatTimestamp(recoveredAtUtc));
                    updateCmd.Parameters.AddWithValue("$active_seconds", maxSec);
                    updateCmd.Parameters.AddWithValue("$total_rx_bytes", sumRx);
                    updateCmd.Parameters.AddWithValue("$total_tx_bytes", sumTx);
                    updateCmd.Parameters.AddWithValue("$status", FormatStatus(SessionStatus.Recovered));
                    updateCmd.Parameters.AddWithValue("$id", sessionId);
                    updateCmd.ExecuteNonQuery();
                }

                var actionCount = CountActions(connection, tx, sessionId);
                if (actionCount == 0)
                {
                    var apps = LoadApps(connection, tx, sessionId);
                    var timeline = LoadTimeline(connection, tx, sessionId);
                    var samples = LoadAppSamples(connection, tx, sessionId);
                    var reconstructedTicks = ReconstructTicks(timeline, samples, apps);
                    var attribution = _actionClassifier.Classify(reconstructedTicks);
                    if (attribution.TopActions.Count > 0)
                    {
                        ReplaceActionsInTransaction(connection, tx, sessionId, attribution.TopActions);
                    }
                }

                tx.Commit();
            }
        }

        var recovered = new List<SessionRecord>(recoveredIds.Count);
        foreach (var sessionId in recoveredIds)
        {
            var record = GetSessionRecord(sessionId);
            if (record is not null)
            {
                recovered.Add(record);
            }
        }

        return recovered;
    }

    public void UpdateSessionNote(long sessionId, string note)
    {
        using var connection = _connectionFactory.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE sessions SET note = $note WHERE id = $id;";
        command.Parameters.AddWithValue("$note", note ?? string.Empty);
        command.Parameters.AddWithValue("$id", sessionId);
        command.ExecuteNonQuery();
    }

    public void RecordAlerts(long sessionId, IReadOnlyList<SessionAlertRecord> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        if (alerts.Count == 0)
        {
            return;
        }

        using var connection = _connectionFactory.CreateOpenConnection();
        using var tx = connection.BeginTransaction();

        using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO session_alerts (
                    session_id,
                    second_offset,
                    rule_type,
                    app_key,
                    message,
                    trigger_bytes,
                    created_at_utc
                ) VALUES (
                    $session_id,
                    $second_offset,
                    $rule_type,
                    $app_key,
                    $message,
                    $trigger_bytes,
                    $created_at_utc
                );
                """;

            var pSessionId = command.Parameters.Add("$session_id", SqliteType.Integer);
            var pSecondOffset = command.Parameters.Add("$second_offset", SqliteType.Integer);
            var pRuleType = command.Parameters.Add("$rule_type", SqliteType.Text);
            var pAppKey = command.Parameters.Add("$app_key", SqliteType.Text);
            var pMessage = command.Parameters.Add("$message", SqliteType.Text);
            var pTriggerBytes = command.Parameters.Add("$trigger_bytes", SqliteType.Integer);
            var pCreatedAt = command.Parameters.Add("$created_at_utc", SqliteType.Text);

            foreach (var alert in alerts)
            {
                pSessionId.Value = sessionId;
                pSecondOffset.Value = alert.SecondOffset;
                pRuleType.Value = alert.RuleType;
                pAppKey.Value = (object?)alert.AppKey ?? DBNull.Value;
                pMessage.Value = alert.Message;
                pTriggerBytes.Value = alert.TriggerBytes;
                pCreatedAt.Value = FormatTimestamp(alert.CreatedAtUtc);
                command.ExecuteNonQuery();
            }
        }

        tx.Commit();
    }

    public SessionReport? GetSessionReport(long sessionId)
    {
        using var connection = _connectionFactory.CreateOpenConnection();
        using var tx = connection.BeginTransaction();

        var session = LoadSessionRecord(connection, tx, sessionId);
        if (session is null)
        {
            return null;
        }

        var apps = LoadApps(connection, tx, sessionId);
        var timeline = LoadTimeline(connection, tx, sessionId);
        var samples = LoadAppSamples(connection, tx, sessionId);
        var actions = LoadActions(connection, tx, sessionId);
        var alerts = LoadAlerts(connection, tx, sessionId);

        var reconstructedTicks = ReconstructTicks(timeline, samples, apps);
        var spikes = _spikeDetector.Detect(reconstructedTicks);

        var topAppName = apps.Count > 0 ? apps[0].DisplayName : null;
        session = session with { TopAppName = topAppName };

        return new SessionReport(session, apps, timeline, samples, actions, spikes, alerts);
    }

    public IReadOnlyList<SessionRecord> ListSessions()
    {
        using var connection = _connectionFactory.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                s.id,
                s.started_at_utc,
                s.ended_at_utc,
                s.active_seconds,
                s.adapter_mode,
                s.adapter_id,
                s.adapter_name,
                s.adapter_kind,
                s.was_metered,
                s.total_rx_bytes,
                s.total_tx_bytes,
                s.status,
                s.note,
                (
                    SELECT sa.display_name
                    FROM session_apps sa
                    WHERE sa.session_id = s.id
                    ORDER BY (sa.rx_bytes + sa.tx_bytes) DESC
                    LIMIT 1
                ) AS top_app_name
            FROM sessions s
            ORDER BY s.started_at_utc DESC, s.id DESC;
            """;

        var list = new List<SessionRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadSessionRecord(reader, includeTopApp: true));
        }

        return list;
    }

    public void DeleteSession(long sessionId)
    {
        using var connection = _connectionFactory.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM sessions WHERE id = $id;";
        command.Parameters.AddWithValue("$id", sessionId);
        command.ExecuteNonQuery();
    }

    public long GetDatabaseSizeBytes()
    {
        var basePath = _connectionFactory.DatabasePath;
        long total = 0;
        total += GetFileLengthOrZero(basePath);
        total += GetFileLengthOrZero(basePath + "-wal");
        total += GetFileLengthOrZero(basePath + "-shm");
        return total;
    }

    public void DeleteAllSessions()
    {
        using var connection = _connectionFactory.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM sessions;
            PRAGMA wal_checkpoint(TRUNCATE);
            """;
        command.ExecuteNonQuery();
    }

    public void Vacuum()
    {
        using var connection = _connectionFactory.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA wal_checkpoint(TRUNCATE);
            VACUUM;
            """;
        command.ExecuteNonQuery();
    }

    private static long GetFileLengthOrZero(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private static void FlushTicksInTransaction(
        SqliteConnection connection,
        SqliteTransaction tx,
        long sessionId,
        IReadOnlyList<SecondTickSnapshot> ticks)
    {
        using (var timelineCmd = connection.CreateCommand())
        {
            timelineCmd.Transaction = tx;
            timelineCmd.CommandText = """
                INSERT OR REPLACE INTO session_timeline (
                    session_id,
                    second_offset,
                    rx_bytes,
                    tx_bytes,
                    top_app_key,
                    foreground_app_key,
                    foreground_title
                ) VALUES (
                    $session_id,
                    $second_offset,
                    $rx_bytes,
                    $tx_bytes,
                    $top_app_key,
                    $foreground_app_key,
                    $foreground_title
                );
                """;

            var pSessionId = timelineCmd.Parameters.Add("$session_id", SqliteType.Integer);
            var pSecond = timelineCmd.Parameters.Add("$second_offset", SqliteType.Integer);
            var pRx = timelineCmd.Parameters.Add("$rx_bytes", SqliteType.Integer);
            var pTx = timelineCmd.Parameters.Add("$tx_bytes", SqliteType.Integer);
            var pTopApp = timelineCmd.Parameters.Add("$top_app_key", SqliteType.Text);
            var pFgApp = timelineCmd.Parameters.Add("$foreground_app_key", SqliteType.Text);
            var pFgTitle = timelineCmd.Parameters.Add("$foreground_title", SqliteType.Text);

            pSessionId.Value = sessionId;

            foreach (var tick in ticks)
            {
                string? topAppKey = null;
                if (tick.AppSamples is { Count: > 0 })
                {
                    topAppKey = tick.AppSamples[0].AppKey;
                }
                else if (tick.Apps.Count > 0)
                {
                    topAppKey = tick.Apps[0].AppKey;
                }

                pSecond.Value = tick.SecondOffset;
                pRx.Value = tick.TickRxBytes;
                pTx.Value = tick.TickTxBytes;
                pTopApp.Value = (object?)topAppKey ?? DBNull.Value;
                pFgApp.Value = (object?)tick.ForegroundAppKey ?? DBNull.Value;
                pFgTitle.Value = (object?)tick.ForegroundWindowTitle ?? DBNull.Value;
                timelineCmd.ExecuteNonQuery();
            }
        }

        using (var sampleCmd = connection.CreateCommand())
        {
            sampleCmd.Transaction = tx;
            sampleCmd.CommandText = """
                INSERT OR REPLACE INTO session_app_samples (
                    session_id,
                    second_offset,
                    app_key,
                    rx_bytes,
                    tx_bytes,
                    udp_bytes,
                    tcp_bytes
                ) VALUES (
                    $session_id,
                    $second_offset,
                    $app_key,
                    $rx_bytes,
                    $tx_bytes,
                    $udp_bytes,
                    $tcp_bytes
                );
                """;

            var pSessionId = sampleCmd.Parameters.Add("$session_id", SqliteType.Integer);
            var pSecond = sampleCmd.Parameters.Add("$second_offset", SqliteType.Integer);
            var pAppKey = sampleCmd.Parameters.Add("$app_key", SqliteType.Text);
            var pRx = sampleCmd.Parameters.Add("$rx_bytes", SqliteType.Integer);
            var pTx = sampleCmd.Parameters.Add("$tx_bytes", SqliteType.Integer);
            var pUdp = sampleCmd.Parameters.Add("$udp_bytes", SqliteType.Integer);
            var pTcp = sampleCmd.Parameters.Add("$tcp_bytes", SqliteType.Integer);

            pSessionId.Value = sessionId;

            foreach (var tick in ticks)
            {
                if (tick.AppSamples is null)
                {
                    continue;
                }

                foreach (var sample in tick.AppSamples)
                {
                    if (sample.TotalBytes < SessionStorageWriter.SparseSampleMinBytes)
                    {
                        continue;
                    }

                    pSecond.Value = tick.SecondOffset;
                    pAppKey.Value = sample.AppKey;
                    pRx.Value = sample.RxBytes;
                    pTx.Value = sample.TxBytes;
                    pUdp.Value = sample.UdpRxBytes + sample.UdpTxBytes;
                    pTcp.Value = sample.TcpRxBytes + sample.TcpTxBytes;
                    sampleCmd.ExecuteNonQuery();
                }
            }
        }

        var latest = ticks[^1];
        if (latest.Apps.Count > 0)
        {
            using var appCmd = connection.CreateCommand();
            appCmd.Transaction = tx;
            appCmd.CommandText = """
                INSERT INTO session_apps (
                    session_id,
                    app_key,
                    display_name,
                    exe_path,
                    is_service,
                    service_names,
                    rx_bytes,
                    tx_bytes,
                    peak_rx_bps,
                    peak_tx_bps,
                    tcp_rx_bytes,
                    tcp_tx_bytes,
                    udp_rx_bytes,
                    udp_tx_bytes,
                    foreground_bytes,
                    background_bytes,
                    first_seen_sec,
                    last_seen_sec,
                    exited
                ) VALUES (
                    $session_id,
                    $app_key,
                    $display_name,
                    $exe_path,
                    $is_service,
                    $service_names,
                    $rx_bytes,
                    $tx_bytes,
                    $peak_rx_bps,
                    $peak_tx_bps,
                    $tcp_rx_bytes,
                    $tcp_tx_bytes,
                    $udp_rx_bytes,
                    $udp_tx_bytes,
                    $foreground_bytes,
                    $background_bytes,
                    $first_seen_sec,
                    $last_seen_sec,
                    $exited
                )
                ON CONFLICT(session_id, app_key) DO UPDATE SET
                    display_name = excluded.display_name,
                    exe_path = excluded.exe_path,
                    is_service = excluded.is_service,
                    service_names = excluded.service_names,
                    rx_bytes = excluded.rx_bytes,
                    tx_bytes = excluded.tx_bytes,
                    peak_rx_bps = excluded.peak_rx_bps,
                    peak_tx_bps = excluded.peak_tx_bps,
                    tcp_rx_bytes = excluded.tcp_rx_bytes,
                    tcp_tx_bytes = excluded.tcp_tx_bytes,
                    udp_rx_bytes = excluded.udp_rx_bytes,
                    udp_tx_bytes = excluded.udp_tx_bytes,
                    foreground_bytes = excluded.foreground_bytes,
                    background_bytes = excluded.background_bytes,
                    first_seen_sec = excluded.first_seen_sec,
                    last_seen_sec = excluded.last_seen_sec,
                    exited = excluded.exited;
                """;

            using var domainCmd = connection.CreateCommand();
            domainCmd.Transaction = tx;
            domainCmd.CommandText = """
                INSERT INTO session_app_domains (
                    session_id,
                    app_key,
                    domain,
                    rx_bytes,
                    tx_bytes,
                    hit_count
                ) VALUES (
                    $session_id,
                    $app_key,
                    $domain,
                    $rx_bytes,
                    $tx_bytes,
                    $hit_count
                )
                ON CONFLICT(session_id, app_key, domain) DO UPDATE SET
                    rx_bytes = excluded.rx_bytes,
                    tx_bytes = excluded.tx_bytes,
                    hit_count = excluded.hit_count;
                """;

            var pAppSession = appCmd.Parameters.Add("$session_id", SqliteType.Integer);
            var pAppKey = appCmd.Parameters.Add("$app_key", SqliteType.Text);
            var pDisplay = appCmd.Parameters.Add("$display_name", SqliteType.Text);
            var pExe = appCmd.Parameters.Add("$exe_path", SqliteType.Text);
            var pIsService = appCmd.Parameters.Add("$is_service", SqliteType.Integer);
            var pServiceNames = appCmd.Parameters.Add("$service_names", SqliteType.Text);
            var pRx = appCmd.Parameters.Add("$rx_bytes", SqliteType.Integer);
            var pTx = appCmd.Parameters.Add("$tx_bytes", SqliteType.Integer);
            var pPeakRx = appCmd.Parameters.Add("$peak_rx_bps", SqliteType.Integer);
            var pPeakTx = appCmd.Parameters.Add("$peak_tx_bps", SqliteType.Integer);
            var pTcpRx = appCmd.Parameters.Add("$tcp_rx_bytes", SqliteType.Integer);
            var pTcpTx = appCmd.Parameters.Add("$tcp_tx_bytes", SqliteType.Integer);
            var pUdpRx = appCmd.Parameters.Add("$udp_rx_bytes", SqliteType.Integer);
            var pUdpTx = appCmd.Parameters.Add("$udp_tx_bytes", SqliteType.Integer);
            var pFgBytes = appCmd.Parameters.Add("$foreground_bytes", SqliteType.Integer);
            var pBgBytes = appCmd.Parameters.Add("$background_bytes", SqliteType.Integer);
            var pFirstSeen = appCmd.Parameters.Add("$first_seen_sec", SqliteType.Integer);
            var pLastSeen = appCmd.Parameters.Add("$last_seen_sec", SqliteType.Integer);
            var pExited = appCmd.Parameters.Add("$exited", SqliteType.Integer);

            var pDomSession = domainCmd.Parameters.Add("$session_id", SqliteType.Integer);
            var pDomAppKey = domainCmd.Parameters.Add("$app_key", SqliteType.Text);
            var pDomName = domainCmd.Parameters.Add("$domain", SqliteType.Text);
            var pDomRx = domainCmd.Parameters.Add("$rx_bytes", SqliteType.Integer);
            var pDomTx = domainCmd.Parameters.Add("$tx_bytes", SqliteType.Integer);
            var pDomHits = domainCmd.Parameters.Add("$hit_count", SqliteType.Integer);

            pAppSession.Value = sessionId;
            pDomSession.Value = sessionId;

            foreach (var app in latest.Apps)
            {
                pAppKey.Value = app.AppKey;
                pDisplay.Value = app.DisplayName;
                pExe.Value = app.ExecutablePath ?? string.Empty;
                pIsService.Value = app.IsService ? 1 : 0;
                pServiceNames.Value = app.ServiceNames.Count > 0
                    ? string.Join(";", app.ServiceNames)
                    : DBNull.Value;
                pRx.Value = app.RxBytes;
                pTx.Value = app.TxBytes;
                pPeakRx.Value = app.PeakRxBps;
                pPeakTx.Value = app.PeakTxBps;
                pTcpRx.Value = app.TcpRxBytes;
                pTcpTx.Value = app.TcpTxBytes;
                pUdpRx.Value = app.UdpRxBytes;
                pUdpTx.Value = app.UdpTxBytes;
                pFgBytes.Value = app.ForegroundBytes;
                pBgBytes.Value = app.BackgroundBytes;
                pFirstSeen.Value = app.FirstSeenSecond;
                pLastSeen.Value = app.LastSeenSecond;
                pExited.Value = app.AllProcessesExited ? 1 : 0;
                appCmd.ExecuteNonQuery();

                foreach (var domain in app.Domains)
                {
                    pDomAppKey.Value = app.AppKey;
                    pDomName.Value = domain.Domain;
                    pDomRx.Value = domain.RxBytes;
                    pDomTx.Value = domain.TxBytes;
                    pDomHits.Value = domain.HitCount;
                    domainCmd.ExecuteNonQuery();
                }
            }
        }

        using (var sessionCmd = connection.CreateCommand())
        {
            sessionCmd.Transaction = tx;
            sessionCmd.CommandText = """
                UPDATE sessions
                SET active_seconds = $active_seconds,
                    total_rx_bytes = $total_rx_bytes,
                    total_tx_bytes = $total_tx_bytes
                WHERE id = $id;
                """;
            sessionCmd.Parameters.AddWithValue("$active_seconds", latest.SecondOffset);
            sessionCmd.Parameters.AddWithValue("$total_rx_bytes", latest.CumulativeRxBytes);
            sessionCmd.Parameters.AddWithValue("$total_tx_bytes", latest.CumulativeTxBytes);
            sessionCmd.Parameters.AddWithValue("$id", sessionId);
            sessionCmd.ExecuteNonQuery();
        }
    }

    private static void ReplaceActionsInTransaction(
        SqliteConnection connection,
        SqliteTransaction tx,
        long sessionId,
        IReadOnlyList<ActionSegment> actions)
    {
        using (var deleteCmd = connection.CreateCommand())
        {
            deleteCmd.Transaction = tx;
            deleteCmd.CommandText = "DELETE FROM session_actions WHERE session_id = $session_id;";
            deleteCmd.Parameters.AddWithValue("$session_id", sessionId);
            deleteCmd.ExecuteNonQuery();
        }

        if (actions.Count == 0)
        {
            return;
        }

        using var insertCmd = connection.CreateCommand();
        insertCmd.Transaction = tx;
        insertCmd.CommandText = """
            INSERT INTO session_actions (
                session_id,
                app_key,
                display_name,
                category,
                summary_label,
                window_context,
                top_domains,
                start_sec,
                end_sec,
                rx_bytes,
                tx_bytes,
                avg_bps,
                peak_bps,
                udp_ratio,
                foreground_ratio,
                confidence
            ) VALUES (
                $session_id,
                $app_key,
                $display_name,
                $category,
                $summary_label,
                $window_context,
                $top_domains,
                $start_sec,
                $end_sec,
                $rx_bytes,
                $tx_bytes,
                $avg_bps,
                $peak_bps,
                $udp_ratio,
                $foreground_ratio,
                $confidence
            );
            """;

        var pSessionId = insertCmd.Parameters.Add("$session_id", SqliteType.Integer);
        var pAppKey = insertCmd.Parameters.Add("$app_key", SqliteType.Text);
        var pDisplay = insertCmd.Parameters.Add("$display_name", SqliteType.Text);
        var pCategory = insertCmd.Parameters.Add("$category", SqliteType.Text);
        var pSummary = insertCmd.Parameters.Add("$summary_label", SqliteType.Text);
        var pContext = insertCmd.Parameters.Add("$window_context", SqliteType.Text);
        var pDomains = insertCmd.Parameters.Add("$top_domains", SqliteType.Text);
        var pStart = insertCmd.Parameters.Add("$start_sec", SqliteType.Integer);
        var pEnd = insertCmd.Parameters.Add("$end_sec", SqliteType.Integer);
        var pRx = insertCmd.Parameters.Add("$rx_bytes", SqliteType.Integer);
        var pTx = insertCmd.Parameters.Add("$tx_bytes", SqliteType.Integer);
        var pAvg = insertCmd.Parameters.Add("$avg_bps", SqliteType.Integer);
        var pPeak = insertCmd.Parameters.Add("$peak_bps", SqliteType.Integer);
        var pUdp = insertCmd.Parameters.Add("$udp_ratio", SqliteType.Real);
        var pFg = insertCmd.Parameters.Add("$foreground_ratio", SqliteType.Real);
        var pConf = insertCmd.Parameters.Add("$confidence", SqliteType.Text);

        pSessionId.Value = sessionId;

        foreach (var action in actions)
        {
            var domainsPayload = action.TopDomains
                .Select(static d => new SerializedDomain(d.Domain, d.DisplayLabel, d.RxBytes, d.TxBytes, d.HitCount))
                .ToList();

            pAppKey.Value = action.AppKey;
            pDisplay.Value = action.DisplayName;
            pCategory.Value = action.Category.ToString();
            pSummary.Value = action.SummaryLabel;
            pContext.Value = (object?)action.WindowContext ?? DBNull.Value;
            pDomains.Value = JsonSerializer.Serialize(domainsPayload, JsonOptions);
            pStart.Value = action.StartSecond;
            pEnd.Value = action.EndSecond;
            pRx.Value = action.RxBytes;
            pTx.Value = action.TxBytes;
            pAvg.Value = action.AvgBps;
            pPeak.Value = action.PeakBps;
            pUdp.Value = action.UdpRatio;
            pFg.Value = action.ForegroundRatio;
            pConf.Value = action.Confidence.ToString();
            insertCmd.ExecuteNonQuery();
        }
    }

    private SessionRecord? GetSessionRecord(long sessionId)
    {
        using var connection = _connectionFactory.CreateOpenConnection();
        using var tx = connection.BeginTransaction();
        return LoadSessionRecord(connection, tx, sessionId);
    }

    private static SessionRecord? LoadSessionRecord(SqliteConnection connection, SqliteTransaction tx, long sessionId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT
                id,
                started_at_utc,
                ended_at_utc,
                active_seconds,
                adapter_mode,
                adapter_id,
                adapter_name,
                adapter_kind,
                was_metered,
                total_rx_bytes,
                total_tx_bytes,
                status,
                note
            FROM sessions
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", sessionId);

        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadSessionRecord(reader, includeTopApp: false) : null;
    }

    private static (int MaxSecond, long SumRx, long SumTx) ReadRecoveredTotals(
        SqliteConnection connection,
        SqliteTransaction tx,
        long sessionId)
    {
        int maxSec = 0;
        long timelineRx = 0;
        long timelineTx = 0;

        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT COALESCE(MAX(second_offset), 0), COALESCE(SUM(rx_bytes), 0), COALESCE(SUM(tx_bytes), 0)
                FROM session_timeline
                WHERE session_id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", sessionId);
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                maxSec = reader.GetInt32(0);
                timelineRx = reader.GetInt64(1);
                timelineTx = reader.GetInt64(2);
            }
        }

        long appsRx = 0;
        long appsTx = 0;
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT COALESCE(SUM(rx_bytes), 0), COALESCE(SUM(tx_bytes), 0)
                FROM session_apps
                WHERE session_id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", sessionId);
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                appsRx = reader.GetInt64(0);
                appsTx = reader.GetInt64(1);
            }
        }

        return (maxSec, Math.Max(timelineRx, appsRx), Math.Max(timelineTx, appsTx));
    }

    private static int CountActions(SqliteConnection connection, SqliteTransaction tx, long sessionId)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COUNT(*) FROM session_actions WHERE session_id = $id;";
        cmd.Parameters.AddWithValue("$id", sessionId);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static List<AppTrafficSummary> LoadApps(SqliteConnection connection, SqliteTransaction tx, long sessionId)
    {
        var domainsByApp = new Dictionary<string, List<DomainTrafficSummary>>(StringComparer.OrdinalIgnoreCase);
        using (var domainCmd = connection.CreateCommand())
        {
            domainCmd.Transaction = tx;
            domainCmd.CommandText = """
                SELECT app_key, domain, rx_bytes, tx_bytes, hit_count
                FROM session_app_domains
                WHERE session_id = $id
                ORDER BY (rx_bytes + tx_bytes) DESC, domain ASC;
                """;
            domainCmd.Parameters.AddWithValue("$id", sessionId);

            using var reader = domainCmd.ExecuteReader();
            while (reader.Read())
            {
                var appKey = reader.GetString(0);
                var domain = reader.GetString(1);
                var rx = reader.GetInt64(2);
                var txBytes = reader.GetInt64(3);
                var hits = reader.GetInt32(4);

                if (!domainsByApp.TryGetValue(appKey, out var list))
                {
                    list = [];
                    domainsByApp[appKey] = list;
                }

                list.Add(new DomainTrafficSummary(
                    domain,
                    DomainNormalizer.FormatDisplayLabel(domain),
                    rx,
                    txBytes,
                    hits));
            }
        }

        var apps = new List<AppTrafficSummary>();
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT
                    app_key,
                    display_name,
                    exe_path,
                    is_service,
                    service_names,
                    rx_bytes,
                    tx_bytes,
                    peak_rx_bps,
                    peak_tx_bps,
                    tcp_rx_bytes,
                    tcp_tx_bytes,
                    udp_rx_bytes,
                    udp_tx_bytes,
                    foreground_bytes,
                    background_bytes,
                    first_seen_sec,
                    last_seen_sec,
                    exited
                FROM session_apps
                WHERE session_id = $id
                ORDER BY (rx_bytes + tx_bytes) DESC, display_name ASC;
                """;
            cmd.Parameters.AddWithValue("$id", sessionId);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var appKey = reader.GetString(0);
                var serviceNamesRaw = reader.IsDBNull(4) ? null : reader.GetString(4);
                var serviceNames = string.IsNullOrEmpty(serviceNamesRaw)
                    ? []
                    : serviceNamesRaw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                domainsByApp.TryGetValue(appKey, out var domains);

                apps.Add(new AppTrafficSummary(
                    AppKey: appKey,
                    DisplayName: reader.GetString(1),
                    ExecutablePath: reader.GetString(2),
                    IsService: reader.GetInt32(3) != 0,
                    ServiceNames: serviceNames,
                    RxBytes: reader.GetInt64(5),
                    TxBytes: reader.GetInt64(6),
                    RateRxBps: 0,
                    RateTxBps: 0,
                    PeakRxBps: reader.GetInt64(7),
                    PeakTxBps: reader.GetInt64(8),
                    TcpRxBytes: reader.GetInt64(9),
                    TcpTxBytes: reader.GetInt64(10),
                    UdpRxBytes: reader.GetInt64(11),
                    UdpTxBytes: reader.GetInt64(12),
                    FirstSeenSecond: reader.GetInt32(15),
                    LastSeenSecond: reader.GetInt32(16),
                    AllProcessesExited: reader.GetInt32(17) != 0,
                    Processes: [],
                    ForegroundBytes: reader.GetInt64(13),
                    BackgroundBytes: reader.GetInt64(14),
                    TopDomains: domains ?? []));
            }
        }

        return apps;
    }

    private static List<SessionTimelineEntry> LoadTimeline(SqliteConnection connection, SqliteTransaction tx, long sessionId)
    {
        var entries = new List<SessionTimelineEntry>();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT second_offset, rx_bytes, tx_bytes, top_app_key, foreground_app_key, foreground_title
            FROM session_timeline
            WHERE session_id = $id
            ORDER BY second_offset ASC;
            """;
        cmd.Parameters.AddWithValue("$id", sessionId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            entries.Add(new SessionTimelineEntry(
                SecondOffset: reader.GetInt32(0),
                RxBytes: reader.GetInt64(1),
                TxBytes: reader.GetInt64(2),
                TopAppKey: reader.IsDBNull(3) ? null : reader.GetString(3),
                ForegroundAppKey: reader.IsDBNull(4) ? null : reader.GetString(4),
                ForegroundTitle: reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return entries;
    }

    private static List<SessionAppSampleRecord> LoadAppSamples(SqliteConnection connection, SqliteTransaction tx, long sessionId)
    {
        var samples = new List<SessionAppSampleRecord>();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT second_offset, app_key, rx_bytes, tx_bytes, udp_bytes, tcp_bytes
            FROM session_app_samples
            WHERE session_id = $id
            ORDER BY second_offset ASC, (rx_bytes + tx_bytes) DESC;
            """;
        cmd.Parameters.AddWithValue("$id", sessionId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            samples.Add(new SessionAppSampleRecord(
                SecondOffset: reader.GetInt32(0),
                AppKey: reader.GetString(1),
                RxBytes: reader.GetInt64(2),
                TxBytes: reader.GetInt64(3),
                UdpBytes: reader.GetInt64(4),
                TcpBytes: reader.GetInt64(5)));
        }

        return samples;
    }

    private static List<ActionSegment> LoadActions(SqliteConnection connection, SqliteTransaction tx, long sessionId)
    {
        var actions = new List<ActionSegment>();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT
                app_key,
                display_name,
                category,
                summary_label,
                window_context,
                top_domains,
                start_sec,
                end_sec,
                rx_bytes,
                tx_bytes,
                avg_bps,
                peak_bps,
                udp_ratio,
                foreground_ratio,
                confidence
            FROM session_actions
            WHERE session_id = $id
            ORDER BY (rx_bytes + tx_bytes) DESC, start_sec ASC;
            """;
        cmd.Parameters.AddWithValue("$id", sessionId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var categoryText = reader.GetString(2);
            var confidenceText = reader.GetString(14);
            var domainsJson = reader.GetString(5);

            var category = Enum.TryParse<ActionCategory>(categoryText, true, out var parsedCategory)
                ? parsedCategory
                : ActionCategory.BackgroundIdleTelemetry;
            var confidence = Enum.TryParse<AttributionConfidence>(confidenceText, true, out var parsedConfidence)
                ? parsedConfidence
                : AttributionConfidence.Low;

            var topDomains = DeserializeDomains(domainsJson);

            actions.Add(new ActionSegment(
                AppKey: reader.GetString(0),
                DisplayName: reader.GetString(1),
                Category: category,
                SummaryLabel: reader.GetString(3),
                WindowContext: reader.IsDBNull(4) ? null : reader.GetString(4),
                TopDomains: topDomains,
                StartSecond: reader.GetInt32(6),
                EndSecond: reader.GetInt32(7),
                RxBytes: reader.GetInt64(8),
                TxBytes: reader.GetInt64(9),
                AvgBps: reader.GetInt64(10),
                PeakBps: reader.GetInt64(11),
                UdpRatio: reader.GetDouble(12),
                ForegroundRatio: reader.GetDouble(13),
                Confidence: confidence));
        }

        return actions;
    }

    private static List<SessionAlertRecord> LoadAlerts(SqliteConnection connection, SqliteTransaction tx, long sessionId)
    {
        var alerts = new List<SessionAlertRecord>();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT id, second_offset, rule_type, app_key, message, trigger_bytes, created_at_utc
            FROM session_alerts
            WHERE session_id = $id
            ORDER BY second_offset ASC, id ASC;
            """;
        cmd.Parameters.AddWithValue("$id", sessionId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            alerts.Add(new SessionAlertRecord(
                Id: reader.GetInt64(0),
                SecondOffset: reader.GetInt32(1),
                RuleType: reader.GetString(2),
                AppKey: reader.IsDBNull(3) ? null : reader.GetString(3),
                Message: reader.GetString(4),
                TriggerBytes: reader.GetInt64(5),
                CreatedAtUtc: ParseTimestamp(reader.GetString(6))));
        }

        return alerts;
    }

    private static List<SecondTickSnapshot> ReconstructTicks(
        IReadOnlyList<SessionTimelineEntry> timeline,
        IReadOnlyList<SessionAppSampleRecord> samples,
        IReadOnlyList<AppTrafficSummary> apps)
    {
        if (timeline.Count == 0)
        {
            return [];
        }

        var appsByKey = apps.ToDictionary(static a => a.AppKey, StringComparer.OrdinalIgnoreCase);
        var samplesBySecond = samples
            .GroupBy(static s => s.SecondOffset)
            .ToDictionary(static g => g.Key, static g => g.ToList());

        var ticks = new List<SecondTickSnapshot>(timeline.Count);
        long cumulativeRx = 0;
        long cumulativeTx = 0;

        foreach (var entry in timeline)
        {
            cumulativeRx += entry.RxBytes;
            cumulativeTx += entry.TxBytes;

            var appSamples = new List<AppSecondSample>();
            if (samplesBySecond.TryGetValue(entry.SecondOffset, out var tickSamples))
            {
                foreach (var s in tickSamples)
                {
                    appsByKey.TryGetValue(s.AppKey, out var appInfo);
                    var total = s.RxBytes + s.TxBytes;
                    var rxRatio = total > 0 ? (double)s.RxBytes / total : 0.0;
                    var tcpRx = (long)Math.Round(s.TcpBytes * rxRatio);
                    var tcpTx = Math.Max(0, s.TcpBytes - tcpRx);
                    var udpRx = (long)Math.Round(s.UdpBytes * rxRatio);
                    var udpTx = Math.Max(0, s.UdpBytes - udpRx);
                    var isForeground = entry.ForegroundAppKey is not null
                        && string.Equals(s.AppKey, entry.ForegroundAppKey, StringComparison.OrdinalIgnoreCase);

                    appSamples.Add(new AppSecondSample(
                        entry.SecondOffset,
                        s.AppKey,
                        appInfo?.DisplayName ?? s.AppKey,
                        appInfo?.IsService ?? false,
                        tcpRx,
                        tcpTx,
                        udpRx,
                        udpTx,
                        isForeground,
                        isForeground ? entry.ForegroundTitle : null,
                        appInfo?.Domains ?? []));
                }
            }

            ticks.Add(new SecondTickSnapshot(
                entry.SecondOffset,
                DateTimeOffset.UnixEpoch.AddSeconds(entry.SecondOffset),
                SessionState.Stopped,
                entry.RxBytes,
                entry.TxBytes,
                cumulativeRx,
                cumulativeTx,
                0,
                [],
                entry.ForegroundAppKey,
                entry.ForegroundTitle,
                appSamples));
        }

        return ticks;
    }

    private static List<DomainTrafficSummary> DeserializeDomains(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<SerializedDomain>>(json, JsonOptions);
            if (items is null || items.Count == 0)
            {
                return [];
            }

            return items
                .Select(static d => new DomainTrafficSummary(d.Domain, d.DisplayLabel, d.RxBytes, d.TxBytes, d.HitCount))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static SessionRecord ReadSessionRecord(SqliteDataReader reader, bool includeTopApp)
    {
        return new SessionRecord(
            Id: reader.GetInt64(0),
            StartedAtUtc: ParseTimestamp(reader.GetString(1)),
            EndedAtUtc: reader.IsDBNull(2) ? null : ParseTimestamp(reader.GetString(2)),
            ActiveSeconds: reader.GetInt32(3),
            AdapterMode: ParseAdapterMode(reader.GetString(4)),
            AdapterId: reader.IsDBNull(5) ? null : reader.GetString(5),
            AdapterName: reader.GetString(6),
            AdapterKind: ParseAdapterKind(reader.GetString(7)),
            WasMetered: reader.GetInt32(8) != 0,
            TotalRxBytes: reader.GetInt64(9),
            TotalTxBytes: reader.GetInt64(10),
            Status: ParseStatus(reader.GetString(11)),
            Note: reader.GetString(12),
            TopAppName: includeTopApp && !reader.IsDBNull(13) ? reader.GetString(13) : null);
    }

    private static string FormatTimestamp(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : DateTimeOffset.MinValue;

    private static string FormatAdapterMode(AdapterSelectionMode mode) => mode switch
    {
        AdapterSelectionMode.SpecificAdapter => "specific",
        _ => "all_internet",
    };

    private static AdapterSelectionMode ParseAdapterMode(string value) => value switch
    {
        "specific" => AdapterSelectionMode.SpecificAdapter,
        _ => AdapterSelectionMode.AllInternetAdapters,
    };

    private static string FormatAdapterKind(AdapterKind kind) => kind switch
    {
        AdapterKind.Wifi => "wifi",
        AdapterKind.UsbTethering => "usb_tether",
        AdapterKind.Ethernet => "ethernet",
        AdapterKind.Loopback => "loopback",
        AdapterKind.Virtual => "virtual",
        _ => "other",
    };

    private static AdapterKind ParseAdapterKind(string value) => value switch
    {
        "wifi" => AdapterKind.Wifi,
        "usb_tether" => AdapterKind.UsbTethering,
        "ethernet" => AdapterKind.Ethernet,
        "loopback" => AdapterKind.Loopback,
        "virtual" => AdapterKind.Virtual,
        _ => AdapterKind.Other,
    };

    private static string FormatStatus(SessionStatus status) => status switch
    {
        SessionStatus.Active => "active",
        SessionStatus.Completed => "completed",
        SessionStatus.Recovered => "recovered",
        _ => "active",
    };

    private static SessionStatus ParseStatus(string value) => value switch
    {
        "completed" => SessionStatus.Completed,
        "recovered" => SessionStatus.Recovered,
        _ => SessionStatus.Active,
    };

    private sealed record SerializedDomain(string Domain, string DisplayLabel, long RxBytes, long TxBytes, int HitCount);
}
