namespace Lumyrix.Core;

// No native writes. Simulate two external displays with distinct ranges.
internal static class Native
{
    public record struct PHYSICAL_MONITOR(IntPtr hPhysicalMonitor);
    public static uint[] Brightness = [35, 182];
    public static bool Released;
    public static int WritesAfterRelease;
    public static int MatrixWrites;
    public static float[] Matrix = ColorMath.Identity();
    public static bool AllowMatrix = true;
    public static void EnumDisplayMonitors(IntPtr dc, IntPtr rect,
        Func<IntPtr, IntPtr, IntPtr, IntPtr, bool> visitor, IntPtr data) => visitor(1, dc, rect, data);
    public static bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h, out uint n) { n = 2; return true; }
    public static bool GetPhysicalMonitorsFromHMONITOR(IntPtr h, uint n, PHYSICAL_MONITOR[] monitors)
    {
        Released = false;
        monitors[0] = new(0);
        monitors[1] = new(1);
        return true;
    }
    public static bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max)
    {
        min = h == 0 ? 0u : 10u;
        max = h == 0 ? 100u : 210u;
        cur = Brightness[(int)h];
        return true;
    }
    public static void DestroyPhysicalMonitors(uint n, PHYSICAL_MONITOR[] monitors) => Released = true;
    public static void SetMonitorBrightness(IntPtr h, uint value)
    {
        Thread.Sleep(2);
        if (Released) WritesAfterRelease++;
        Brightness[(int)h] = value;
    }
    public static bool MagInitialize() => true;
    public static void MagUninitialize() { }
    public static bool MagSetFullscreenColorEffect(float[] matrix)
    {
        MatrixWrites++;
        if (!AllowMatrix) return false;
        Matrix = matrix;
        return true;
    }
    public static IntPtr CreateDC(string device, string? name, string? output, IntPtr data) => 1;
    public static void DeleteDC(IntPtr dc) { }
    public static bool SetDeviceGammaRamp(IntPtr dc, ushort[] ramp) => true;
}
