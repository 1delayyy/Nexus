using System.Runtime.InteropServices;
using System.Text;
using Nexus.Models;

namespace Nexus.Services;

/// <summary>P/Invoke helpers used to hide official-launcher windows and focus game windows.</summary>
internal static class NativeMethods
{
    public const int SW_HIDE = 0;
    public const int SW_MINIMIZE = 6;
    public const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    /// <summary>Return the main window handle for a process (first visible, titled top-level window).</summary>
    public static IntPtr GetMainWindowProcess(uint pid)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd)) return true;
            GetWindowThreadProcessId(hWnd, out uint wpid);
            if (wpid != pid) return true;
            int len = GetWindowTextLength(hWnd);
            if (len == 0) return true; // skip untitled windows
            found = hWnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Hide every top-level visible window belonging to the process.</summary>
    public static void HideProcessWindows(uint pid)
    {
        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out uint wpid);
            if (wpid == pid && IsWindowVisible(hWnd))
            {
                ShowWindow(hWnd, SW_HIDE);
            }
            return true;
        }, IntPtr.Zero);
    }

    /// <summary>Minimize every top-level window belonging to the process.</summary>
    public static void MinimizeProcessWindows(uint pid)
    {
        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out uint wpid);
            if (wpid == pid && IsWindowVisible(hWnd))
            {
                ShowWindow(hWnd, SW_MINIMIZE);
            }
            return true;
        }, IntPtr.Zero);
    }

    /// <summary>Bring a window to the foreground (restore first if minimized).</summary>
    public static bool FocusWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        ShowWindow(hWnd, SW_RESTORE);
        return SetForegroundWindow(hWnd);
    }

    private const int GWL_STYLE = -16;
    private const int WS_OVERLAPPEDWINDOW = unchecked((int)0x00CF0000);
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_VISIBLE = 0x10000000;
    private const int SWP_NOZORDER = 0x0004;
    private const int SWP_NOACTIVATE = 0x0010;
    private const int SWP_FRAMECHANGED = 0x0020;
    private const int SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO monitorInfo);

    private static bool TryGetMonitorBounds(IntPtr hWnd, out int left, out int top, out int width, out int height)
    {
        left = top = width = height = 0;
        IntPtr monitor = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return false;
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return false;
        left = info.rcMonitor.Left;
        top = info.rcMonitor.Top;
        width = info.rcMonitor.Right - info.rcMonitor.Left;
        height = info.rcMonitor.Bottom - info.rcMonitor.Top;
        return width > 0 && height > 0;
    }

    /// <summary>
    /// Best-effort window treatment for an explicitly selected launch profile.
    /// Width/height describe the game window; in-game render resolution remains
    /// under the game's own settings unless supplied through CustomArguments.
    /// </summary>
    public static void ApplyWindowProfile(IntPtr hWnd, LaunchWindowMode mode, int width, int height)
    {
        if (hWnd == IntPtr.Zero || mode == LaunchWindowMode.Default) return;
        width = Math.Clamp(width, 640, 7680);
        height = Math.Clamp(height, 480, 4320);
        int style = GetWindowLong(hWnd, GWL_STYLE);
        if (mode == LaunchWindowMode.Windowed)
        {
            style = (style & ~WS_POPUP) | WS_OVERLAPPEDWINDOW | WS_VISIBLE;
            SetWindowLong(hWnd, GWL_STYLE, style);
            SetWindowPos(hWnd, IntPtr.Zero, 100, 100, width, height,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
            return;
        }

        style = (style & ~WS_OVERLAPPEDWINDOW) | WS_POPUP | WS_VISIBLE;
        SetWindowLong(hWnd, GWL_STYLE, style);

        int x = 0;
        int y = 0;
        if (mode == LaunchWindowMode.Fullscreen)
        {
            // Keep a fullscreen profile on the monitor the game is actually
            // using; primary-screen metrics would move it to the wrong display.
            if (!TryGetMonitorBounds(hWnd, out x, out y, out width, out height))
            {
                x = 0;
                y = 0;
                width = GetSystemMetrics(0);
                height = GetSystemMetrics(1);
            }
        }
        else if (!TryGetMonitorBounds(hWnd, out x, out y, out _, out _))
        {
            x = 0;
            y = 0;
        }

        SetWindowPos(hWnd, IntPtr.Zero, x, y, width, height,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
    }
}