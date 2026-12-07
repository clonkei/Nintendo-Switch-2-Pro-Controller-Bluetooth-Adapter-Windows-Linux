using static UiText;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static System.Buffers.Binary.BinaryPrimitives;

/// <summary>
/// Creates a virtual Nintendo Switch Pro controller through Vibepollo's Windows driver.
/// </summary>
internal sealed class VibepolloVirtualController : IVirtualController
{
    // Nonary/libvirtualgamepad ABI v2, include/libvirtualgamepad/protocol.h.
    private static readonly Guid DeviceInterface = new("27debbf5-1d1e-4e9c-906d-d104b1418b2b");
    private const ushort ProtocolVersion = 2;
    private const ushort SwitchProProfile = 7;
    private const uint QueryInfo = 0x22E000;
    private const uint CreateController = 0x22E004;
    private const uint SubmitInput = 0x22E00C;
    private const uint PollFeedback = 0x22E010;
    private const int DeviceBusy = 170;
    private const int NoMoreItems = 259;
    private const ushort ControllerOutput = 5;

    private readonly SafeFileHandle device;
    private readonly byte[] input = Request(28);
    private readonly CancellationTokenSource stop = new();
    private readonly Task listenTask;
    private ControllerState? previous;

    private VibepolloVirtualController(SafeFileHandle device, uint id, Action<byte, byte> rumbleCallback)
    {
        this.device = device;
        WriteUInt32LittleEndian(input.AsSpan(8), id);
        listenTask = Task.Run(() => ListenAsync(id, rumbleCallback));
    }

    /// <summary>
    /// Find the driver, verify its protocol and claim a free slot for the Nintendo profile.
    /// </summary>
    public static VibepolloVirtualController Open(Action<byte, byte> rumbleCallback)
    {
        var interfaceId = DeviceInterface;
        if (CM_Get_Device_Interface_List_SizeW(out uint length, ref interfaceId, null, 0) != 0 || length <= 1)
            throw new IOException(T("The Vibepollo driver was not found. See README-en.md.", "No se encontró el controlador de Vibepollo. Consulta README-es.md."));

        var paths = new char[length];
        if (CM_Get_Device_Interface_ListW(ref interfaceId, null, paths, length, 0) != 0 || paths[0] == '\0')
            throw new IOException(T("Could not locate the Vibepollo driver. See README-en.md.", "No se pudo localizar el controlador de Vibepollo. Consulta README-es.md."));

        string path = new(paths, 0, Array.IndexOf(paths, '\0'));
        var device = CreateFileW(path, 0xC0000000, 3, 0, 3, 0, 0);
        try
        {
            if (device.IsInvalid)
                throw Failure(T("open the Vibepollo driver", "abrir el controlador de Vibepollo"), Marshal.GetLastWin32Error());

            var query = Request(8);
            var info = new byte[28];
            int error = Control(device, QueryInfo, query, info, out uint infoLength);
            if (error != 0)
                throw Failure(T("query the Vibepollo protocol", "consultar el protocolo de Vibepollo"), error);
            if (infoLength != info.Length || !HasValidHeader(info) ||
                ReadUInt16LittleEndian(info.AsSpan(8)) > ProtocolVersion ||
                ReadUInt16LittleEndian(info.AsSpan(10)) < ProtocolVersion ||
                (ReadUInt32LittleEndian(info.AsSpan(12)) & (1u << (SwitchProProfile - 1))) == 0)
                throw new IOException(T("The Vibepollo driver does not offer a Nintendo profile compatible with Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux.", "El controlador de Vibepollo no ofrece un perfil Nintendo compatible con Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux."));

            uint slotCount = Math.Min(16u, ReadUInt32LittleEndian(info.AsSpan(20)));
            var create = Request(16);
            WriteUInt16LittleEndian(create.AsSpan(12), SwitchProProfile);
            for (uint id = 0; id < slotCount; id++)
            {
                WriteUInt32LittleEndian(create.AsSpan(8), id);
                error = Control(device, CreateController, create, null, out _);
                if (error == 0)
                    return new VibepolloVirtualController(device, id, rumbleCallback);
                if (error != DeviceBusy)
                    throw Failure(T("create the Nintendo controller in Vibepollo", "crear el mando Nintendo en Vibepollo"), error);
            }
            throw new IOException(T("No virtual controller slot is available in Vibepollo.", "No hay una posición libre para crear el mando virtual en Vibepollo."));
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public void Submit(ControllerReport report)
    {
        var state = ControllerState.From(report);
        if (state == previous)
            return;

        // The protocol uses the same normalized axes and button mask as XInput.
        WriteUInt32LittleEndian(input.AsSpan(12), state.Buttons);
        WriteInt16LittleEndian(input.AsSpan(16), state.LeftX);
        WriteInt16LittleEndian(input.AsSpan(18), state.LeftY);
        WriteInt16LittleEndian(input.AsSpan(20), state.RightX);
        WriteInt16LittleEndian(input.AsSpan(22), state.RightY);
        input[24] = state.LeftTrigger;
        input[25] = state.RightTrigger;

        int error = Control(device, SubmitInput, input, null, out _);
        if (error != 0)
            throw Failure(T("send input to the Nintendo controller", "enviar entradas al mando Nintendo"), error);
        previous = state;
    }

    /// <summary>
    /// Read game feedback in the background so vibration polling does not block input delivery.
    /// </summary>
    private async Task ListenAsync(uint id, Action<byte, byte> rumbleCallback)
    {
        var request = Request(12);
        WriteUInt32LittleEndian(request.AsSpan(8), id);
        var response = new byte[48];
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(stop.Token))
            {
                int error = Control(device, PollFeedback, request, response, out uint length);
                if (error == NoMoreItems)
                    continue;
                if (error != 0)
                {
                    Console.Error.WriteLine(Failure(T("read vibration from Vibepollo", "leer la vibración de Vibepollo"), error).Message);
                    return;
                }
                if (length == response.Length)
                    ProcessRumble(response, id, rumbleCallback);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    /// <summary>
    /// Accept feedback for this virtual controller and extract the two motor intensities.
    /// </summary>
    private static void ProcessRumble(byte[] response, uint id, Action<byte, byte> rumbleCallback)
    {
        if (!HasValidHeader(response) || ReadUInt32LittleEndian(response.AsSpan(8)) != id)
            return;

        ushort type = ReadUInt16LittleEndian(response.AsSpan(12));
        ushort length = ReadUInt16LittleEndian(response.AsSpan(14));
        // Vibepollo also uses the 32-byte output payload for Switch Pro.
        if ((type, length) is (ControllerOutput, 32) or (1 or 3, 8))
            rumbleCallback(response[17], response[19]);
    }

    public void Dispose()
    {
        stop.Cancel();
        try { listenTask.GetAwaiter().GetResult(); }
        finally
        {
            device.Dispose(); // Closing the handle removes its virtual controllers.
            stop.Dispose();
        }
    }

    /// <summary>
    /// Prepare the shared request header. Length and protocol version are written in little-endian order.
    /// </summary>
    private static byte[] Request(int length)
    {
        var data = new byte[length];
        WriteUInt32LittleEndian(data, (uint)length);
        WriteUInt16LittleEndian(data.AsSpan(4), ProtocolVersion);
        return data;
    }

    private static bool HasValidHeader(byte[] data) =>
        ReadUInt32LittleEndian(data) == data.Length &&
        ReadUInt16LittleEndian(data.AsSpan(4)) == ProtocolVersion &&
        ReadUInt16LittleEndian(data.AsSpan(6)) == 0;

    private static int Control(SafeFileHandle device, uint code, byte[] input, byte[]? output, out uint bytes) =>
        DeviceIoControl(device, code, input, (uint)input.Length, output,
            (uint)(output?.Length ?? 0), out bytes, 0) ? 0 : Marshal.GetLastWin32Error();

    private static IOException Failure(string operation, int code) =>
        new(T($"Could not {operation} (Windows error {code}).", $"No se pudo {operation} (error de Windows {code})."));

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid interfaceId, string? device, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(ref Guid interfaceId, string? device, [Out] char[] paths, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint acceso, uint compartir, nint seguridad, uint mode, uint flags, nint plantilla);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, uint longitudEntrada,
        [Out] byte[]? output, uint longitudSalida, out uint bytes, nint overlapped);
}
