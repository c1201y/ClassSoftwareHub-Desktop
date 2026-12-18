using System.Runtime.InteropServices;

namespace ClassSoftwareHub.Desktop.Core;

public static class TouchInput
{
    private const int SmDigitizer = 94;
    private const int TouchFlags = 0x03;

    public static bool IsTouchScreen { get; } = Detect();

    private static bool Detect()
    {
        try { return (GetSystemMetrics(SmDigitizer) & TouchFlags) != 0; }
        catch { return false; }
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}