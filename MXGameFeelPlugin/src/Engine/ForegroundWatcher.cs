using System;
using System.Diagnostics;
using System.IO;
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
                catch { }

                await Task.Delay(350, ct);
            }
        }

        private static ForegroundAppInfo? InspectWindow(IntPtr hwnd, uint pid)
        {
            try
            {
                var exeName = GetProcessNameSafe(pid);
                if (string.IsNullOrWhiteSpace(exeName)) return null;

                var sb = new StringBuilder(256);
                GetWindowText(hwnd, sb, sb.Capacity);
                var title = sb.ToString();

                bool isFs = false;
                if (GetWindowRect(hwnd, out var winRect))
                {
                    var mon = MonitorFromWindow(hwnd, 2);
                    var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfo(mon, ref mi))
                    {
                        int winW = winRect.Right - winRect.Left;
                        int winH = winRect.Bottom - winRect.Top;
                        int monW = mi.rcMonitor.Right - mi.rcMonitor.Left;
                        int monH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                        isFs = (winW >= monW - 32 && winH >= monH - 32);
                    }
                }

                return new ForegroundAppInfo(pid, exeName, title, isFs);
            }
            catch
            {
                return null;
            }
        }

        private static string? GetProcessNameSafe(uint pid)
        {
            // Preferred: PROCESS_QUERY_LIMITED_INFORMATION works even on EAC-protected games
            IntPtr hProc = OpenProcess(0x1000, false, pid);
            if (hProc != IntPtr.Zero)
            {
                try
                {
                    var pathBuf = new StringBuilder(1024);
                    int size = pathBuf.Capacity;
                    if (QueryFullProcessImageName(hProc, 0, pathBuf, ref size))
                    {
                        return Path.GetFileNameWithoutExtension(pathBuf.ToString());
                    }
                }
                finally { CloseHandle(hProc); }
            }

            try
            {
                using var proc = Process.GetProcessById((int)pid);
                return proc.ProcessName;
            }
            catch { return null; }
        }

        public void Dispose() => _cts?.Cancel();

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr hObject);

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
