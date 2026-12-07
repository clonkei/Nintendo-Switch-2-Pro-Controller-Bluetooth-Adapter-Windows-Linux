using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

/// <summary>Provides a high-resolution Windows timer that the relay can wait on.</summary>
/// <remarks>The timer avoids rounding button deadlines to the system clock tick.</remarks>
internal sealed class InputDeadline : WaitHandle
{
    private InputDeadline(SafeWaitHandle handle) => SafeWaitHandle = handle;

    /// <summary>
    /// Return null when a high-resolution Windows timer is unavailable. The relay can use a normal timed wait.
    /// </summary>
    /// <returns>A high-resolution timer, or null if unavailable.</returns>
    public static InputDeadline? Open()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        const uint highResolution = 2;
        const uint modifyAndSynchronize = 0x00100002;
        var handle = CreateWaitableTimerExW(0, null, highResolution, modifyAndSynchronize);
        if (!handle.IsInvalid)
            return new InputDeadline(handle);
        handle.Dispose();
        return null;
    }

    /// <summary>Schedules the next signal from the native timer.</summary>
    /// <param name="delay">Time until the signal. Windows uses negative 100 ns units for relative deadlines.</param>
    /// <returns>True if Windows accepted the deadline.</returns>
    public bool Arm(TimeSpan delay)
    {
        long relativeDueTime = -Math.Max(1L, delay.Ticks);
        return SetWaitableTimer(SafeWaitHandle, ref relativeDueTime, 0, 0, 0, false);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long dueTime, int period,
        nint callback, nint argument, [MarshalAs(UnmanagedType.Bool)] bool resume);
}
