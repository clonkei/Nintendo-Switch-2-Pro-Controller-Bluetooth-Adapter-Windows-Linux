internal readonly record struct ControllerState(ushort Buttons, byte LeftTrigger, byte RightTrigger,
    short LeftX, short LeftY, short RightX, short RightY)
{
    private const int StickCenter = 2048;
    private const int StickDeadZone = 120;
    // Allow full movement before the stick reaches the limits of the raw range.
    private const int LeftStickFullTilt = 1750;

    // Physical order: south, east, west, north. The D-pad starts at XInput bit 0.
    private static readonly (int Nintendo, ushort Xbox)[] ButtonMap =
    [
        (17, 0x0001), (16, 0x0002), (19, 0x0004), (18, 0x0008),
        (9, 0x0010), (8, 0x0020), (11, 0x0040), (10, 0x0080),
        (22, 0x0100), (6, 0x0200), (12, 0x0400),
        (2, 0x1000), (3, 0x2000), (0, 0x4000), (1, 0x8000)
    ];

    public static ControllerState From(ControllerReport report)
    {
        ushort buttons = 0;
        foreach (var (nintendo, xbox) in ButtonMap)
        {
            if (IsPressed(report, nintendo))
                buttons |= xbox;
        }

        var (leftX, leftY) = ScaleLeftStick(report.LeftX, report.LeftY);
        return new ControllerState(buttons,
            IsPressed(report, 23) ? byte.MaxValue : (byte)0,
            IsPressed(report, 7) ? byte.MaxValue : (byte)0,
            leftX, leftY,
            ScaleAxis(report.RightX), ScaleAxis(report.RightY));
    }

    private static bool IsPressed(ControllerReport report, int bit) => (report.Buttons & (1u << bit)) != 0;

    private static (short X, short Y) ScaleLeftStick(int rawX, int rawY)
    {
        int x = Math.Clamp(rawX, 0, 4095) - StickCenter;
        int y = Math.Clamp(rawY, 0, 4095) - StickCenter;
        double radius = Math.Sqrt(x * x + y * y);
        if (radius <= StickDeadZone)
            return (0, 0);

        double magnitude = Math.Min(radius, LeftStickFullTilt) - StickDeadZone;
        double scale = magnitude * short.MaxValue / ((LeftStickFullTilt - StickDeadZone) * radius);
        return ((short)Math.Round(x * scale), (short)Math.Round(y * scale));
    }

    private static short ScaleAxis(int value)
    {
        int offset = Math.Clamp(value, 0, 4095) - StickCenter;
        int magnitude = Math.Max(0, Math.Abs(offset) - StickDeadZone);
        int range = (offset > 0 ? 4095 - StickCenter : StickCenter) - StickDeadZone;
        return (short)(Math.Sign(offset) * magnitude * short.MaxValue / range);
    }
}
