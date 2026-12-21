using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ValheimLauncher
{
    public static class LauncherWindowManager
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool SetWindowText(IntPtr hWnd, string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int X,
            int Y,
            int cx,
            int cy,
            uint uFlags);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private const int SW_RESTORE = 9;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const string UnityWindowClassName = "UnityWndClass";
        private const string ConsoleWindowClassName = "ConsoleWindowClass";

        private static IntPtr FindProcessUnityWindow(int pid)
        {
            if (pid <= 0)
            {
                return IntPtr.Zero;
            }

            IntPtr found = IntPtr.Zero;
            EnumWindows((hWnd, lParam) =>
            {
                if (!IsWindowVisible(hWnd))
                {
                    return true;
                }

                uint windowPid;
                GetWindowThreadProcessId(hWnd, out windowPid);
                if (windowPid != (uint)pid)
                {
                    return true;
                }

                var className = new StringBuilder(256);
                GetClassName(hWnd, className, className.Capacity);
                if (className.ToString() == UnityWindowClassName)
                {
                    found = hWnd;
                    return false;
                }

                return true;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero)
            {
                return found;
            }

            try
            {
                using (var proc = Process.GetProcessById(pid))
                {
                    IntPtr mainHandle = proc.MainWindowHandle;
                    if (mainHandle != IntPtr.Zero && IsWindowVisible(mainHandle))
                    {
                        var className = new StringBuilder(256);
                        GetClassName(mainHandle, className, className.Capacity);
                        if (className.ToString() != ConsoleWindowClassName)
                        {
                            return mainHandle;
                        }
                    }
                }
            }
            catch
            {
                // Process may have exited.
            }

            return IntPtr.Zero;
        }

        public static string GetProcessWindowRect(int pid)
        {
            IntPtr hWnd = FindProcessUnityWindow(pid);
            if (hWnd == IntPtr.Zero || IsIconic(hWnd))
            {
                return string.Empty;
            }

            RECT rect;
            if (!GetWindowRect(hWnd, out rect))
            {
                return string.Empty;
            }

            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0)
            {
                return string.Empty;
            }

            return string.Format("{0},{1},{2},{3}", rect.Left, rect.Top, width, height);
        }

        public static bool ConfigureProcessWindow(
            int pid,
            string title,
            int x,
            int y,
            int width,
            int height,
            bool applyLayout,
            int timeoutMs)
        {
            var stopwatch = Stopwatch.StartNew();
            IntPtr hWnd = IntPtr.Zero;

            while (true)
            {
                hWnd = FindProcessUnityWindow(pid);
                if (hWnd != IntPtr.Zero)
                {
                    break;
                }

                if (stopwatch.ElapsedMilliseconds >= timeoutMs)
                {
                    return false;
                }

                try
                {
                    using (var proc = Process.GetProcessById(pid))
                    {
                        if (proc.HasExited)
                        {
                            return false;
                        }
                    }
                }
                catch
                {
                    return false;
                }

                Thread.Sleep(200);
            }

            if (!string.IsNullOrEmpty(title))
            {
                SetWindowText(hWnd, title);
            }

            if (applyLayout && width > 0 && height > 0)
            {
                if (IsZoomed(hWnd) || IsIconic(hWnd))
                {
                    ShowWindow(hWnd, SW_RESTORE);
                }

                SetWindowPos(
                    hWnd,
                    IntPtr.Zero,
                    x,
                    y,
                    width,
                    height,
                    SWP_NOZORDER | SWP_NOACTIVATE);
            }

            return true;
        }
    }
}
