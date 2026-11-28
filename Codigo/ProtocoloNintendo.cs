using System.Buffers.Binary;
using System.Security.Cryptography;

internal static class ProtocoloNintendo
{
    public static readonly Guid CaracteristicaVibracion = new("cc483f51-9258-427d-a939-630c31f72b05");

    public static byte[] TramaVibracion(int secuencia, byte fuerte, byte suave)
    {
        // Dos actuadores, cada uno con tres muestras de dos bandas de frecuencia.
        const ulong frecuenciaAlta = 0x187;
        const ulong frecuenciaBaja = 0x112;
        const int amplitudMaxima = 450;
        ulong amplitudAlta = (ulong)((suave * amplitudMaxima + 127) / 255);
        ulong amplitudBaja = (ulong)((fuerte * amplitudMaxima + 127) / 255);
        ulong muestra = frecuenciaAlta | (amplitudAlta << 10) | (frecuenciaBaja << 20) | (amplitudBaja << 30);

        var datos = new byte[33];
        datos[1] = datos[17] = (byte)(0x50 | (secuencia & 15));
        for (int i = 0; i < 5; i++)
        {
            byte valor = (byte)(muestra >> (8 * i));
            datos[2 + i] = datos[7 + i] = datos[12 + i] =
                datos[18 + i] = datos[23 + i] = datos[28 + i] = valor;
        }
        return datos;
    }

    public static bool EsProController2(ReadOnlySpan<byte> datos) =>
        datos.Length >= 16 &&
        BinaryPrimitives.ReadUInt32LittleEndian(datos[3..]) == 0x2069057E;

    public static Lectura Interpretar(ReadOnlySpan<byte> datos) => new(
        BinaryPrimitives.ReadUInt32LittleEndian(datos[4..]),
        datos[10] | (datos[11] & 15) << 8, datos[11] >> 4 | datos[12] << 4,
        datos[13] | (datos[14] & 15) << 8, datos[14] >> 4 | datos[15] << 4);

    public static byte[] Trama(byte comando, byte paso, byte[] carga) =>
        [comando, 0x91, 1, paso, 0, (byte)carga.Length, 0, 0, .. carga];

    public static async Task RegistrarAsync(ulong direccion, Func<byte, byte, byte[], Task<byte[]>> enviar)
    {
        const byte registrar = 0x15;
        var anfitrion = new byte[14];
        anfitrion[1] = 2;
        byte[] direccionLe = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(direccionLe, direccion);
        direccionLe.AsSpan(0, 6).CopyTo(anfitrion.AsSpan(2));
        // Anuncia el mismo adaptador para ambos roles de anfitrión.
        direccionLe.AsSpan(0, 6).CopyTo(anfitrion.AsSpan(8));

        Validar(await enviar(registrar, 1, anfitrion), 9);
        byte[] fragmento = RandomNumberGenerator.GetBytes(16);
        byte[] respuesta = Validar(await enviar(registrar, 4, [0, .. fragmento]), 17);
        byte[] reto = RandomNumberGenerator.GetBytes(16);
        byte[] confirmacion = Validar(await enviar(registrar, 2, [0, .. reto]), 17);
        for (int i = 0; i < fragmento.Length; i++)
            fragmento[i] ^= respuesta[i + 1];

        using var aes = Aes.Create();
        Array.Reverse(fragmento);
        aes.Key = fragmento;
        Array.Reverse(reto);
        if (!CryptographicOperations.FixedTimeEquals(aes.EncryptEcb(reto, PaddingMode.None), confirmacion.AsSpan(1, 16)))
            throw new IOException("El mando no confirmó la sincronización.");

        Validar(await enviar(registrar, 3, [0]), 1);
    }

    private static byte[] Validar(byte[] respuesta, int longitud)
    {
        if (respuesta.Length < longitud || respuesta[0] != 1)
            throw new IOException("El mando rechazó la sincronización. Vuelve a pulsar SYNC.");
        return respuesta;
    }
}
