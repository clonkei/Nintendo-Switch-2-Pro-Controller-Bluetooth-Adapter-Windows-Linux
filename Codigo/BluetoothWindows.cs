using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

internal sealed class BluetoothWindows : IConexionMando
{
    private static readonly TimeSpan Tiempo = TimeSpan.FromSeconds(12);
    private readonly Channel<(byte Fuerte, byte Suave)> vibracion =
        Channel.CreateBounded<(byte, byte)>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });

    public void Vibrar(byte fuerte, byte suave) => vibracion.Writer.TryWrite((fuerte, suave));

    public async Task LeerAsync(Action<Lectura> informar, CancellationToken cancelar)
    {
        var adaptador = await BluetoothAdapter.GetDefaultAsync().AsTask(cancelar).WaitAsync(Tiempo, cancelar);
        if (adaptador is null || !adaptador.IsLowEnergySupported || adaptador.BluetoothAddress == 0)
            throw new IOException("Activa Bluetooth en un PC con Bluetooth de baja energía.");

        var destino = await BuscarAsync(adaptador.BluetoothAddress, cancelar);
        using var dispositivo = await BluetoothLEDevice.FromBluetoothAddressAsync(destino.Direccion, destino.Tipo)
            .AsTask(cancelar).WaitAsync(Tiempo, cancelar)
            ?? throw new IOException("Windows no pudo abrir la conexión con el mando.");

        var servicios = await dispositivo.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(cancelar).WaitAsync(Tiempo, cancelar);
        Comprobar(servicios.Status, "buscar los servicios del mando");
        try
        {
            var caracteristicas = new Dictionary<Guid, GattCharacteristic>();
            foreach (var servicio in servicios.Services)
            {
                var resultado = await servicio.GetCharacteristicsAsync().AsTask(cancelar).WaitAsync(Tiempo, cancelar);
                if (resultado.Status == GattCommunicationStatus.Success)
                    foreach (var caracteristica in resultado.Characteristics)
                        caracteristicas[caracteristica.Uuid] = caracteristica;
            }

            GattCharacteristic Obtener(string id) => caracteristicas.TryGetValue(Guid.Parse(id), out var valor)
                ? valor : throw new IOException("El mando no ofrece el servicio Bluetooth esperado.");

            var inicio = Obtener("00c5af5d-1964-4e30-8f51-1956f96bd282");
            var entrada = Obtener("ab7de9be-89fe-49ad-828f-118f09df7fd2");
            var comando = Obtener("649d4ac9-8eb7-4e6c-af44-1ea54fe5f005");
            var respuesta = Obtener("c765a961-d9d8-4d36-a20a-5315b111836a");

            using var parametros = SolicitarConexionRapida(dispositivo);
            var respuestas = Channel.CreateBounded<byte[]>(8);
            var lecturas = Channel.CreateBounded<Lectura>(new BoundedChannelOptions(1)
            {
                SingleReader = true,
                FullMode = BoundedChannelFullMode.DropOldest
            });
            respuesta.ValueChanged += (_, args) => respuestas.Writer.TryWrite(Bytes(args.CharacteristicValue));
            entrada.ValueChanged += (_, args) =>
            {
                if (args.CharacteristicValue.Length >= 16)
                    lecturas.Writer.TryWrite(ProtocoloNintendo.Interpretar(Bytes(args.CharacteristicValue)));
            };

            await NotificarAsync(respuesta, cancelar);
            await NotificarAsync(entrada, cancelar);
            await EscribirAsync(inicio, [1, 0], cancelar);

            async Task<byte[]> Enviar(byte codigo, byte paso, byte[] carga)
            {
                await EscribirAsync(comando, ProtocoloNintendo.Trama(codigo, paso, carga), cancelar);
                using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelar);
                limite.CancelAfter(Tiempo);
                try
                {
                    while (true)
                    {
                        var datos = await respuestas.Reader.ReadAsync(limite.Token);
                        if (datos.Length >= 8 && datos[0] == codigo && datos[3] == paso)
                            return datos[8..];
                    }
                }
                catch (OperationCanceledException) when (!cancelar.IsCancellationRequested)
                {
                    throw new TimeoutException("El mando no respondió. Vuelve a abrir el programa y pulsa SYNC.");
                }
            }

            if (destino.Sincronizar)
                await ProtocoloNintendo.RegistrarAsync(adaptador.BluetoothAddress, Enviar);

            await Enviar(0x0C, 2, [3, 0, 0, 0]);
            await Enviar(0x0C, 4, [3, 0, 0, 0]);

            // Patrón fijo de jugador 1. El indicador no necesita confirmar la conexión.
            using (var limiteLuz = CancellationTokenSource.CreateLinkedTokenSource(cancelar))
            {
                limiteLuz.CancelAfter(TimeSpan.FromSeconds(1));
                try
                {
                    await EscribirAsync(comando, ProtocoloNintendo.Trama(0x09, 0x07, [1, 0, 0, 0, 0, 0, 0, 0]), limiteLuz.Token);
                }
                catch (Exception error) when (!cancelar.IsCancellationRequested &&
                    error is IOException or COMException or TimeoutException or OperationCanceledException)
                {
                    Console.Error.WriteLine("No se pudo fijar la luz de jugador del mando.");
                }
            }

            using var detenerVibracion = CancellationTokenSource.CreateLinkedTokenSource(cancelar);
            var salidaVibracion = caracteristicas.TryGetValue(ProtocoloNintendo.CaracteristicaVibracion, out var salida)
                ? EnviarVibracionAsync(salida, detenerVibracion.Token) : Task.CompletedTask;
            using var esperaLectura = CancellationTokenSource.CreateLinkedTokenSource(cancelar);
            try
            {
                while (true)
                {
                    esperaLectura.Token.ThrowIfCancellationRequested();
                    if (!lecturas.Reader.TryRead(out var lectura))
                    {
                        esperaLectura.CancelAfter(Tiempo);
                        lectura = await lecturas.Reader.ReadAsync(esperaLectura.Token);
                        esperaLectura.CancelAfter(Timeout.InfiniteTimeSpan);
                    }

                    informar(lectura);
                }
            }
            catch (OperationCanceledException) when (esperaLectura.IsCancellationRequested && !cancelar.IsCancellationRequested)
            {
                if (dispositivo.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
                    return;
                throw new TimeoutException("La conexión dejó de enviar datos. Vuelve a intentarlo.");
            }
            finally
            {
                detenerVibracion.Cancel();
                await salidaVibracion;
            }
        }
        finally
        {
            foreach (var servicio in servicios.Services)
                servicio.Dispose();
        }
    }

    private async Task EnviarVibracionAsync(GattCharacteristic salida, CancellationToken cancelar)
    {
        (byte Fuerte, byte Suave) efecto = default;
        int secuencia = 0;
        bool detener = false;

        async Task Escribir((byte Fuerte, byte Suave) estado, CancellationToken token)
        {
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(token);
            limite.CancelAfter(TimeSpan.FromSeconds(1));
            await EscribirAsync(salida, ProtocoloNintendo.TramaVibracion(secuencia++, estado.Fuerte, estado.Suave), limite.Token);
        }

        try
        {
            while (true)
            {
                cancelar.ThrowIfCancellationRequested();
                if (efecto == default)
                    efecto = await vibracion.Reader.ReadAsync(cancelar);
                else if (vibracion.Reader.TryRead(out var nuevo))
                    efecto = nuevo;

                if (efecto == default && !detener)
                    continue;

                detener |= efecto != default;
                await Escribir(efecto, cancelar);
                detener = efecto != default;
                if (detener)
                    await Task.Delay(15, cancelar);
            }
        }
        catch (OperationCanceledException) when (cancelar.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or COMException or TimeoutException or OperationCanceledException)
        {
            Console.Error.WriteLine("No se pudo enviar la vibración por Bluetooth.");
        }
        finally
        {
            if (detener)
            {
                try { await Escribir(default, CancellationToken.None); }
                catch (Exception error) when (error is IOException or COMException or TimeoutException or OperationCanceledException) { }
            }
        }
    }

    private static IDisposable? SolicitarConexionRapida(BluetoothLEDevice dispositivo)
    {
        try
        {
            return dispositivo.RequestPreferredConnectionParameters(
                BluetoothLEPreferredConnectionParameters.ThroughputOptimized);
        }
        catch (Exception error) when (error is COMException or NotSupportedException or UnauthorizedAccessException)
        {
            // La conexión puede seguir usando los parámetros negociados por Windows.
            return null;
        }
    }

    private static async Task<(ulong Direccion, BluetoothAddressType Tipo, bool Sincronizar)> BuscarAsync(
        ulong direccionLocal, CancellationToken cancelar)
    {
        var encontrado = new TaskCompletionSource<(ulong, BluetoothAddressType, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var detector = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        detector.Received += (_, evento) =>
        {
            if (!evento.IsConnectable)
                return;

            foreach (var dato in evento.Advertisement.ManufacturerData)
            {
                if (dato.CompanyId != 0x0553)
                    continue;

                var bytes = Bytes(dato.Data);
                if (!ProtocoloNintendo.EsProController2(bytes))
                    continue;

                var anfitrion = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8)) >> 16;
                if (anfitrion == 0 || anfitrion == direccionLocal)
                    encontrado.TrySetResult((evento.BluetoothAddress, evento.BluetoothAddressType, anfitrion == 0));
            }
        };
        detector.Stopped += (_, evento) =>
            encontrado.TrySetException(new IOException($"La búsqueda Bluetooth se detuvo ({evento.Error}). Comprueba que Bluetooth esté activado."));

        try
        {
            detector.Start();
            return await encontrado.Task.WaitAsync(TimeSpan.FromSeconds(45), cancelar);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException("No encontré el mando. Cárgalo, acércalo al PC y vuelve a pulsar SYNC.");
        }
        finally
        {
            detector.Stop();
        }
    }

    private static byte[] Bytes(IBuffer buffer)
    {
        using var lector = DataReader.FromBuffer(buffer);
        var datos = new byte[buffer.Length];
        lector.ReadBytes(datos);
        return datos;
    }

    private static async Task NotificarAsync(GattCharacteristic caracteristica, CancellationToken cancelar) =>
        Comprobar(await caracteristica.WriteClientCharacteristicConfigurationDescriptorAsync(
            GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(cancelar).WaitAsync(Tiempo, cancelar),
            "activar las notificaciones");

    private static async Task EscribirAsync(GattCharacteristic caracteristica, byte[] datos, CancellationToken cancelar)
    {
        using var escritor = new DataWriter();
        escritor.WriteBytes(datos);
        var modo = caracteristica.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)
            ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse;
        Comprobar(await caracteristica.WriteValueAsync(escritor.DetachBuffer(), modo).AsTask(cancelar).WaitAsync(Tiempo, cancelar),
            "enviar una orden al mando");
    }

    private static void Comprobar(GattCommunicationStatus estado, string operacion)
    {
        if (estado != GattCommunicationStatus.Success)
            throw new IOException($"Windows no pudo {operacion} ({estado}).");
    }
}
