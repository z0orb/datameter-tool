using DataMeter.Core.Abstractions;
using DataMeter.Core.Models;

namespace DataMeter.Core.Engine;

public sealed class SessionController : IDisposable
{
    private readonly INetworkCaptureSource _captureSource;
    private readonly IProcessMonitor? _processMonitor;
    private readonly SessionAggregator _aggregator;
    private readonly bool _useInternalTimer;
    private readonly object _lifecycleLock = new();

    private CancellationTokenSource? _timerCts;
    private Task? _timerTask;
    private bool _handlersAttached;
    private bool _disposed;

    public SessionController(
        INetworkCaptureSource captureSource,
        SessionAggregator aggregator,
        IProcessMonitor? processMonitor = null,
        bool useInternalTimer = true)
    {
        ArgumentNullException.ThrowIfNull(captureSource);
        ArgumentNullException.ThrowIfNull(aggregator);

        _captureSource = captureSource;
        _aggregator = aggregator;
        _processMonitor = processMonitor;
        _useInternalTimer = useInternalTimer;
    }

    public SessionState State { get; private set; } = SessionState.Idle;
    public SecondTickSnapshot? LastSnapshot { get; private set; }

    public event Action<SessionState>? StateChanged;
    public event Action<SecondTickSnapshot>? TickEmitted;

    public void Start()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (State == SessionState.Running)
            {
                return;
            }

            if (State == SessionState.Paused)
            {
                ResumeInternal();
                return;
            }

            _aggregator.Reset();
            AttachHandlers();

            try
            {
                if (!_captureSource.IsRunning)
                {
                    _captureSource.Start();
                }

                _processMonitor?.Start();
            }
            catch
            {
                _aggregator.SetAcceptingTraffic(false);
                _processMonitor?.Stop();
                if (_captureSource.IsRunning)
                {
                    _captureSource.Stop();
                }

                DetachHandlers();
                throw;
            }

            _aggregator.SetAcceptingTraffic(true);
            SetState(SessionState.Running);

            if (_useInternalTimer)
            {
                StartTimerLoop();
            }
        }
    }

    public void Pause()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (State != SessionState.Running)
            {
                return;
            }

            // Keep ETW running to avoid restart latency while discarding traffic and freezing elapsed time.
            _aggregator.SetAcceptingTraffic(false);
            SetState(SessionState.Paused);
        }
    }

    public void Resume()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (State != SessionState.Paused)
            {
                return;
            }

            ResumeInternal();
        }
    }

    public SecondTickSnapshot? Stop()
    {
        CancellationTokenSource? cts;
        Task? task;
        SecondTickSnapshot? finalSnapshot;

        lock (_lifecycleLock)
        {
            if (State is SessionState.Idle or SessionState.Stopped)
            {
                return LastSnapshot;
            }

            _aggregator.SetAcceptingTraffic(false);
            finalSnapshot = _aggregator.FlushSecondTick(_captureSource.DroppedEventCount);
            LastSnapshot = finalSnapshot;
            SetState(SessionState.Stopped);

            cts = _timerCts;
            task = _timerTask;
            _timerCts = null;
            _timerTask = null;

            _processMonitor?.Stop();
            _captureSource.Stop();
            DetachHandlers();
        }

        StopTimerLoop(cts, task);
        TickEmitted?.Invoke(finalSnapshot);
        return finalSnapshot;
    }

    public SecondTickSnapshot? AdvanceOneSecond()
    {
        SecondTickSnapshot snapshot;
        lock (_lifecycleLock)
        {
            if (State != SessionState.Running)
            {
                return null;
            }

            snapshot = _aggregator.FlushSecondTick(_captureSource.DroppedEventCount);
            LastSnapshot = snapshot;
        }

        TickEmitted?.Invoke(snapshot);
        return snapshot;
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }

    private void ResumeInternal()
    {
        _aggregator.SetAcceptingTraffic(true);
        SetState(SessionState.Running);
    }

    private void SetState(SessionState newState)
    {
        State = newState;
        _aggregator.SetState(newState);
        StateChanged?.Invoke(newState);
    }

    private void AttachHandlers()
    {
        if (_handlersAttached)
        {
            return;
        }

        _captureSource.TrafficReceived += OnTrafficReceived;
        if (_processMonitor is not null)
        {
            _processMonitor.ProcessEventReceived += OnProcessEventReceived;
        }

        _handlersAttached = true;
    }

    private void DetachHandlers()
    {
        if (!_handlersAttached)
        {
            return;
        }

        _captureSource.TrafficReceived -= OnTrafficReceived;
        if (_processMonitor is not null)
        {
            _processMonitor.ProcessEventReceived -= OnProcessEventReceived;
        }

        _handlersAttached = false;
    }

    private void OnTrafficReceived(TrafficEvent trafficEvent)
    {
        _aggregator.RecordTraffic(in trafficEvent);
    }

    private void OnProcessEventReceived(ProcessLifecycleEvent lifecycleEvent)
    {
        _aggregator.RecordProcessEvent(in lifecycleEvent);
    }

    private void StartTimerLoop()
    {
        var cts = new CancellationTokenSource();
        _timerCts = cts;
        _timerTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                {
                    AdvanceOneSecond();
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on Stop/Dispose.
            }
        }, CancellationToken.None);
    }

    private static void StopTimerLoop(CancellationTokenSource? cts, Task? task)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            task?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // Swallow cancellation errors on shutdown.
        }
        finally
        {
            cts.Dispose();
        }
    }
}
