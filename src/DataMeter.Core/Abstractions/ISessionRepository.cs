using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface ISessionRepository
{
    void Initialize();
    IReadOnlyList<SessionRecord> RecoverInterruptedSessions(DateTimeOffset recoveredAtUtc);
    long CreateSession(SessionMetadata metadata);
    void FlushBatch(long sessionId, IReadOnlyList<SecondTickSnapshot> ticks);
    void CompleteSession(
        long sessionId,
        DateTimeOffset endedAtUtc,
        IReadOnlyList<SecondTickSnapshot> remainingTicks,
        AttributionReport attribution);
    void UpdateSessionNote(long sessionId, string note);
    void RecordAlerts(long sessionId, IReadOnlyList<SessionAlertRecord> alerts);
    SessionReport? GetSessionReport(long sessionId);
    IReadOnlyList<SessionRecord> ListSessions();
    void DeleteSession(long sessionId);
    long GetDatabaseSizeBytes();
    void DeleteAllSessions();
    void Vacuum();
}
