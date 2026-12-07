using static UiText;

/// <summary>
/// Reads buffered Bluetooth input and applies the button scheduler before calling the output device.
/// </summary>
internal static class ControllerInputRelay
{
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(12);

    /// <summary>
    /// Use a dedicated thread because the relay waits on native signals and the output driver can block.
    /// </summary>
    public static Task RunAsync(ControllerReportBuffer reports, Action<ControllerReport> submit,
        Action inputInterrupted, bool paceButtons, CancellationToken cancellationToken) =>
        Task.Factory.StartNew(() => Run(reports, submit, inputInterrupted, paceButtons, cancellationToken),
            cancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>
    /// Wait for the earliest of a new report, cancellation, input silence, or a scheduled button change.
    /// </summary>
    private static void Run(ControllerReportBuffer reports, Action<ControllerReport> submit,
        Action inputInterrupted, bool paceButtons, CancellationToken token)
    {
        var clock = TimeProvider.System;
        using var timer = InputDeadline.Open();
        WaitHandle[] input = [reports.Available, token.WaitHandle];
        WaitHandle[] timed = timer is null ? input : [.. input, timer];
        ButtonOutput? buttons = paceButtons ? new(submit, clock) : null;
        ControllerReport? lastReport = null;
        long lastInput = clock.GetTimestamp();
        // Wait for the first report, then watch for a stall while controls are active.
        // Once the controls have been released, a longer stall restarts Bluetooth.
        TimeSpan? silenceLimit = ConnectionTimeout;
        bool controlsReleased = false;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (reports.IsCompleted)
                break;
            if (reports.TryRead(out var sample))
            {
                if (clock.GetElapsedTime(sample.LastReceived) >= ControllerReportBuffer.InputSilence)
                    continue;
                lastReport = sample.Report;
                lastInput = sample.LastReceived;
                silenceLimit = ControllerReportBuffer.InputSilence;
                controlsReleased = false;
                if (buttons is null)
                    submit(sample.Report);
                else
                    buttons.Receive(sample.Report, sample.Captured, sample.ResetHistory);
                continue;
            }

            TimeSpan? timeUntilSilence = silenceLimit - clock.GetElapsedTime(lastInput);
            if (timeUntilSilence <= TimeSpan.Zero)
            {
                if (lastReport is null || controlsReleased)
                    break;
                if (ControllerState.From(lastReport.Value) == default && buttons?.TimeUntilNextEdge is null)
                    silenceLimit = null;
                else
                {
                    inputInterrupted();
                    buttons = paceButtons ? new(submit, clock) : null;
                    controlsReleased = true;
                    silenceLimit = ConnectionTimeout;
                }
                continue;
            }

            TimeSpan? wait = timeUntilSilence;
            if (buttons?.TimeUntilNextEdge is { } delay)
            {
                if (delay <= TimeSpan.Zero)
                {
                    buttons.FlushDue();
                    continue;
                }
                if (wait is null || delay < wait)
                    wait = delay;
            }

            if (wait is not TimeSpan timeout)
                WaitHandle.WaitAny(input);
            else if (timer?.Arm(timeout) == true)
                WaitHandle.WaitAny(timed);
            else
                WaitHandle.WaitAny(input, (int)Math.Ceiling(timeout.TotalMilliseconds));
        }

        if (lastReport is null)
            throw new TimeoutException(T("No input arrived from the controller. Press HOME to connect and try again.",
                "No llegaron datos del mando. Pulsa HOME para conectarlo y vuelve a intentarlo."));
        if (!controlsReleased)
            inputInterrupted();
    }
}
