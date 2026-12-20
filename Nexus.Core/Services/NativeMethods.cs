using System.Runtime.InteropServices;
using System.Text;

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
}