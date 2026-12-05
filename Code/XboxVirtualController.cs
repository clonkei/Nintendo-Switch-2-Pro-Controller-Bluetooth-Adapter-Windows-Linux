using static UiText;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;

internal sealed class XboxVirtualController(ViGEmClient client, Action<byte, byte> rumbleCallback) : IVirtualController
{
    private IXbox360Controller? controller;
    private ControllerState? previous;

    public static XboxVirtualController Open(Action<byte, byte> rumbleCallback)
    {
        try
        {
            return new XboxVirtualController(new ViGEmClient(), rumbleCallback);
        }
        catch (Exception error) when (error is VigemBusNotFoundException or VigemBusVersionMismatchException)
        {
            throw new IOException(T("Install or update ViGEmBus using the official link in README-en.md.", "Instala o actualiza ViGEmBus desde el enlace oficial de README-es.md."), error);
        }
    }

    public void Submit(ControllerReport report)
    {
        var state = ControllerState.From(report);
        if (state == previous)
            return;

        if (controller is null)
        {
            controller = client.CreateXbox360Controller();
            controller.AutoSubmitReport = false;
            controller.FeedbackReceived += (_, effect) => rumbleCallback(effect.LargeMotor, effect.SmallMotor);
            controller.Connect();
        }

        controller.SetButtonsFull(state.Buttons);
        controller.LeftTrigger = state.LeftTrigger;
        controller.RightTrigger = state.RightTrigger;
        controller.LeftThumbX = state.LeftX;
        controller.LeftThumbY = state.LeftY;
        controller.RightThumbX = state.RightX;
        controller.RightThumbY = state.RightY;
        controller.SubmitReport();
        previous = state;
    }

    public void Dispose()
    {
        try
        {
            controller?.Disconnect();
        }
        finally
        {
            try
            {
                (controller as IDisposable)?.Dispose();
            }
            finally
            {
                client.Dispose();
            }
        }
    }
}
