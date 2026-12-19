using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Models;
using Microsoft.Diagnostics.Tracing;

namespace DataMeter.Capture.Etw;

public sealed class EtwDnsMonitor : IDnsMonitor
{
    private const int EventIdQueryCompleted = 3008;
    private const int EventIdQueryResponse = 3020;

    private readonly EtwSessionManager _sessionManager;
    private readonly IClock _clock;
    private bool _subscribed;
    private bool _disposed;

    public EtwDnsMonitor(EtwSessionManager sessionManager, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(sessionManager);
        ArgumentNullException.ThrowIfNull(clock);

        _sessionManager = sessionManager;
        _clock = clock;
    }

    public event Action<DnsRecord>? DnsRecordReceived;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_subscribed)
        {
            _sessionManager.DynamicEventReceived += OnDynamicEvent;
            _subscribed = true;
        }
    }

    public void Stop()
    {
        if (_subscribed)
        {
            _sessionManager.DynamicEventReceived -= OnDynamicEvent;
            _subscribed = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    private void OnDynamicEvent(TraceEvent data)
    {
        if (data.ProviderGuid != EtwProviderGuids.DnsClient)
        {
            return;
        }

        var handler = DnsRecordReceived;
        if (handler is null)
        {
            return;
        }

        var eventId = (int)data.ID;
        if (eventId is not (EventIdQueryCompleted or EventIdQueryResponse))
        {
            return;
        }

        var rawDomain = TryReadString(data, "QueryName");
        var normalized = DomainNormalizer.NormalizeDomain(rawDomain);
        if (normalized is null)
        {
            return;
        }

        var rawResults = TryReadString(data, "QueryResults");
        var addresses = DomainNormalizer.ParseQueryResults(rawResults);
        if (addresses.Count == 0)
        {
            return;
        }

        var pid = TryReadInt32(data, "ProcessId", data.ProcessID);
        handler(new DnsRecord(pid, normalized, addresses, _clock.UtcNow.UtcTicks));
    }

    private static int TryReadInt32(TraceEvent data, string name, int fallback)
    {
        try
        {
            var val = data.PayloadByName(name);
            return val switch
            {
                int i => i,
                uint u => (int)u,
                _ => fallback,
            };
        }
        catch
        {
            return fallback;
        }
    }

    private static string? TryReadString(TraceEvent data, string name)
    {
        try
        {
            return data.PayloadByName(name) as string;
        }
        catch
        {
            return null;
        }
    }
}
