using System.Diagnostics;

namespace Autoclicker.Core;

public sealed class ClickEngine : IDisposable
{
    private static readonly TimeSpan MaximumInterval = new(
        days: 416,
        hours: 15,
        minutes: 59,
        seconds: 59,
        milliseconds: 999);

    private static readonly TimeSpan MaximumDelayChunk = TimeSpan.FromDays(20);

    private readonly object _sync = new();
    private readonly IInputSink _inputSink;
    private ClickRun? _run;
    private bool _disposed;

    public ClickEngine(IInputSink inputSink)
    {
        _inputSink = inputSink ?? throw new ArgumentNullException(nameof(inputSink));
    }

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _run is not null;
            }
        }
    }

    public event EventHandler<Exception>? Faulted;

    public bool Start(TimeSpan interval, ClickButton button)
    {
        ValidateButton(button);
        return Start(interval, InputTarget.Mouse(button));
    }

    public bool Start(TimeSpan interval, InputTarget target)
    {
        if (!target.IsValid)
        {
            return false;
        }

        if (interval <= TimeSpan.Zero || interval > MaximumInterval)
        {
            return false;
        }

        lock (_sync)
        {
            if (_disposed || _run is not null)
            {
                return false;
            }

            StartRunLocked(new ClickRun(interval, target));
            return true;
        }
    }

    public bool StartRandom(TimeSpan minimumInterval, TimeSpan maximumInterval, ClickButton button)
    {
        return StartRandom(minimumInterval, maximumInterval, InputTarget.Mouse(button));
    }

    public bool StartRandom(TimeSpan minimumInterval, TimeSpan maximumInterval, InputTarget target)
    {
        if (!target.IsValid ||
            !TryGetWholeMilliseconds(minimumInterval, out var minimumMilliseconds) ||
            !TryGetWholeMilliseconds(maximumInterval, out var maximumMilliseconds) ||
            !RandomIntervalInput.IsValid(minimumMilliseconds, maximumMilliseconds))
        {
            return false;
        }

        lock (_sync)
        {
            if (_disposed || _run is not null)
            {
                return false;
            }

            StartRunLocked(new ClickRun(minimumMilliseconds, maximumMilliseconds, target));
            return true;
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            StopLocked();
        }
    }

    public void Trigger(ClickButton button)
    {
        ValidateButton(button);
        _ = Trigger(InputTarget.Mouse(button));
    }

    public InputResult Trigger(InputTarget target)
    {
        if (!target.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(target), target, "The input target is not supported.");
        }

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _inputSink.Send(target);
        }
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
            StopLocked();
        }
    }

    private async Task RunAsync(ClickRun run)
    {
        Exception? failure = null;
        var nextDueTicks = run.InitialDueTicks;

        try
        {
            while (true)
            {
                await WaitUntilDueAsync(run, nextDueTicks).ConfigureAwait(false);

                long clickCompletedTimestamp;
                lock (_sync)
                {
                    if (!ReferenceEquals(_run, run) || run.Token.IsCancellationRequested)
                    {
                        break;
                    }

                    _ = _inputSink.Send(run.Target);
                    clickCompletedTimestamp = Stopwatch.GetTimestamp();
                }

                nextDueTicks = run.IsRandom
                    ? GetNextRandomDueTicks(run, clickCompletedTimestamp)
                    : GetNextDueTicks(run);
            }
        }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
        {
            // Stop and Dispose cancel the current delay.
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_run, run))
                {
                    _run = null;
                }

                run.DisposeCancellationSource();
            }
        }

        if (failure is not null)
        {
            RaiseFaulted(failure);
        }
    }

    private static async Task WaitUntilDueAsync(ClickRun run, long dueTicks)
    {
        while (true)
        {
            run.Token.ThrowIfCancellationRequested();

            var elapsedTicks = Stopwatch.GetElapsedTime(run.StartTimestamp).Ticks;
            var remainingTicks = dueTicks - elapsedTicks;
            if (remainingTicks <= 0)
            {
                return;
            }

            var boundedDelayTicks = Math.Min(remainingTicks, MaximumDelayChunk.Ticks);
            var delayMilliseconds = Math.Max(
                1,
                (boundedDelayTicks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond);
            var delay = TimeSpan.FromTicks(delayMilliseconds * TimeSpan.TicksPerMillisecond);
            await Task.Delay(delay, run.Token).ConfigureAwait(false);
        }
    }

    private static long GetNextDueTicks(ClickRun run)
    {
        var elapsedTicks = Stopwatch.GetElapsedTime(run.StartTimestamp).Ticks;
        var intervalsElapsed = elapsedTicks / run.Interval.Ticks;
        var maximumSafeIntervalCount = long.MaxValue / run.Interval.Ticks;

        if (intervalsElapsed >= maximumSafeIntervalCount)
        {
            return long.MaxValue;
        }

        return (intervalsElapsed + 1) * run.Interval.Ticks;
    }

    private static long GetNextRandomDueTicks(ClickRun run, long clickCompletedTimestamp)
    {
        var elapsedTicks = Stopwatch.GetElapsedTime(run.StartTimestamp, clickCompletedTimestamp).Ticks;
        var pauseTicks = RandomIntervalInput.SampleMilliseconds(run.MinimumIntervalMilliseconds, run.MaximumIntervalMilliseconds)
            * TimeSpan.TicksPerMillisecond;
        return elapsedTicks > long.MaxValue - pauseTicks ? long.MaxValue : elapsedTicks + pauseTicks;
    }

    private void StartRunLocked(ClickRun run)
    {
        _run = run;

        try
        {
            _ = Task.Run(() => RunAsync(run));
        }
        catch
        {
            _run = null;
            run.DisposeCancellationSource();
            throw;
        }
    }

    private static bool TryGetWholeMilliseconds(TimeSpan interval, out long milliseconds)
    {
        milliseconds = 0;
        if (interval <= TimeSpan.Zero || interval.Ticks % TimeSpan.TicksPerMillisecond != 0)
        {
            return false;
        }

        milliseconds = interval.Ticks / TimeSpan.TicksPerMillisecond;
        return milliseconds <= RandomIntervalInput.MaximumMilliseconds;
    }

    private void StopLocked()
    {
        var run = _run;
        if (run is null)
        {
            return;
        }

        _run = null;
        run.CancellationSource.Cancel();
        run.DisposeCancellationSource();
    }

    private void RaiseFaulted(Exception exception)
    {
        var handlers = Faulted;
        if (handlers is null)
        {
            return;
        }

        foreach (EventHandler<Exception> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, exception);
            }
            catch
            {
                // Event handlers must not leave the background task faulted.
            }
        }
    }

    private static void ValidateButton(ClickButton button)
    {
        if (button is not (ClickButton.Left or ClickButton.Right or ClickButton.Middle))
        {
            throw new ArgumentOutOfRangeException(nameof(button), button, "The click button is not supported.");
        }
    }

    private sealed class ClickRun
    {
        private int _sourceDisposed;

        public ClickRun(TimeSpan interval, InputTarget target)
        {
            Interval = interval;
            Target = target;
            InitialDueTicks = interval.Ticks;
            IsRandom = false;
            CancellationSource = new CancellationTokenSource();
            Token = CancellationSource.Token;
            StartTimestamp = Stopwatch.GetTimestamp();
        }

        public ClickRun(long minimumIntervalMilliseconds, long maximumIntervalMilliseconds, InputTarget target)
        {
            MinimumIntervalMilliseconds = minimumIntervalMilliseconds;
            MaximumIntervalMilliseconds = maximumIntervalMilliseconds;
            Target = target;
            IsRandom = true;
            InitialDueTicks = RandomIntervalInput.SampleMilliseconds(minimumIntervalMilliseconds, maximumIntervalMilliseconds)
                * TimeSpan.TicksPerMillisecond;
            CancellationSource = new CancellationTokenSource();
            Token = CancellationSource.Token;
            StartTimestamp = Stopwatch.GetTimestamp();
        }

        public TimeSpan Interval { get; }
        public InputTarget Target { get; }
        public bool IsRandom { get; }
        public long MinimumIntervalMilliseconds { get; }
        public long MaximumIntervalMilliseconds { get; }
        public long InitialDueTicks { get; }
        public CancellationTokenSource CancellationSource { get; }
        public CancellationToken Token { get; }
        public long StartTimestamp { get; }

        public void DisposeCancellationSource()
        {
            if (Interlocked.Exchange(ref _sourceDisposed, 1) == 0)
            {
                CancellationSource.Dispose();
            }
        }
    }
}
