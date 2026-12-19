using DataMeter.Core;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace DataMeter.Capture.Etw;

public sealed class EtwSessionManager : IDisposable
{
    private readonly string _sessionName;
    private readonly object _sync = new();

    private TraceEventSession? _session;
    private ETWTraceEventSource? _source;
    private Thread? _readerThread;
    private bool _disposed;

    public EtwSessionManager(string sessionName = AppMetadata.EtwSessionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionName);
        _sessionName = sessionName;
    }

    public string SessionName => _sessionName;
    public bool IsRunning => Volatile.Read(ref _session) is not null;

    public long EventsLost
    {
        get
        {
            var session = Volatile.Read(ref _session);
            if (session is null)
            {
                return 0;
            }

            try
            {
                return session.EventsLost;
            }
            catch
            {
                return 0;
            }
        }
    }

    public event Action<TraceEvent>? DynamicEventReceived;

    public static void CleanupStaleSession(string sessionName = AppMetadata.EtwSessionName)
    {
        try
        {
            using var existing = TraceEventSession.GetActiveSession(sessionName);
            existing?.Stop();
        }
        catch (UnauthorizedAccessException)
        {
            throw;
        }
        catch
        {
            // Ignore cleanup failures when no stale session exists.
        }
    }

    public void Start()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_session is not null)
            {
                return;
            }

            CleanupStaleSession(_sessionName);

            var session = new TraceEventSession(_sessionName)
            {
                BufferSizeMB = 32,
                StopOnDispose = true,
            };

            try
            {
                session.EnableProvider(
                    EtwProviderGuids.KernelNetwork,
                    TraceEventLevel.Informational,
                    ulong.MaxValue);

                session.EnableProvider(
                    EtwProviderGuids.KernelProcess,
                    TraceEventLevel.Informational,
                    EtwProviderGuids.KernelProcessKeyword);

                session.EnableProvider(
                    EtwProviderGuids.DnsClient,
                    TraceEventLevel.Informational,
                    ulong.MaxValue);

                var source = new ETWTraceEventSource(_sessionName, TraceEventSourceType.Session);
                source.Dynamic.All += OnDynamicEvent;

                _session = session;
                _source = source;

                var thread = new Thread(() =>
                {
                    try
                    {
                        source.Process();
                    }
                    catch
                    {
                        // Source.Process exits when session stops or disposes.
                    }
                })
                {
                    Name = "DataMeter-ETW-Reader",
                    IsBackground = true,
                    Priority = ThreadPriority.AboveNormal,
                };

                _readerThread = thread;
                thread.Start();
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }
    }

    public void Stop()
    {
        TraceEventSession? session;
        ETWTraceEventSource? source;
        Thread? reader;

        lock (_sync)
        {
            session = _session;
            source = _source;
            reader = _readerThread;
            _session = null;
            _source = null;
            _readerThread = null;
        }

        if (session is null && source is null)
        {
            return;
        }

        try
        {
            source?.StopProcessing();
        }
        catch
        {
            // Best-effort stop.
        }

        try
        {
            session?.Stop();
        }
        catch
        {
            // Best-effort stop.
        }

        if (reader is not null && reader.IsAlive)
        {
            reader.Join(TimeSpan.FromSeconds(2));
        }

        if (source is not null)
        {
            source.Dynamic.All -= OnDynamicEvent;
            source.Dispose();
        }

        session?.Dispose();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }

    private void OnDynamicEvent(TraceEvent data)
    {
        DynamicEventReceived?.Invoke(data);
    }
}
