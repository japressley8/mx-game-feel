using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Loupedeck.MXGameFeelPlugin.Engine
{
    public record ForegroundAppInfo(uint ProcessId, string ExeName, string WindowTitle, bool IsFullscreenLike);

    public sealed class ForegroundWatcher : IDisposable
    {
        private CancellationTokenSource? _cts;
        private uint _lastPid;

        public ForegroundAppInfo? CurrentApp { get; private set; }
        public event Action<ForegroundAppInfo?>? ActiveAppChanged;

        public void Start()
        {
            _cts = new CancellationTokenSource();
            Task.Run(() => PollLoopAsync(_cts.Token));
        }

        private async Task PollLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var hwnd = GetForegroundWindow();
                    if (hwnd != IntPtr.Zero)
                    {
                        GetWindowThreadProcessId(hwnd, out uint pid);
                        if (pid != 0 && pid != _lastPid)
                        {
                            _lastPid = pid;
                            var info = InspectWindow(hwnd, pid);
                            CurrentApp = info;
                            ActiveAppChanged?.Invoke(info);
                        }
                    }
                }
                catch { /* Ignore transient Win32 access errors on elevated windows */ }

                await Task.Delay(350, ct);
            }
        }

        private static ForegroundAppInfo? InspectWindow(IntPtr hwnd, uint pid)
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                var exeName = proc.ProcessName;

                var sb = new StringBuilder(256);
                GetWindowText(hwnd, sb, sb.Capacity);
                var title = sb.ToString();

                bool isFs = false;
                if (GetWindowRect(hwnd, out var winRect))
                {
                    var mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
                    var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfo(mon, ref mi))
                    {
                        int winW = winRect.Right - winRect.Left;
                        int winH = winRect.Bottom - winRect.Top;
                        int monW = mi.rcMonitor.Right - mi.rcMonitor.Left;
                        int monH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                        isFs = (winW >= monW - 16 && winH >= monH - 16);
                    }
                }

                return new ForegroundAppInfo(pid, exeName, title, isFs);
            }
            catch
            {
                return null;
            }
        }

        public void Dispose() => _cts?.Cancel();

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }
    }
}
