using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;

internal sealed class MandoVirtualWindows(ViGEmClient cliente, Action<byte, byte> vibrar) : IMandoVirtual
{
    private IXbox360Controller? mando;
    private EstadoXbox? anterior;

    public static MandoVirtualWindows Abrir(Action<byte, byte> vibrar)
    {
        try
        {
            return new MandoVirtualWindows(new ViGEmClient(), vibrar);
        }
        catch (Exception error) when (error is VigemBusNotFoundException or VigemBusVersionMismatchException)
        {
            throw new IOException("Instala o actualiza ViGEmBus desde el enlace oficial de README-es.md.", error);
        }
    }

    public void Enviar(Lectura lectura)
    {
        var estado = EstadoXbox.Desde(lectura);
        if (estado == anterior)
            return;

        if (mando is null)
        {
            mando = cliente.CreateXbox360Controller();
            mando.AutoSubmitReport = false;
            mando.FeedbackReceived += (_, efecto) => vibrar(efecto.LargeMotor, efecto.SmallMotor);
            mando.Connect();
        }

        mando.SetButtonsFull(estado.Botones);
        mando.LeftTrigger = estado.GatilloIzquierdo;
        mando.RightTrigger = estado.GatilloDerecho;
        mando.LeftThumbX = estado.IzquierdaX;
        mando.LeftThumbY = estado.IzquierdaY;
        mando.RightThumbX = estado.DerechaX;
        mando.RightThumbY = estado.DerechaY;
        mando.SubmitReport();
        anterior = estado;
    }

    public void Dispose()
    {
        try
        {
            mando?.Disconnect();
        }
        finally
        {
            try
            {
                (mando as IDisposable)?.Dispose();
            }
            finally
            {
                cliente.Dispose();
            }
        }
    }
}
