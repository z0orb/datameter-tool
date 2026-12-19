using DataMeter.Core.Abstractions;
using DataMeter.Core.Models;
using Microsoft.Diagnostics.Tracing;

namespace DataMeter.Capture.Etw;

public sealed class EtwProcessMonitor : IProcessMonitor
{
    private readonly EtwSessionManager _sessionManager;
    private readonly IClock _clock;
    private bool _subscribed;
    private bool _disposed;

    public EtwProcessMonitor(EtwSessionManager sessionManager, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(sessionManager);
        ArgumentNullException.ThrowIfNull(clock);

        _sessionManager = sessionManager;
        _clock = clock;
    }

    public event Action<ProcessLifecycleEvent>? ProcessEventReceived;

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
        if (data.ProviderGuid != EtwProviderGuids.KernelProcess)
        {
            return;
        }

        var handler = ProcessEventReceived;
        if (handler is null)
        {
            return;
        }

        var eventId = (int)data.ID;
        if (eventId is not (1 or 2))
        {
            return;
        }

        var pid = TryReadInt32(data, "ProcessID", data.ProcessID);
        if (pid < 0)
        {
            return;
        }

        var isExited = eventId == 2;
        var imageName = TryReadString(data, "ImageName");

        handler(new ProcessLifecycleEvent(
            pid,
            _clock.UtcNow.UtcTicks,
            imageName,
            isExited));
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
