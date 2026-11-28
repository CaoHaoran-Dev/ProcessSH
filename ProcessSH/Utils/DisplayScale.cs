using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;
using Windows.Graphics;

namespace ProcessSH.Utils;

/// <summary>
/// 逻辑单位 ↔ 物理像素的换算。
/// <para>
/// <c>AppWindow.Resize/Move/Size/Position</c> 全部是**物理像素**，
/// 而 XAML 里的宽高、边距、字号都是**逻辑单位**。显示缩放不是 100% 时，
/// 直接把逻辑值喂给 AppWindow 会让窗口明显偏小（150% 时只有设计尺寸的 2/3），
/// 所以所有窗口尺寸都必须经过这里换算。
/// </para>
/// </summary>
public static class DisplayScale
{
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const int MDT_EFFECTIVE_DPI = 0;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>
    /// 屏幕上某个点所在显示器的缩放系数。
    /// 用于"窗口还没显示、必须先把尺寸算对"的场景（例如托盘菜单），
    /// 否则要么用错显示器的 DPI，要么先显示再改尺寸闪一下。
    /// </summary>
    public static double FactorAtPoint(int x, int y)
    {
        try
        {
            var monitor = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero) return 1.0;

            if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpiX, out _) != 0)
                return 1.0;

            return dpiX == 0 ? 1.0 : dpiX / 96.0;
        }
        catch
        {
            return 1.0;
        }
    }

    /// <summary>当前窗口所在显示器的缩放系数（96 DPI = 1.0）。取不到时按 1.0 处理。</summary>
    public static double Factor(Window window)
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            if (hwnd == IntPtr.Zero) return 1.0;

            var dpi = GetDpiForWindow(hwnd);
            if (dpi == 0) return 1.0;

            return dpi / 96.0;
        }
        catch
        {
            return 1.0;
        }
    }

    /// <summary>逻辑单位 → 物理像素（纯换算见 <see cref="ScaleMath"/>，可单测）。</summary>
    public static int ToPixels(double logical, double factor) => ScaleMath.ToPixels(logical, factor);

    /// <summary>逻辑单位 → 物理像素。</summary>
    public static int ToPixels(Window window, double logical)
        => ToPixels(logical, Factor(window));

    /// <summary>
    /// 用逻辑尺寸调整窗口大小。窗口还没绑定到显示器（缩放未知）时会退回 1.0。
    /// </summary>
    public static void ResizeLogical(Window window, double logicalWidth, double logicalHeight)
    {
        var appWindow = AppWindowFor(window);
        if (appWindow == null) return;

        var width = Math.Max(1, ToPixels(window, logicalWidth));
        var height = Math.Max(1, ToPixels(window, logicalHeight));
        appWindow.Resize(new SizeInt32(width, height));
    }

    public static AppWindow? AppWindowFor(Window window)
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            if (hwnd == IntPtr.Zero) return null;

            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            return AppWindow.GetFromWindowId(windowId);
        }
        catch
        {
            return null;
        }
    }
}
