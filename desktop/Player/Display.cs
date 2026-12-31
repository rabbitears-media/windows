using System.Runtime.InteropServices;
using Microsoft.Graphics.Display;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using RabbitEars.Core;
using RabbitEars.Core.Playback;

namespace RabbitEars.Desktop;

/// <summary>The display a window is on, as a play request declares it: its size in physical pixels, refresh rate and HDR.</summary>
internal static class Display
{
    private const int VerticalRefresh = 116;
    private const double DefaultRefresh = 60;

    public static DeviceFacts Facts(AppWindow window)
    {
        var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Nearest);
        return new DeviceFacts(ClientName.Windows, area.OuterBounds.Width, area.OuterBounds.Height, RefreshRate(area), Hdr(window));
    }

    private static double RefreshRate(DisplayArea area)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(Win32Interop.GetMonitorFromDisplayId(area.DisplayId), ref info)) return DefaultRefresh;
        var dc = CreateDC(info.Device ?? "", null, null, IntPtr.Zero);
        if (dc == IntPtr.Zero) return DefaultRefresh;
        try
        {
            // 0 and 1 mean the hardware's default rate, which the display does not name.
            var hertz = GetDeviceCaps(dc, VerticalRefresh);
            return hertz > 1 ? hertz : DefaultRefresh;
        }
        finally
        {
            DeleteDC(dc);
        }
    }

    // A display or Windows that cannot say counts as SDR, which every display shows.
    private static bool Hdr(AppWindow window)
    {
        try
        {
            using var display = DisplayInformation.CreateForWindowId(window.Id);
            return display.GetAdvancedColorInfo().CurrentAdvancedColorKind == DisplayAdvancedColorKind.HighDynamicRange;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public int MonitorLeft, MonitorTop, MonitorRight, MonitorBottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string? Device;
    }

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("gdi32.dll", EntryPoint = "CreateDCW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateDC(string driver, string? device, string? output, IntPtr mode);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr dc, int index);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);
}
