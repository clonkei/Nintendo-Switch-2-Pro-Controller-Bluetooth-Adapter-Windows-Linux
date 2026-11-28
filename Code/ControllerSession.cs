internal readonly record struct ControllerReport(uint Buttons, int LeftX, int LeftY, int RightX, int RightY)
{
    public bool ButtonA => (Buttons & 8) != 0;
}

internal interface IControllerConnection
{
    Task ReadAsync(Action<ControllerReport> reportInput, CancellationToken cancellationToken);
}

internal interface IVirtualController : IDisposable
{
    void Submit(ControllerReport report);
}

internal sealed class ControllerSession(IControllerConnection connection)
{
    public Task RunAsync(Action<ControllerReport> display, CancellationToken cancellationToken) =>
        connection.ReadAsync(display, cancellationToken);
}
