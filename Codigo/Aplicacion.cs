internal readonly record struct Lectura(uint Botones, int IzquierdaX, int IzquierdaY, int DerechaX, int DerechaY)
{
    public bool BotonA => (Botones & 8) != 0;
}

internal interface IConexionMando
{
    Task LeerAsync(Action<Lectura> informar, CancellationToken cancelar);
}

internal interface IMandoVirtual : IDisposable
{
    void Enviar(Lectura lectura);
}

internal sealed class ProbarMando(IConexionMando conexion)
{
    public Task EjecutarAsync(Action<Lectura> mostrar, CancellationToken cancelar) =>
        conexion.LeerAsync(mostrar, cancelar);
}
