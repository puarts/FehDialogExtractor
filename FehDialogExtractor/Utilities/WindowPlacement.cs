using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FehDialogExtractor.Utilities
{
    internal static class WindowPlacement
    {
        private const uint MonitorInfoPrimary = 1;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        internal static void EnsureTitleBarVisible(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (!GetWindowRect(handle, out var bounds))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var workAreas = new List<NativeRect>();
            NativeRect? primaryWorkArea = null;
            var monitorError = 0;
            MonitorEnumProc callback = (IntPtr monitor, IntPtr _, ref NativeRect _, IntPtr _) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(monitor, ref info))
                {
                    monitorError = Marshal.GetLastWin32Error();
                    return false;
                }

                workAreas.Add(info.WorkArea);
                if ((info.Flags & MonitorInfoPrimary) != 0)
                    primaryWorkArea = info.WorkArea;
                return true;
            };

            if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero))
                throw new Win32Exception(monitorError != 0 ? monitorError : Marshal.GetLastWin32Error());
            if (primaryWorkArea == null)
                throw new InvalidOperationException("The primary monitor could not be found.");

            if (IsTitleBarVisible(bounds, workAreas))
                return;

            var (left, top) = CenterInWorkArea(bounds, primaryWorkArea.Value);
            if (!SetWindowPos(handle, IntPtr.Zero, left, top, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        internal static bool IsTitleBarVisible(NativeRect bounds, IEnumerable<NativeRect> workAreas)
        {
            // Use a point near the upper-left title bar, not just any visible part of the window.
            var x = (long)bounds.Left + Math.Min(((long)bounds.Right - bounds.Left) / 2, 80);
            var y = (long)bounds.Top + Math.Min(((long)bounds.Bottom - bounds.Top) / 2, 32);
            return workAreas.Any(area => x >= area.Left && x < area.Right && y >= area.Top && y < area.Bottom);
        }

        internal static (int Left, int Top) CenterInWorkArea(NativeRect bounds, NativeRect workArea)
        {
            var width = (long)bounds.Right - bounds.Left;
            var height = (long)bounds.Bottom - bounds.Top;
            return (
                checked((int)(workArea.Left + Math.Max(0, ((long)workArea.Right - workArea.Left - width) / 2))),
                checked((int)(workArea.Top + Math.Max(0, ((long)workArea.Bottom - workArea.Top - height) / 2))));
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct NativeRect
        {
            internal int Left;
            internal int Top;
            internal int Right;
            internal int Bottom;

            internal NativeRect(int left, int top, int right, int bottom)
            {
                Left = left;
                Top = top;
                Right = right;
                Bottom = bottom;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            internal int Size;
            internal NativeRect MonitorArea;
            internal NativeRect WorkArea;
            internal uint Flags;
        }

        private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref NativeRect bounds, IntPtr data);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }
}
