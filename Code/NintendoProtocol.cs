using static UiText;
using System.Buffers.Binary;
using System.Security.Cryptography;

/// <summary>
/// Encodes and decodes Nintendo's Bluetooth messages. Connection handling belongs to BluetoothWindows.
/// </summary>
internal static class NintendoProtocol
{
    public static readonly Guid InitializeCharacteristic = new("00c5af5d-1964-4e30-8f51-1956f96bd282");
    public static readonly Guid InputCharacteristic = new("ab7de9be-89fe-49ad-828f-118f09df7fd2");
    public static readonly Guid CommandCharacteristic = new("649d4ac9-8eb7-4e6c-af44-1ea54fe5f005");
    public static readonly Guid ResponseCharacteristic = new("c765a961-d9d8-4d36-a20a-5315b111836a");
    public static readonly Guid RumbleCharacteristic = new("cc483f51-9258-427d-a939-630c31f72b05");

    public static byte[] RumblePacket(int sequence, byte strong, byte weak)
    {
        // Two actuators, each with three samples containing two frequency bands.
        const ulong highFrequency = 0x187;
        const ulong lowFrequency = 0x112;
        const int maxAmplitude = 450;
        ulong highAmplitude = (ulong)((weak * maxAmplitude + 127) / 255);
        ulong lowAmplitude = (ulong)((strong * maxAmplitude + 127) / 255);
        ulong sample = highFrequency | (highAmplitude << 10) | (lowFrequency << 20) | (lowAmplitude << 30);

        var data = new byte[33];
        data[1] = data[17] = (byte)(0x50 | (sequence & 15));
        for (int i = 0; i < 5; i++)
        {
            byte value = (byte)(sample >> (8 * i));
            data[2 + i] = data[7 + i] = data[12 + i] =
                data[18 + i] = data[23 + i] = data[28 + i] = value;
        }
        return data;
    }

    /// <summary>
    /// Check the vendor and product bytes in the controller's manufacturer data.
    /// </summary>
    public static bool IsProController2(ReadOnlySpan<byte> data) =>
        data.Length >= 16 &&
        BinaryPrimitives.ReadUInt32LittleEndian(data[3..]) == 0x2069057E;

    /// <summary>
    /// Unpack the little-endian button mask and two pairs of packed 12-bit stick axes. The caller checks the report length.
    /// </summary>
    public static ControllerReport Parse(ReadOnlySpan<byte> data) => new(
        BinaryPrimitives.ReadUInt32LittleEndian(data[4..]),
        data[10] | (data[11] & 15) << 8, data[11] >> 4 | data[12] << 4,
        data[13] | (data[14] & 15) << 8, data[14] >> 4 | data[15] << 4);

    public static byte[] CommandPacket(byte command, byte step, byte[] payload) =>
        [command, 0x91, 1, step, 0, (byte)payload.Length, 0, 0, .. payload];

    /// <summary>
    /// Send the two feature commands used before gameplay input is relayed.
    /// </summary>
    public static async Task EnableInputAsync(Func<byte, byte, byte[], Task<byte[]>> send)
    {
        await send(0x0C, 2, [3, 0, 0, 0]);
        await send(0x0C, 4, [3, 0, 0, 0]);
    }

    /// <summary>
    /// Register the PC's Bluetooth adapter and verify the controller's pairing challenge.
    /// </summary>
    /// <param name="address">The local adapter's Bluetooth address.</param>
    /// <param name="send">Sends one command and returns its response payload.</param>
    public static async Task RegisterAsync(ulong address, Func<byte, byte, byte[], Task<byte[]>> send)
    {
        const byte register = 0x15;
        var host = new byte[14];
        host[1] = 2;
        byte[] addressBytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(addressBytes, address);
        addressBytes.AsSpan(0, 6).CopyTo(host.AsSpan(2));
        // Advertise the same adapter for both host roles.
        addressBytes.AsSpan(0, 6).CopyTo(host.AsSpan(8));

        Validate(await send(register, 1, host), 9);
        byte[] fragment = RandomNumberGenerator.GetBytes(16);
        byte[] response = Validate(await send(register, 4, [0, .. fragment]), 17);
        byte[] challenge = RandomNumberGenerator.GetBytes(16);
        byte[] confirmation = Validate(await send(register, 2, [0, .. challenge]), 17);
        for (int i = 0; i < fragment.Length; i++)
            fragment[i] ^= response[i + 1];

        using var aes = Aes.Create();
        Array.Reverse(fragment);
        aes.Key = fragment;
        Array.Reverse(challenge);
        if (!CryptographicOperations.FixedTimeEquals(aes.EncryptEcb(challenge, PaddingMode.None), confirmation.AsSpan(1, 16)))
            throw new IOException(T("The controller did not confirm pairing.", "El mando no confirmó la sincronización."));

        Validate(await send(register, 3, [0]), 1);
    }

    private static byte[] Validate(byte[] response, int length)
    {
        if (response.Length < length || response[0] != 1)
            throw new IOException(T("The controller rejected pairing. Press SYNC again.", "El mando rechazó la sincronización. Vuelve a pulsar SYNC."));
        return response;
    }
}
