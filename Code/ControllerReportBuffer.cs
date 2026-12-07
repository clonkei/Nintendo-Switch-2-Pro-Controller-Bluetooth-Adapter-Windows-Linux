/// <summary>
/// Captured is the selected button state's timestamp. LastReceived is the newest report timestamp. Both use the monotonic clock.
/// </summary>
internal readonly record struct InputSample(ControllerReport Report, long Captured, long LastReceived, bool ResetHistory);

/// <summary>
/// Passes reports safely from the Bluetooth callback to the input relay without holding up either thread.
/// </summary>
internal sealed class ControllerReportBuffer(TimeProvider? timeProvider = null) : IDisposable
{
    public static readonly TimeSpan InputSilence = TimeSpan.FromSeconds(1);
    private const int MaxBufferedChanges = 128;
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly Lock gate = new();
    private readonly Queue<(uint Buttons, long Captured)> history = new();
    private readonly AutoResetEvent available = new(false);
    private ControllerReport? latest;
    private long buttonsSince;
    private long lastReceived;
    private DateTimeOffset? lastNotification;
    private bool unread;
    private bool streaming;
    private bool resetHistory;
    private volatile bool completed;

    public WaitHandle Available => available;
    public bool IsCompleted => completed;

    /// <summary>
    /// Queue unread button changes and keep the latest stick position. Convert the Windows notification time to the relay's clock.
    /// </summary>
    /// <param name="report">The physical controller state.</param>
    /// <param name="notified">The Windows notification time, or null to use the current time.</param>
    public void Write(ControllerReport report, DateTimeOffset? notified = null)
    {
        lock (gate)
        {
            if (completed)
                return;
            long now = clock.GetTimestamp();
            long captured = now;
            if (notified is { } stamp && stamp != default)
            {
                var utcNow = clock.GetUtcNow();
                // A late callback must not restore a superseded button state. A
                // backwards system clock adjustment starts a new timestamp sequence.
                if (stamp < lastNotification && lastNotification <= utcNow)
                    return;
                lastNotification = stamp;
                double age = Math.Clamp((utcNow - stamp).TotalSeconds, 0, InputSilence.TotalSeconds);
                captured -= (long)(age * clock.TimestampFrequency);
            }

            bool buttonsChanged = latest?.Buttons != report.Buttons;
            // Keep each unread button state in order. The sticks use the most recent report.
            if (streaming && unread && buttonsChanged && latest is { } previous)
                history.Enqueue((previous.Buttons, buttonsSince));
            if (!unread || buttonsChanged)
                buttonsSince = captured;
            latest = report;
            lastReceived = captured;
            unread = true;
            if (history.Count > MaxBufferedChanges || HistoryExpired(now))
                DiscardHistory();
            available.Set();
        }
    }

    /// <summary>
    /// Read the oldest retained button state with the newest stick coordinates, then consume the latest full report.
    /// </summary>
    /// <param name="sample">The report and timestamps read from the buffer.</param>
    /// <returns>True if a report was available.</returns>
    public bool TryRead(out InputSample sample)
    {
        lock (gate)
        {
            if (!unread || latest is not { } current)
            {
                sample = default;
                return false;
            }
            if (HistoryExpired(clock.GetTimestamp()))
                DiscardHistory();
            if (history.TryDequeue(out var edge))
            {
                sample = new(current with { Buttons = edge.Buttons }, edge.Captured, lastReceived, resetHistory);
            }
            else
            {
                sample = new(current, buttonsSince, lastReceived, resetHistory);
                unread = false;
            }
            resetHistory = false;
            return true;
        }
    }

    private bool HistoryExpired(long now) => history.TryPeek(out var first) &&
        clock.GetElapsedTime(first.Captured, now) >= ButtonOutput.MaxHistoryAge;

    /// <summary>
    /// Tell the output scheduler to resynchronize when the consumer has fallen behind.
    /// </summary>
    private void DiscardHistory()
    {
        history.Clear();
        resetHistory = true;
    }

    /// <summary>
    /// Begin retaining button changes after setup. During pairing only the most recent report is kept.
    /// </summary>
    public void StartStreaming()
    {
        lock (gate)
            streaming = true;
    }

    /// <summary>
    /// Discard queued input from the old connection and wake any waiting reader.
    /// </summary>
    public void Complete()
    {
        lock (gate)
        {
            if (completed)
                return;
            completed = true;
            history.Clear();
            unread = false;
            available.Set();
        }
    }

    public void Dispose()
    {
        Complete();
        available.Dispose();
    }
}
