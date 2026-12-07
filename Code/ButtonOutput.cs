using System.Numerics;

/// <summary>
/// Keeps each button state visible long enough for a polling game to distinguish rapid presses and releases.
/// </summary>
internal sealed class ButtonOutput(Action<ControllerReport> submit, TimeProvider clock)
{
    /// <summary>Minimum time a button state remains visible to a polling game.</summary>
    /// <remarks>Covers a 60 Hz poll with a small allowance for jitter.</remarks>
    internal static readonly TimeSpan MinimumStateTime = TimeSpan.FromMilliseconds(18);
    /// <summary>
    /// Drop old changes after a stall so they cannot trigger actions long after the physical input.
    /// </summary>
    internal static readonly TimeSpan MaxHistoryAge = TimeSpan.FromMilliseconds(72);
    private const int MaxPendingChanges = 4;
    private readonly Queue<(uint Buttons, long Captured)> pending = new();
    private readonly long?[] changedAt = new long?[32];
    private uint visible;
    private long lastCapture;
    private long? lastDelivery;
    private ControllerReport latest;
    private ControllerReport? submitted;

    /// <summary>
    /// Null means the queue is empty. Zero or less means the next change is due or its history has expired.
    /// </summary>
    public TimeSpan? TimeUntilNextEdge
    {
        get
        {
            if (!pending.TryPeek(out var edge))
                return null;

            long now = clock.GetTimestamp();
            var untilExpiry = MaxHistoryAge - clock.GetElapsedTime(edge.Captured, now);
            // Preserve the interval between edges already captured when the previous
            // one was delivered. A fresh edge has no such playback delay.
            var wait = TimeSpan.Zero;
            if (lastDelivery is long delivered && edge.Captured < delivered)
                wait = clock.GetElapsedTime(lastCapture, edge.Captured) - clock.GetElapsedTime(delivered, now);

            // XOR identifies the buttons whose state would change in this report.
            uint reversing = visible ^ edge.Buttons;
            while (reversing != 0)
            {
                int bit = BitOperations.TrailingZeroCount(reversing);
                reversing &= ~(1u << bit);
                if (changedAt[bit] is long lastChange)
                {
                    var remaining = MinimumStateTime - clock.GetElapsedTime(lastChange, now);
                    if (remaining > wait)
                        wait = remaining;
                }
            }
            return wait < untilExpiry ? wait : untilExpiry;
        }
    }

    /// <summary>
    /// Add real button changes in order and relay the latest stick coordinates even while buttons are waiting.
    /// </summary>
    /// <param name="report">The latest physical state.</param>
    /// <param name="captured">The monotonic timestamp of the input.</param>
    /// <param name="resetHistory">Whether to discard previous pending changes.</param>
    public void Receive(ControllerReport report, long captured, bool resetHistory = false)
    {
        uint previous = latest.Buttons;
        latest = report with { Buttons = report.Buttons & ControllerState.MappedButtons };
        if (resetHistory || (previous != latest.Buttons && pending.Count >= MaxPendingChanges))
            KeepLatest();
        else if (previous != latest.Buttons)
            pending.Enqueue((latest.Buttons, captured));
        FlushDue();
        Submit(visible, captured); // Sticks can move while a button transition waits.
    }

    /// <summary>
    /// Send due transitions. If an old transition has expired, synchronize to the most recent physical state.
    /// </summary>
    public void FlushDue()
    {
        while (pending.TryPeek(out var next) && TimeUntilNextEdge <= TimeSpan.Zero)
        {
            if (clock.GetElapsedTime(next.Captured) >= MaxHistoryAge)
            {
                KeepLatest();
                continue;
            }
            pending.Dequeue();
            Submit(next.Buttons, next.Captured);
        }
    }

    private void KeepLatest()
    {
        pending.Clear();
        if (latest.Buttons != visible)
            pending.Enqueue((latest.Buttons, clock.GetTimestamp()));
    }

    /// <summary>
    /// Record timing after the driver call so a slow write cannot shorten the visibility of the newly submitted state.
    /// </summary>
    private void Submit(uint buttons, long captured)
    {
        var report = latest with { Buttons = buttons };
        if (report == submitted)
            return;
        submit(report);
        submitted = report;
        uint changed = visible ^ buttons;
        if (changed == 0)
            return;
        visible = buttons;
        lastCapture = captured;
        lastDelivery = clock.GetTimestamp();
        while (changed != 0)
        {
            int bit = BitOperations.TrailingZeroCount(changed);
            changedAt[bit] = lastDelivery;
            changed &= ~(1u << bit);
        }
    }
}
