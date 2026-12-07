using System.Diagnostics;

// dotnet run --project Tests/InputTiming.csproj
static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static ControllerReport Packet(bool pressed)
{
    byte[] bytes = new byte[16];
    bytes[4] = pressed ? (byte)4 : (byte)0;
    bytes[11] = bytes[14] = 8;
    bytes[12] = bytes[15] = 128;
    return NintendoProtocol.Parse(bytes);
}

var down = Packet(true);
var up = Packet(false);
Check(up == ControllerReport.Neutral && ControllerState.From(down).Buttons == 0x1000, "Physical B mapping");

// Check every relative phase of a polling game, including BLE batches that
// contain an entire double tap, repeated samples, and ordinary spaced presses.
int comparisons = 0;
foreach (int hold in new[] { 0, 4, 12, 19, 20, 33, 75 })
foreach (int gap in new[] { 0, 1, 8, 19, 20, 50, 100 })
{
    var clock = new ManualClock();
    var edges = new List<(long Time, bool Down)>();
    bool visible = false;
    var output = new ButtonOutput(report =>
    {
        if (report.ButtonB != visible)
            edges.Add((clock.GetTimestamp(), report.ButtonB));
        visible = report.ButtonB;
    }, clock);
    int[] inputTimes = [0, hold, hold + gap, hold + gap + hold];
    int index = 0;
    for (int ms = 0; ms <= inputTimes[^1] + 85; ms++)
    {
        clock.Now = TimeSpan.FromMilliseconds(ms);
        while (index < inputTimes.Length && inputTimes[index] == ms)
        {
            var report = index++ % 2 == 0 ? down : up;
            output.Receive(report, clock.GetTimestamp());
            output.Receive(report, clock.GetTimestamp());
        }
        if (output.TimeUntilNextEdge <= TimeSpan.Zero)
            output.FlushDue();
    }

    Check(edges.Count == 4 && edges[0].Time == 0 && !visible, "Immediate first press, four edges, final release");
    for (int i = 1; i < edges.Count; i++)
    {
        long expected = Math.Max(TimeSpan.FromMilliseconds(inputTimes[i]).Ticks,
            edges[i - 1].Time + ButtonOutput.MinimumStateTime.Ticks);
        Check(edges[i].Time == expected, "No unnecessary delay on a physical edge");
    }
    foreach (int hz in new[] { 60, 90, 120, 144, 240 })
    {
        double period = (double)TimeSpan.TicksPerSecond / hz;
        for (int phase = 0; phase < 100; phase++)
        {
            int presses = 0;
            bool previous = false;
            int next = 0;
            bool sampled = false;
            for (double t = period * phase / 100; t < edges[^1].Time + period * 2; t += period)
            {
                while (next < edges.Count && edges[next].Time <= t)
                    sampled = edges[next++].Down;
                if (sampled && !previous)
                    presses++;
                previous = sampled;
            }
            Check(presses == 2 && !previous, $"Polling at {hz} Hz, phase {phase}, hold {hold}, gap {gap}");
            comparisons++;
        }
    }
}
Console.WriteLine($"{comparisons} simulated double taps observed by a polling game.");

// Every pair of supported digital controls, including triggers and directions.
// Check exclusive handoffs, real chords, simultaneous releases and repeated taps.
var mapped = Enumerable.Range(0, 32).Select(bit => 1u << bit)
    .Where(mask => (ControllerState.MappedButtons & mask) != 0).ToArray();
int sequences = 0;
foreach (uint a in mapped)
foreach (uint b in mapped)
{
    uint[] expected = a == b ? [a, 0, a, 0] : [a, b, a | b, 0];
    var clock = new ManualClock();
    var observed = new List<uint>();
    var output = new ButtonOutput(report => observed.Add(report.Buttons), clock);
    foreach (uint buttons in expected)
        output.Receive(up with { Buttons = buttons }, clock.GetTimestamp());
    for (int i = 0; i < 4; i++)
    {
        clock.Now += ButtonOutput.MinimumStateTime;
        output.FlushDue();
    }
    Check(observed.SequenceEqual(expected), $"Handoff/chord order for {a:X}, {b:X}");
    sequences++;
}
Console.WriteLine($"{sequences} same-button and two-button sequences reproduced exactly.");

var cadenceClock = new ManualClock { Now = TimeSpan.FromMilliseconds(40) };
var cadence = new List<(uint Buttons, long Time)>();
var timedOutput = new ButtonOutput(report => cadence.Add((report.Buttons, cadenceClock.GetTimestamp())), cadenceClock);
timedOutput.Receive(down, TimeSpan.FromMilliseconds(10).Ticks);
timedOutput.Receive(up, TimeSpan.FromMilliseconds(35).Ticks);
cadenceClock.Now = TimeSpan.FromMilliseconds(64);
timedOutput.FlushDue();
Check(cadence.Count == 1, "Do not compress a captured 25 ms hold into a burst");
cadenceClock.Now = TimeSpan.FromMilliseconds(65);
timedOutput.FlushDue();
Check(cadence[^1] == (0u, cadenceClock.GetTimestamp()), "Buffered release follows its original interval");
cadenceClock.Now = TimeSpan.FromMilliseconds(110);
timedOutput.Receive(down, cadenceClock.GetTimestamp());
cadenceClock.Now += TimeSpan.FromMilliseconds(1);
timedOutput.Receive(down with { Buttons = 12 }, cadenceClock.GetTimestamp());
Check(cadence[^2].Time == TimeSpan.FromMilliseconds(110).Ticks && cadence[^1] == (12u, cadenceClock.GetTimestamp()),
    "Fresh press and independent addition to a chord arrive immediately");

var bleClock = new ManualClock { Now = TimeSpan.FromMilliseconds(100) };
using var ble = new ControllerReportBuffer(bleClock);
var now = bleClock.GetUtcNow();
ble.StartStreaming();
ble.Write(down, now.AddMilliseconds(-25));
ble.Write(down with { LeftX = 0 }, now.AddMilliseconds(-12));
ble.Write(up, now.AddMilliseconds(-2));
ble.Write(down, now.AddMilliseconds(-10)); // Older callback completed out of order.
Check(ble.TryRead(out var first) && first.Report == down && first.Captured == TimeSpan.FromMilliseconds(75).Ticks,
    "First edge keeps its Bluetooth timestamp across repeated samples and uses current axes");
Check(ble.TryRead(out var second) && second.Report == up && second.Captured == TimeSpan.FromMilliseconds(98).Ticks &&
    !ble.TryRead(out _), "Old Bluetooth callback cannot create an extra press");

// Driver submission can block. Its duration must not shorten the visible state.
var slowClock = new ManualClock();
var last = up;
var slow = new ButtonOutput(report =>
{
    last = report;
    slowClock.Now += TimeSpan.FromMilliseconds(30);
}, slowClock);
slow.Receive(down, slowClock.GetTimestamp());
var moving = up with { Buttons = 8, LeftX = 3900 };
slow.Receive(moving, slowClock.GetTimestamp());
Check(last.ButtonB && !last.ButtonA && last.LeftX == 3900, "Immediate stick movement without an invented B+A chord");
Check(slow.TimeUntilNextEdge <= TimeSpan.Zero, "Pending release after a slow unrelated submit");
slow.FlushDue();
Check(last == moving, "Deferred output uses the latest axes and button chord");

var overloadClock = new ManualClock();
var recovered = up;
var overloadEdges = new List<long>();
var overload = new ButtonOutput(report =>
{
    if (recovered.ButtonB != report.ButtonB)
        overloadEdges.Add(overloadClock.GetTimestamp());
    recovered = report;
}, overloadClock);
for (int i = 0; i < 201; i++)
    overload.Receive(i % 2 == 0 ? up : down, overloadClock.GetTimestamp());
int remaining = 0;
while (overload.TimeUntilNextEdge is not null)
{
    overloadClock.Now += TimeSpan.FromMilliseconds(20);
    overload.FlushDue();
    remaining++;
}
Check(remaining <= 4 && recovered == up, "Bounded playback and correct final state under overload");
Check(overloadEdges.Zip(overloadEdges.Skip(1), (a, b) => b - a).All(t => t >= ButtonOutput.MinimumStateTime.Ticks),
    "Overload recovery cannot emit rapid extra edges");

using var buffer = new ControllerReportBuffer();
buffer.Write(down);
buffer.Write(up);
buffer.StartStreaming();
Check(buffer.TryRead(out var initial) && initial.Report == up && !buffer.TryRead(out _), "Discard pairing history");
buffer.Write(down);
buffer.Write(up);
for (int i = 0; i < 80; i++)
    buffer.Write(up with { Buttons = (uint)(i % 2) << 3 });
buffer.Write(down);
buffer.Write(up);
var received = new List<bool>();
while (buffer.TryRead(out var raw))
{
    if (raw.Report.ButtonB != (received.Count > 0 && received[^1]))
        received.Add(raw.Report.ButtonB);
}
Check(received.SequenceEqual(new[] { true, false, true, false }), "Both taps survive unrelated button traffic");
for (int i = 0; i < 5000; i++)
    buffer.Write(up with { RightX = i % 4096 });
Check(buffer.TryRead(out var newest) && newest.Report.RightX == 4999 % 4096 && !buffer.TryRead(out _), "Stick coalescing");

var pausedClock = new ManualClock();
using var paused = new ControllerReportBuffer(pausedClock);
paused.StartStreaming();
paused.Write(down);
paused.Write(up);
pausedClock.Now += TimeSpan.FromSeconds(2);
Check(paused.TryRead(out var afterPause) && afterPause.ResetHistory && afterPause.Report == up && !paused.TryRead(out _), "Do not replay stale taps after a stall");

// Use the real async reader and timers. Stop sending BLE notifications after
// the burst so a stuck final release cannot be hidden by another input packet.
foreach (bool pace in new[] { false, true })
{
    using var stream = new ControllerReportBuffer();
    stream.StartStreaming();
    stream.Write(down);
    stream.Write(up);
    stream.Write(down);
    stream.Write(up);
    var changes = new List<(bool Down, long Stamp)>();
    bool finished = false;
    bool visible = false;
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
    await ControllerInputRelay.RunAsync(stream, report =>
    {
        if (visible == report.ButtonB)
            return;
        changes.Add((report.ButtonB, Stopwatch.GetTimestamp()));
        visible = report.ButtonB;
        if (changes.Count == 4)
            stream.Complete();
    }, () => finished = true, pace, deadline.Token);
    Check(finished && changes.Select(change => change.Down).SequenceEqual(new[] { true, false, true, false }), "Async relay");
    if (pace)
        for (int i = 1; i < changes.Count; i++)
            Check(Stopwatch.GetElapsedTime(changes[i - 1].Stamp, changes[i].Stamp) >= ButtonOutput.MinimumStateTime, "Real output dwell");
}

using var interruptedStream = new ControllerReportBuffer();
interruptedStream.StartStreaming();
interruptedStream.Write(down);
int submissions = 0;
bool neutralized = false;
await ControllerInputRelay.RunAsync(interruptedStream, report =>
{
    if (++submissions == 1)
        interruptedStream.Write(up with { LeftX = 0 });
    else
        interruptedStream.Complete();
}, () => neutralized = true, true, CancellationToken.None);
Check(submissions == 2 && neutralized, "Disconnect cancels queued edges and immediately neutralizes output");

using var recovering = new ControllerReportBuffer();
recovering.StartStreaming();
recovering.Write(down);
int interruptions = 0;
int pressesAcrossSilence = 0;
using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
{
    await ControllerInputRelay.RunAsync(recovering, report =>
    {
        if (report.ButtonB && ++pressesAcrossSilence == 2)
            recovering.Complete();
    }, () =>
    {
        if (++interruptions == 1)
            recovering.Write(down);
    }, true, timeout.Token);
}
Check(pressesAcrossSilence == 2 && interruptions == 2, "Held B is released on silence and accepted after recovery");

using var cancelled = new ControllerReportBuffer();
cancelled.StartStreaming();
cancelled.Write(down);
using (var stop = new CancellationTokenSource())
{
    int calls = 0;
    try
    {
        await ControllerInputRelay.RunAsync(cancelled, _ =>
        {
            if (++calls == 1)
                cancelled.Write(up with { RightX = 0 });
            else
                stop.Cancel();
        }, () => { }, true, stop.Token);
        throw new InvalidOperationException("Expected cancellation");
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    Check(calls == 2, "Cancellation discards the deferred B release");
}
Console.WriteLine("Mapping, burst buffering, held states, other controls, driver latency, timers, overload, disconnect, silence recovery and cancellation passed.");

/// <summary>
/// A controllable clock for verifying button timings without sleeping.
/// </summary>
sealed class ManualClock : TimeProvider
{
    public TimeSpan Now { get; set; }
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Now.Ticks;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + Now;
}
