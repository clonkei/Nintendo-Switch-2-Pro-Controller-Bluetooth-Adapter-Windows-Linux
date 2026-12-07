using static UiText;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

/// <summary>
/// Finds and initializes the physical controller over Bluetooth LE, then relays input and vibration.
/// </summary>
internal sealed class BluetoothWindows(bool paceButtons) : IControllerConnection
{
    private static readonly TimeSpan TimeoutPeriod = TimeSpan.FromSeconds(12);
    /// <summary>
    /// Vibration updates replace one another. Only the newest motor intensities need to be sent.
    /// </summary>
    private readonly Channel<(byte Strong, byte Weak)> rumble =
        Channel.CreateBounded<(byte, byte)>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });

    public void SetRumble(byte strong, byte weak) => rumble.Writer.TryWrite((strong, weak));

    /// <summary>
    /// Open one Bluetooth connection. Keep its GATT resources alive until input streaming finishes.
    /// </summary>
    /// <param name="reportInput">Receives input reports for the current connection.</param>
    /// <param name="inputInterrupted">Releases virtual controls when input stops.</param>
    /// <param name="cancellationToken">Cancels the connection and its input loop.</param>
    /// <returns>A task that completes when the connection closes.</returns>
    public async Task ReadAsync(Action<ControllerReport> reportInput, Action inputInterrupted, CancellationToken cancellationToken)
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken);
        if (adapter is null || !adapter.IsLowEnergySupported || adapter.BluetoothAddress == 0)
            throw new IOException(T("Turn on Bluetooth on a PC that supports Bluetooth Low Energy.", "Activa Bluetooth en un PC con Bluetooth de baja energía."));

        var target = await FindAsync(adapter.BluetoothAddress, cancellationToken);
        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(target.Address, target.AddressType)
            .AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken)
            ?? throw new IOException(T("Windows could not connect to the controller.", "Windows no pudo abrir la conexión con el mando."));

        var services = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken);
        try
        {
            EnsureSuccess(services.Status, T("discover the controller services", "buscar los servicios del mando"));
            var characteristics = await DiscoverCharacteristicsAsync(services.Services, cancellationToken);

            GattCharacteristic GetCharacteristic(Guid id) => characteristics.TryGetValue(id, out var value)
                ? value : throw new IOException(T("The controller does not expose the expected Bluetooth service.", "El mando no ofrece el servicio Bluetooth esperado."));

            var initialize = GetCharacteristic(NintendoProtocol.InitializeCharacteristic);
            var input = GetCharacteristic(NintendoProtocol.InputCharacteristic);
            var command = GetCharacteristic(NintendoProtocol.CommandCharacteristic);
            var response = GetCharacteristic(NintendoProtocol.ResponseCharacteristic);

            using var preferredInterval = RequestLowLatency(device);

            var responses = Channel.CreateBounded<byte[]>(8);
            using var reports = new ControllerReportBuffer();
            void ReceiveResponse(GattCharacteristic _, GattValueChangedEventArgs args) =>
                responses.Writer.TryWrite(Bytes(args.CharacteristicValue));

            void ReceiveReport(GattCharacteristic _, GattValueChangedEventArgs args)
            {
                var value = args.CharacteristicValue;
                if (value.Length >= 16)
                    reports.Write(NintendoProtocol.Parse(Bytes(value)), args.Timestamp);
            }

            Task<byte[]> SendCommand(byte code, byte step, byte[] payload) =>
                SendCommandAsync(command, responses.Reader, code, step, payload, cancellationToken);

            response.ValueChanged += ReceiveResponse;
            try
            {
                input.ValueChanged += ReceiveReport;
                try
                {
                    await SubscribeAsync(response, cancellationToken);
                    await SubscribeAsync(input, cancellationToken);
                    await WriteAsync(initialize, [1, 0], cancellationToken);

                    if (target.Pair)
                        await NintendoProtocol.RegisterAsync(adapter.BluetoothAddress, SendCommand);

                    await NintendoProtocol.EnableInputAsync(SendCommand);
                    await SetPlayerLightAsync(command, cancellationToken);
                    await StreamInputAsync(device, reports, characteristics.GetValueOrDefault(NintendoProtocol.RumbleCharacteristic),
                        reportInput, inputInterrupted, cancellationToken);
                }
                finally
                {
                    input.ValueChanged -= ReceiveReport;
                }
            }
            finally
            {
                response.ValueChanged -= ReceiveResponse;
            }
        }
        finally
        {
            foreach (var service in services.Services)
                service.Dispose();
        }
    }

    /// <summary>
    /// Index the device's GATT endpoints by UUID so protocol operations can find them by name.
    /// </summary>
    private static async Task<Dictionary<Guid, GattCharacteristic>> DiscoverCharacteristicsAsync(
        IReadOnlyList<GattDeviceService> services, CancellationToken cancellationToken)
    {
        var characteristics = new Dictionary<Guid, GattCharacteristic>();
        foreach (var service in services)
        {
            var result = await service.GetCharacteristicsAsync().AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken);
            if (result.Status == GattCommunicationStatus.Success)
                foreach (var characteristic in result.Characteristics)
                    characteristics[characteristic.Uuid] = characteristic;
        }
        return characteristics;
    }

    /// <summary>
    /// Send a Nintendo command and return the payload of the matching response.
    /// </summary>
    private static async Task<byte[]> SendCommandAsync(GattCharacteristic command, ChannelReader<byte[]> responses,
        byte code, byte step, byte[] payload, CancellationToken cancellationToken)
    {
        await WriteAsync(command, NintendoProtocol.CommandPacket(code, step, payload), cancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeoutPeriod);
        try
        {
            while (true)
            {
                var data = await responses.ReadAsync(deadline.Token);
                // Other replies can arrive while a command is waiting.
                if (data.Length >= 8 && data[0] == code && data[3] == step)
                    return data[8..];
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(T("The controller did not respond. Restart the app and press SYNC.", "El mando no respondió. Vuelve a abrir el programa y pulsa SYNC."));
        }
    }

    /// <summary>
    /// Ask Windows for a shorter connection interval. Unsupported requests fall back to the negotiated settings.
    /// </summary>
    private static BluetoothLEPreferredConnectionParametersRequest? RequestLowLatency(BluetoothLEDevice device)
    {
        try
        {
            // Keep the request alive throughout streaming. At 60 ms, a quick
            // release can fall entirely between two controller reports.
            return device.RequestPreferredConnectionParameters(BluetoothLEPreferredConnectionParameters.ThroughputOptimized);
        }
        catch (Exception error) when (error is COMException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task SetPlayerLightAsync(GattCharacteristic command, CancellationToken cancellationToken)
    {
        // Steady player 1 light. It does not need to acknowledge the connection.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            await WriteAsync(command, NintendoProtocol.CommandPacket(0x09, 0x07, [1, 0, 0, 0, 0, 0, 0, 0]), deadline.Token);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is IOException or COMException or TimeoutException or OperationCanceledException)
        {
            Console.Error.WriteLine(T("Could not set the controller's player light.", "No se pudo fijar la luz de jugador del mando."));
        }
    }

    /// <summary>
    /// Forward gameplay input and run vibration independently for the lifetime of the Bluetooth connection.
    /// </summary>
    private async Task StreamInputAsync(BluetoothLEDevice device, ControllerReportBuffer reports,
        GattCharacteristic? output, Action<ControllerReport> reportInput, Action inputInterrupted, CancellationToken cancellationToken)
    {
        void ConnectionChanged(BluetoothLEDevice sender, object? _)
        {
            if (sender.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
                reports.Complete();
        }

        using var stopRumble = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var rumbleTask = Task.CompletedTask;
        device.ConnectionStatusChanged += ConnectionChanged;
        try
        {
            // Keep the latest initial state without replaying button changes from the handshake.
            reports.StartStreaming();
            ConnectionChanged(device, null);
            // Discard any vibration queued while the previous Bluetooth connection was offline.
            rumble.Reader.TryRead(out _);
            if (output is not null)
                rumbleTask = SendRumbleAsync(device, output, stopRumble.Token);

            await ControllerInputRelay.RunAsync(reports, reportInput, () =>
            {
                SetRumble(0, 0);
                inputInterrupted();
            }, paceButtons, cancellationToken);
        }
        finally
        {
            reports.Complete();
            stopRumble.Cancel();
            try { await rumbleTask; }
            finally { device.ConnectionStatusChanged -= ConnectionChanged; }
        }
    }

    /// <summary>
    /// Refresh a running effect and send a final zero-amplitude packet when the effect or session ends.
    /// </summary>
    private async Task SendRumbleAsync(BluetoothLEDevice device, GattCharacteristic output, CancellationToken cancellationToken)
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
                try
                {
                    if (device.ConnectionStatus == BluetoothConnectionStatus.Connected)
                        await Write(default, CancellationToken.None);
                }
                catch (Exception error) when (error is IOException or COMException or TimeoutException or OperationCanceledException) { }
            }
        }
    }

    /// <summary>
    /// Find a connectable controller that is unpaired or already registered to this Bluetooth adapter.
    /// </summary>
    private static async Task<(ulong Address, BluetoothAddressType AddressType, bool Pair)> FindAsync(
        ulong localAddress, CancellationToken cancellationToken)
    {
        var found = new TaskCompletionSource<(ulong, BluetoothAddressType, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        void ReceiveAdvertisement(BluetoothLEAdvertisementWatcher _, BluetoothLEAdvertisementReceivedEventArgs eventArgs)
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
        }

        void ScanStopped(BluetoothLEAdvertisementWatcher _, BluetoothLEAdvertisementWatcherStoppedEventArgs eventArgs) =>
            found.TrySetException(new IOException(T(
                $"Bluetooth discovery stopped ({eventArgs.Error}). Check that Bluetooth is enabled.",
                $"La búsqueda Bluetooth se detuvo ({eventArgs.Error}). Comprueba que Bluetooth esté activado.")));

        watcher.Received += ReceiveAdvertisement;
        watcher.Stopped += ScanStopped;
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
            watcher.Received -= ReceiveAdvertisement;
            watcher.Stopped -= ScanStopped;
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

    /// <summary>
    /// A GATT notification lets the controller push updates without the PC polling for each report.
    /// </summary>
    private static async Task SubscribeAsync(GattCharacteristic characteristic, CancellationToken cancellationToken) =>
        EnsureSuccess(await characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
            GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(cancellationToken).WaitAsync(TimeoutPeriod, cancellationToken),
            T("enable notifications", "activar las notificaciones"));

    /// <summary>
    /// Use a write without acknowledgement when the endpoint supports it, with a bounded wait in either case.
    /// </summary>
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
