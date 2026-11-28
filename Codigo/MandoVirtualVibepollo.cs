using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static System.Buffers.Binary.BinaryPrimitives;

internal sealed class MandoVirtualVibepollo : IMandoVirtual
{
    // ABI v2 de Nonary/libvirtualgamepad, include/libvirtualgamepad/protocol.h.
    private static readonly Guid Interfaz = new("27debbf5-1d1e-4e9c-906d-d104b1418b2b");
    private const ushort Version = 2;
    private const ushort PerfilSwitchPro = 7;
    private const uint Consultar = 0x22E000;
    private const uint Crear = 0x22E004;
    private const uint EnviarEstado = 0x22E00C;
    private const uint LeerVibracion = 0x22E010;
    private const int DispositivoOcupado = 170;
    private const int SinMasEntradas = 259;
    private const ushort SalidaMando = 5;

    private readonly SafeFileHandle dispositivo;
    private readonly byte[] entrada = Solicitud(28);
    private readonly CancellationTokenSource detener = new();
    private readonly Task escuchar;
    private EstadoXbox? anterior;

    private MandoVirtualVibepollo(SafeFileHandle dispositivo, uint id, Action<byte, byte> vibrar)
    {
        this.dispositivo = dispositivo;
        WriteUInt32LittleEndian(entrada.AsSpan(8), id);
        escuchar = Task.Run(() => EscucharAsync(id, vibrar));
    }

    public static MandoVirtualVibepollo Abrir(Action<byte, byte> vibrar)
    {
        var interfaz = Interfaz;
        if (CM_Get_Device_Interface_List_SizeW(out uint longitud, ref interfaz, null, 0) != 0 || longitud <= 1)
            throw new IOException("No se encontró el controlador de Vibepollo. Consulta README-es.md.");

        var lista = new char[longitud];
        if (CM_Get_Device_Interface_ListW(ref interfaz, null, lista, longitud, 0) != 0 || lista[0] == '\0')
            throw new IOException("No se pudo localizar el controlador de Vibepollo. Consulta README-es.md.");

        string ruta = new(lista, 0, Array.IndexOf(lista, '\0'));
        var dispositivo = CreateFileW(ruta, 0xC0000000, 3, 0, 3, 0, 0);
        try
        {
            if (dispositivo.IsInvalid)
                throw Fallo("abrir el controlador de Vibepollo", Marshal.GetLastWin32Error());

            var consulta = Solicitud(8);
            var informacion = new byte[28];
            int error = Orden(dispositivo, Consultar, consulta, informacion, out uint longitudInfo);
            if (error != 0)
                throw Fallo("consultar el protocolo de Vibepollo", error);
            if (longitudInfo != informacion.Length || !CabeceraValida(informacion) ||
                ReadUInt16LittleEndian(informacion.AsSpan(8)) > Version ||
                ReadUInt16LittleEndian(informacion.AsSpan(10)) < Version ||
                (ReadUInt32LittleEndian(informacion.AsSpan(12)) & (1u << (PerfilSwitchPro - 1))) == 0)
                throw new IOException("El controlador de Vibepollo no ofrece un perfil Nintendo compatible con Mando Directo.");

            uint limite = Math.Min(16u, ReadUInt32LittleEndian(informacion.AsSpan(20)));
            var crear = Solicitud(16);
            WriteUInt16LittleEndian(crear.AsSpan(12), PerfilSwitchPro);
            for (uint id = 0; id < limite; id++)
            {
                WriteUInt32LittleEndian(crear.AsSpan(8), id);
                error = Orden(dispositivo, Crear, crear, null, out _);
                if (error == 0)
                    return new MandoVirtualVibepollo(dispositivo, id, vibrar);
                if (error != DispositivoOcupado)
                    throw Fallo("crear el mando Nintendo en Vibepollo", error);
            }
            throw new IOException("No hay una posición libre para crear el mando virtual en Vibepollo.");
        }
        catch
        {
            dispositivo.Dispose();
            throw;
        }
    }

    public void Enviar(Lectura lectura)
    {
        var estado = EstadoXbox.Desde(lectura);
        if (estado == anterior)
            return;

        // El protocolo usa la misma máscara y los mismos ejes normalizados que XInput.
        WriteUInt32LittleEndian(entrada.AsSpan(12), estado.Botones);
        WriteInt16LittleEndian(entrada.AsSpan(16), estado.IzquierdaX);
        WriteInt16LittleEndian(entrada.AsSpan(18), estado.IzquierdaY);
        WriteInt16LittleEndian(entrada.AsSpan(20), estado.DerechaX);
        WriteInt16LittleEndian(entrada.AsSpan(22), estado.DerechaY);
        entrada[24] = estado.GatilloIzquierdo;
        entrada[25] = estado.GatilloDerecho;

        int error = Orden(dispositivo, EnviarEstado, entrada, null, out _);
        if (error != 0)
            throw Fallo("enviar entradas al mando Nintendo", error);
        anterior = estado;
    }

    private async Task EscucharAsync(uint id, Action<byte, byte> vibrar)
    {
        var peticion = Solicitud(12);
        WriteUInt32LittleEndian(peticion.AsSpan(8), id);
        var respuesta = new byte[48];
        using var reloj = new PeriodicTimer(TimeSpan.FromMilliseconds(15));
        try
        {
            while (await reloj.WaitForNextTickAsync(detener.Token))
            {
                int error = Orden(dispositivo, LeerVibracion, peticion, respuesta, out uint longitud);
                if (error == SinMasEntradas)
                    continue;
                if (error != 0)
                {
                    Console.Error.WriteLine(Fallo("leer la vibración de Vibepollo", error).Message);
                    return;
                }
                if (longitud == respuesta.Length)
                    ProcesarVibracion(respuesta, id, vibrar);
            }
        }
        catch (OperationCanceledException) when (detener.IsCancellationRequested) { }
    }

    private static void ProcesarVibracion(byte[] respuesta, uint id, Action<byte, byte> vibrar)
    {
        if (!CabeceraValida(respuesta) || ReadUInt32LittleEndian(respuesta.AsSpan(8)) != id)
            return;

        ushort tipo = ReadUInt16LittleEndian(respuesta.AsSpan(12));
        ushort longitud = ReadUInt16LittleEndian(respuesta.AsSpan(14));
        // Vibepollo usa el paquete de salida de 32 bytes también para Switch Pro.
        if ((tipo, longitud) is (SalidaMando, 32) or (1 or 3, 8))
            vibrar(respuesta[17], respuesta[19]);
    }

    public void Dispose()
    {
        detener.Cancel();
        try { escuchar.GetAwaiter().GetResult(); }
        finally
        {
            dispositivo.Dispose(); // El controlador retira los mandos asociados al cerrar el identificador.
            detener.Dispose();
        }
    }

    private static byte[] Solicitud(int longitud)
    {
        var datos = new byte[longitud];
        WriteUInt32LittleEndian(datos, (uint)longitud);
        WriteUInt16LittleEndian(datos.AsSpan(4), Version);
        return datos;
    }

    private static bool CabeceraValida(byte[] datos) =>
        ReadUInt32LittleEndian(datos) == datos.Length &&
        ReadUInt16LittleEndian(datos.AsSpan(4)) == Version &&
        ReadUInt16LittleEndian(datos.AsSpan(6)) == 0;

    private static int Orden(SafeFileHandle dispositivo, uint codigo, byte[] entrada, byte[]? salida, out uint bytes) =>
        DeviceIoControl(dispositivo, codigo, entrada, (uint)entrada.Length, salida,
            (uint)(salida?.Length ?? 0), out bytes, 0) ? 0 : Marshal.GetLastWin32Error();

    private static IOException Fallo(string operacion, int codigo) =>
        new($"No se pudo {operacion}. {new Win32Exception(codigo).Message} (código {codigo}).");

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint longitud, ref Guid interfaz, string? dispositivo, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(ref Guid interfaz, string? dispositivo, [Out] char[] lista, uint longitud, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string ruta, uint acceso, uint compartir, nint seguridad, uint modo, uint flags, nint plantilla);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle dispositivo, uint codigo, byte[] entrada, uint longitudEntrada,
        [Out] byte[]? salida, uint longitudSalida, out uint bytes, nint overlapped);
}
