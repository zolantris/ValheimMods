using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ValheimLauncher
{
    public static class LauncherWtWindowCloser
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_CLOSE = 0x0010;
        private const string WindowsTerminalClassName = "CASCADIA_HOSTING_WINDOW_CLASS";

        private static bool IsLauncherTitle(string title)
        {
            if (string.IsNullOrEmpty(title))
            {
                return false;
            }

            if (title.StartsWith("Administrator: ", StringComparison.Ordinal))
            {
                title = title.Substring("Administrator: ".Length);
            }

            return title == "Valheim Dedicated Server"
                || title == "Dedicated - BepInEx"
                || title == "Combined Logs"
                || title == "Original - Player"
                || title == "client - Player"
                || Regex.IsMatch(title, @"^peer-\d+ - Player$");
        }

        public static void CloseLauncherWindows()
        {
            EnumWindows((hWnd, lParam) =>
            {
                var className = new StringBuilder(256);
                GetClassName(hWnd, className, className.Capacity);
                if (className.ToString() == WindowsTerminalClassName)
                {
                    var title = new StringBuilder(512);
                    GetWindowText(hWnd, title, title.Capacity);
                    if (IsLauncherTitle(title.ToString()))
                    {
                        PostMessage(hWnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    }
                }
                return true;
            }, IntPtr.Zero);
        }
    }
}
