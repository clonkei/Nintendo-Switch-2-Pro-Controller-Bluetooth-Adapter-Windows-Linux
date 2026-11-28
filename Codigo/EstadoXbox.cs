internal readonly record struct EstadoXbox(ushort Botones, byte GatilloIzquierdo, byte GatilloDerecho,
    short IzquierdaX, short IzquierdaY, short DerechaX, short DerechaY)
{
    // Disposición física: sur, este, oeste, norte. La cruceta empieza en el bit 0 de XInput.
    private static readonly (int Nintendo, ushort Xbox)[] Mapa =
    [
        (17, 0x0001), (16, 0x0002), (19, 0x0004), (18, 0x0008),
        (9, 0x0010), (8, 0x0020), (11, 0x0040), (10, 0x0080),
        (22, 0x0100), (6, 0x0200), (12, 0x0400),
        (2, 0x1000), (3, 0x2000), (0, 0x4000), (1, 0x8000)
    ];

    public static EstadoXbox Desde(Lectura lectura)
    {
        ushort botones = 0;
        foreach (var (nintendo, xbox) in Mapa)
        {
            if (Pulsado(lectura, nintendo))
                botones |= xbox;
        }

        return new EstadoXbox(botones,
            Pulsado(lectura, 23) ? byte.MaxValue : (byte)0,
            Pulsado(lectura, 7) ? byte.MaxValue : (byte)0,
            Eje(lectura.IzquierdaX), Eje(lectura.IzquierdaY),
            Eje(lectura.DerechaX), Eje(lectura.DerechaY));
    }

    private static bool Pulsado(Lectura lectura, int bit) => (lectura.Botones & (1u << bit)) != 0;

    private static short Eje(int valor)
    {
        const int zonaMuerta = 120;
        const int centro = 2048;
        int desplazamiento = Math.Clamp(valor, 0, 4095) - centro;
        int magnitud = Math.Max(0, Math.Abs(desplazamiento) - zonaMuerta);
        int alcance = (desplazamiento > 0 ? 2047 : 2048) - zonaMuerta;
        return (short)(Math.Sign(desplazamiento) * magnitud * short.MaxValue / alcance);
    }
}
