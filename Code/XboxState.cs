internal readonly record struct XboxState(ushort Buttons, byte LeftTrigger, byte RightTrigger,
    short LeftX, short LeftY, short RightX, short RightY)
{
    // Physical order: south, east, west, north. The D-pad starts at XInput bit 0.
    private static readonly (int Nintendo, ushort Xbox)[] ButtonMap =
    [
        (17, 0x0001), (16, 0x0002), (19, 0x0004), (18, 0x0008),
        (9, 0x0010), (8, 0x0020), (11, 0x0040), (10, 0x0080),
        (22, 0x0100), (6, 0x0200), (12, 0x0400),
        (2, 0x1000), (3, 0x2000), (0, 0x4000), (1, 0x8000)
    ];

    public static XboxState From(ControllerReport report)
    {
        ushort buttons = 0;
        foreach (var (nintendo, xbox) in ButtonMap)
        {
            if (IsPressed(report, nintendo))
                buttons |= xbox;
        }

        return new XboxState(buttons,
            IsPressed(report, 23) ? byte.MaxValue : (byte)0,
            IsPressed(report, 7) ? byte.MaxValue : (byte)0,
            ScaleAxis(report.LeftX), ScaleAxis(report.LeftY),
            ScaleAxis(report.RightX), ScaleAxis(report.RightY));
    }

    private static bool IsPressed(ControllerReport report, int bit) => (report.Buttons & (1u << bit)) != 0;

    private static short ScaleAxis(int value)
    {
        const int deadZone = 120;
        const int center = 2048;
        int offset = Math.Clamp(value, 0, 4095) - center;
        int magnitude = Math.Max(0, Math.Abs(offset) - deadZone);
        int range = (offset > 0 ? 2047 : 2048) - deadZone;
        return (short)(Math.Sign(offset) * magnitude * short.MaxValue / range);
    }
}
