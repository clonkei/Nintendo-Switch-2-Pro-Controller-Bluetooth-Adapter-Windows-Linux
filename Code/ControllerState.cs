/// <summary>
/// Normalized state shared by both Windows profiles. The virtual drivers use the same positional mapping.
/// </summary>
internal readonly record struct ControllerState(ushort Buttons, byte LeftTrigger, byte RightTrigger,
    short LeftX, short LeftY, short RightX, short RightY)
{
    private const int StickCenter = ControllerReport.StickCenter;
    /// <summary>
    /// Ignore this amount of movement around the raw stick center.
    /// </summary>
    private const int StickDeadZone = 120;
    // Allow full movement before the stick reaches the limits of the raw range.
    private const int LeftStickFullTilt = 1750;

    // Each entry maps a bit position in the physical report to a virtual mask.
    private static readonly (int Nintendo, ushort Xbox)[] ButtonMap =
    [
        // D-pad: up, down, left, right.
        (17, 0x0001), (16, 0x0002), (19, 0x0004), (18, 0x0008),
        // Plus, minus, left and right stick clicks.
        (9, 0x0010), (8, 0x0020), (11, 0x0040), (10, 0x0080),
        // Left shoulder (L/LB), right shoulder (R/RB), HOME.
        (22, 0x0100), (6, 0x0200), (12, 0x0400),
        // Face buttons by position: south, east, west, north.
        (2, 0x1000), (3, 0x2000), (0, 0x4000), (1, 0x8000)
    ];

    /// <summary>
    /// Track all mapped digital inputs, including the two triggers that are stored separately in the virtual state.
    /// </summary>
    internal static readonly uint MappedButtons = ButtonMap.Aggregate(
        (1u << 7) | (1u << 23), (mask, button) => mask | (1u << button.Nintendo));

    /// <summary>
    /// Map physical button bits and normalize axes. The physical triggers are digital and produce either 0 or 255.
    /// </summary>
    /// <param name="report">The physical report to normalize.</param>
    /// <returns>The state expected by either Windows virtual controller.</returns>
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

    /// <summary>
    /// Apply a circular dead zone and preserve direction when scaling diagonal movement.
    /// </summary>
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

    /// <summary>
    /// Scale one right-stick axis on its own, accounting for the raw range on each side of the center.
    /// </summary>
    private static short ScaleAxis(int value)
    {
        int offset = Math.Clamp(value, 0, 4095) - StickCenter;
        int magnitude = Math.Max(0, Math.Abs(offset) - StickDeadZone);
        int range = (offset > 0 ? 4095 - StickCenter : StickCenter) - StickDeadZone;
        return (short)(Math.Sign(offset) * magnitude * short.MaxValue / range);
    }
}
