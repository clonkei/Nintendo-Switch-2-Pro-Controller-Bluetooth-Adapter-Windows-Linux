/// <summary>
/// One physical input report. Buttons are a bit mask and stick coordinates use the raw 12-bit range (0–4095).
/// </summary>
internal readonly record struct ControllerReport(uint Buttons, int LeftX, int LeftY, int RightX, int RightY)
{
    public const int StickCenter = 2048;
    public const uint ButtonBMask = 1u << 2;
    public static readonly ControllerReport Neutral = new(0, StickCenter, StickCenter, StickCenter, StickCenter);
    public bool ButtonA => (Buttons & 8) != 0;
    public bool ButtonB => (Buttons & ButtonBMask) != 0;
}

/// <summary>
/// An input source that delivers reports and signals when the current output must be released.
/// </summary>
internal interface IControllerConnection
{
    /// <summary>Reads reports until the connection ends or cancellation is requested.</summary>
    Task ReadAsync(Action<ControllerReport> reportInput, Action inputInterrupted, CancellationToken cancellationToken);
}

/// <summary>
/// An output device that presents physical reports to a game through a supported virtual controller.
/// </summary>
internal interface IVirtualController : IDisposable
{
    /// <summary>Applies the physical report to the virtual device.</summary>
    /// <param name="report">The button and stick state to expose to the game.</param>
    void Submit(ControllerReport report);
}

/// <summary>
/// Owns the reconnect loop. The caller owns the virtual device across reconnects.
/// </summary>
internal sealed class ControllerSession(IControllerConnection connection)
{
    /// <summary>
    /// Retry after a connection closes normally. Setup failures propagate to the caller for display.
    /// </summary>
    /// <param name="reportInput">Receives input reports.</param>
    /// <param name="inputInterrupted">Releases controls when input stops.</param>
    /// <param name="reconnecting">Signals that the connection will be retried.</param>
    /// <param name="cancellationToken">Stops the session and prevents further retries.</param>
    public async Task RunAsync(Action<ControllerReport> reportInput, Action inputInterrupted, Action reconnecting,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await connection.ReadAsync(reportInput, inputInterrupted, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            reconnecting();
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }
    }
}
