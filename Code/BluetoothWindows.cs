using static UiText;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

internal sealed class BluetoothWindows : IControllerConnection
{
    private static readonly TimeSpan TimeoutPeriod = TimeSpan.FromSeconds(12);
    private readonly Channel<(byte Strong, byte Weak)> rumble =
        Channel.CreateBounded<(byte, byte)>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });

    public void SetRumble(byte strong, byte weak) => rumble.Writer.TryWrite((strong, weak));

    public async Task ReadAsync(Action<ControllerReport> reportInput, CancellationToken cancellationToken)
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken);
        if (adapter is null || !adapter.IsLowEnergySupported || adapter.BluetoothAddress == 0)
            throw new IOException(T("Turn on Bluetooth on a PC that supports Bluetooth Low Energy.", "Activa Bluetooth en un PC con Bluetooth de baja energía."));

        var target = await FindAsync(adapter.BluetoothAddress, cancellationToken);
        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(target.Address, target.AddressType)
            .AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken)
            ?? throw new IOException(T("Windows could not connect to the controller.", "Windows no pudo abrir la conexión con el mando."));

        var services = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken);
        EnsureSuccess(services.Status, T("discover the controller services", "buscar los servicios del mando"));
        try
        {
            var characteristics = new Dictionary<Guid, GattCharacteristic>();
            foreach (var service in services.Services)
            {
                var result = await service.GetCharacteristicsAsync().AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken);
                if (result.Status == GattCommunicationStatus.Success)
                    foreach (var characteristic in result.Characteristics)
                        characteristics[characteristic.Uuid] = characteristic;
            }

            GattCharacteristic GetCharacteristic(string id) => characteristics.TryGetValue(Guid.Parse(id), out var value)
                ? value : throw new IOException(T("The controller does not expose the expected Bluetooth service.", "El mando no ofrece el servicio Bluetooth esperado."));

            var initialize = GetCharacteristic("00c5af5d-1964-4e30-8f51-1956f96bd282");
            var input = GetCharacteristic("ab7de9be-89fe-49ad-828f-118f09df7fd2");
            var command = GetCharacteristic("649d4ac9-8eb7-4e6c-af44-1ea54fe5f005");
            var response = GetCharacteristic("c765a961-d9d8-4d36-a20a-5315b111836a");

            using var parameters = RequestFastConnection(device);
            var responses = Channel.CreateBounded<byte[]>(8);
            var reports = Channel.CreateBounded<ControllerReport>(new BoundedChannelOptions(1)
            {
                SingleReader = true,
                FullMode = BoundedChannelFullMode.DropOldest
            });
            response.ValueChanged += (_, args) => responses.Writer.TryWrite(Bytes(args.CharacteristicValue));
            input.ValueChanged += (_, args) =>
            {
                if (args.CharacteristicValue.Length >= 16)
                    reports.Writer.TryWrite(NintendoProtocol.Parse(Bytes(args.CharacteristicValue)));
            };

            await SubscribeAsync(response, cancellationToken);
            await SubscribeAsync(input, cancellationToken);
            await WriteAsync(initialize, [1, 0], cancellationToken);

            async Task<byte[]> Submit(byte code, byte step, byte[] payload)
            {
                await WriteAsync(command, NintendoProtocol.CommandPacket(code, step, payload), cancellationToken);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                deadline.CancelAfter(TimeoutPeriod);
                try
                {
                    while (true)
                    {
                        var data = await responses.Reader.ReadAsync(deadline.Token);
                        if (data.Length >= 8 && data[0] == code && data[3] == step)
                            return data[8..];
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException(T("The controller did not respond. Restart the app and press SYNC.", "El mando no respondió. Vuelve a abrir el programa y pulsa SYNC."));
                }
            }

            if (target.Pair)
                await NintendoProtocol.RegisterAsync(adapter.BluetoothAddress, Submit);

            await Submit(0x0C, 2, [3, 0, 0, 0]);
            await Submit(0x0C, 4, [3, 0, 0, 0]);

            // Steady player 1 light. It does not need to acknowledge the connection.
            using (var ledDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                ledDeadline.CancelAfter(TimeSpan.FromSeconds(1));
                try
                {
                    await WriteAsync(command, NintendoProtocol.CommandPacket(0x09, 0x07, [1, 0, 0, 0, 0, 0, 0, 0]), ledDeadline.Token);
                }
                catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
                    error is IOException or COMException or TimeoutException or OperationCanceledException)
                {
                    Console.Error.WriteLine(T("Could not set the controller's player light.", "No se pudo fijar la luz de jugador del mando."));
                }
            }

            using var stopRumble = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var rumbleTask = characteristics.TryGetValue(NintendoProtocol.RumbleCharacteristic, out var output)
                ? SendRumbleAsync(output, stopRumble.Token) : Task.CompletedTask;
            using var readDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            try
            {
                while (true)
                {
                    readDeadline.Token.ThrowIfCancellationRequested();
                    if (!reports.Reader.TryRead(out var report))
                    {
                        readDeadline.CancelAfter(TimeoutPeriod);
                        report = await reports.Reader.ReadAsync(readDeadline.Token);
                        readDeadline.CancelAfter(Timeout.InfiniteTimeSpan);
                    }

                    reportInput(report);
                }
            }
            catch (OperationCanceledException) when (readDeadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                if (device.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
                    return;
                throw new TimeoutException(T("The controller stopped sending data. Try again.", "La conexión dejó de enviar datos. Vuelve a intentarlo."));
            }
            finally
            {
                stopRumble.Cancel();
                await rumbleTask;
            }
        }
        finally
        {
            foreach (var service in services.Services)
                service.Dispose();
        }
    }

    private async Task SendRumbleAsync(GattCharacteristic output, CancellationToken cancellationToken)
    {
        (byte Strong, byte Weak) effect = default;
        int sequence = 0;
        bool stop = false;

        async Task Write((byte Strong, byte Weak) state, CancellationToken token)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(1));
            await WriteAsync(output, NintendoProtocol.RumblePacket(sequence++, state.Strong, state.Weak), deadline.Token);
        }

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (effect == default)
                    effect = await rumble.Reader.ReadAsync(cancellationToken);
                else if (rumble.Reader.TryRead(out var next))
                    effect = next;

                if (effect == default && !stop)
                    continue;

                stop |= effect != default;
                await Write(effect, cancellationToken);
                stop = effect != default;
                if (stop)
                    await Task.Delay(15, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or COMException or TimeoutException or OperationCanceledException)
        {
            Console.Error.WriteLine(T("Could not send vibration over Bluetooth.", "No se pudo enviar la vibración por Bluetooth."));
        }
        finally
        {
            if (stop)
            {
                try { await Write(default, CancellationToken.None); }
                catch (Exception error) when (error is IOException or COMException or TimeoutException or OperationCanceledException) { }
            }
        }
    }

    private static IDisposable? RequestFastConnection(BluetoothLEDevice device)
    {
        try
        {
            return device.RequestPreferredConnectionParameters(
                BluetoothLEPreferredConnectionParameters.ThroughputOptimized);
        }
        catch (Exception error) when (error is COMException or NotSupportedException or UnauthorizedAccessException)
        {
            // Keep the connection parameters negotiated by Windows.
            return null;
        }
    }

    private static async Task<(ulong Address, BluetoothAddressType AddressType, bool Pair)> FindAsync(
        ulong localAddress, CancellationToken cancellationToken)
    {
        var found = new TaskCompletionSource<(ulong, BluetoothAddressType, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, eventArgs) =>
        {
            if (!eventArgs.IsConnectable)
                return;

            foreach (var manufacturerData in eventArgs.Advertisement.ManufacturerData)
            {
                if (manufacturerData.CompanyId != 0x0553)
                    continue;

                var bytes = Bytes(manufacturerData.Data);
                if (!NintendoProtocol.IsProController2(bytes))
                    continue;

                var host = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8)) >> 16;
                if (host == 0 || host == localAddress)
                    found.TrySetResult((eventArgs.BluetoothAddress, eventArgs.BluetoothAddressType, host == 0));
            }
        };
        watcher.Stopped += (_, eventArgs) =>
            found.TrySetException(new IOException(T(
                $"Bluetooth discovery stopped ({eventArgs.Error}). Check that Bluetooth is enabled.",
                $"La búsqueda Bluetooth se detuvo ({eventArgs.Error}). Comprueba que Bluetooth esté activado.")));

        try
        {
            watcher.Start();
            return await found.Task.WaitAsync(TimeSpan.FromSeconds(45), cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(T("Controller not found. Charge it, move it closer to the PC, and press SYNC again.", "No encontré el mando. Cárgalo, acércalo al PC y vuelve a pulsar SYNC."));
        }
        finally
        {
            watcher.Stop();
        }
    }

    private static byte[] Bytes(IBuffer buffer)
    {
        using var reader = DataReader.FromBuffer(buffer);
        var data = new byte[buffer.Length];
        reader.ReadBytes(data);
        return data;
    }

    private static async Task SubscribeAsync(GattCharacteristic characteristic, CancellationToken cancellationToken) =>
        EnsureSuccess(await characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
            GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken),
            T("enable notifications", "activar las notificaciones"));

    private static async Task WriteAsync(GattCharacteristic characteristic, byte[] data, CancellationToken cancellationToken)
    {
        using var writer = new DataWriter();
        writer.WriteBytes(data);
        var mode = characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)
            ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse;
        EnsureSuccess(await characteristic.WriteValueAsync(writer.DetachBuffer(), mode).AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken),
            T("send a command to the controller", "enviar una orden al mando"));
    }

    private static void EnsureSuccess(GattCommunicationStatus state, string operation)
    {
        if (state != GattCommunicationStatus.Success)
            throw new IOException(T($"Windows could not {operation} ({state}).", $"Windows no pudo {operation} ({state})."));
    }
}
