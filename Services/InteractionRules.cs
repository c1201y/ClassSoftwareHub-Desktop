using System;

namespace ClassSoftwareHub.Desktop.Services;

internal static class InteractionRules
{
    internal static int NextPoll(int previous, bool success) =>
        success ? 250 : Math.Min(2000, previous * 2);

    internal static bool CanDeliver(nint target, nint foreground, long ageMs, bool toolMode) =>
        target != 0 && target == foreground && ageMs is >= 0 and <= 180 && !toolMode;

    internal static (int Offset, int Size) Crop(double start, double size, double scale, int limit)
    {
        int left = Math.Clamp((int)Math.Round(start * scale), 0, limit - 1);
        int right = Math.Clamp((int)Math.Round((start + size) * scale), left + 1, limit);
        return (left, right - left);
    }

    internal static bool FitsFrame(int width, int height) =>
        width > 0 && height > 0 && width <= 20000 && height <= 20000 && (long)width * height <= 67108864;
}
