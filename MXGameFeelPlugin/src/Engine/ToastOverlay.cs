using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Loupedeck.MXGameFeelPlugin.Engine
{
    public sealed class ToastOverlay : IDisposable
    {
        private const uint WM_PAINT = 0x000F;
        private const uint WM_TIMER = 0x0113;
        private const uint WM_DESTROY = 0x0002;
        private const uint WM_APP_SHOW = 0x8001;
        private const uint WM_APP_QUIT = 0x8002;

        private const int Width = 290;
        private const int Height = 52;

        private readonly Thread _uiThread;
        private readonly ManualResetEventSlim _ready = new(false);
        private readonly WndProcDelegate _wndProc;
        private IntPtr _hwnd;
        private volatile string _message = "";

        public ToastOverlay()
        {
            _wndProc = WndProc;
            _uiThread = new Thread(RunMessageLoop) { IsBackground = true, Name = "MXGameFeelToast" };
            _uiThread.Start();
            _ready.Wait(1500);
        }

        public void Show(string message)
        {
            _message = message;
            if (_hwnd != IntPtr.Zero)
            {
                PostMessage(_hwnd, WM_APP_SHOW, IntPtr.Zero, IntPtr.Zero);
            }
        }

        private void RunMessageLoop()
        {
            string className = "MXGameFeelToastClass_" + Guid.NewGuid().ToString("N");
            IntPtr hInst = GetModuleHandle(null);

            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = hInst,
                lpszClassName = className
            };

            RegisterClassEx(ref wc);

            int screenW = GetSystemMetrics(0);
            int screenH = GetSystemMetrics(1);
            int x = screenW - Width - 24;
            int y = screenH - Height - 68;

            uint exStyle = 0x00000008u /* TOPMOST */ | 0x00000080u /* TOOLWINDOW */ |
                           0x08000000u /* NOACTIVATE */ | 0x00080000u /* LAYERED */ | 0x00000020u /* TRANSPARENT */;
            uint style = 0x80000000u; // WS_POPUP

            _hwnd = CreateWindowEx(exStyle, className, "", style, x, y, Width, Height, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
            SetLayeredWindowAttributes(_hwnd, 0, 235, 0x00000002u /* LWA_ALPHA */);
            _ready.Set();

            while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }

        private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            switch (msg)
            {
                case WM_APP_SHOW:
                    KillTimer(hwnd, (IntPtr)1);
                    ShowWindow(hwnd, 4 /* SW_SHOWNOACTIVATE */);
                    InvalidateRect(hwnd, IntPtr.Zero, true);
                    SetTimer(hwnd, (IntPtr)1, 1600, IntPtr.Zero);
                    return IntPtr.Zero;

                case WM_TIMER:
                    KillTimer(hwnd, (IntPtr)1);
                    ShowWindow(hwnd, 0 /* SW_HIDE */);
                    return IntPtr.Zero;

                case WM_APP_QUIT:
                    DestroyWindow(hwnd);
                    return IntPtr.Zero;

                case WM_DESTROY:
                    PostQuitMessage(0);
                    return IntPtr.Zero;

                case WM_PAINT:
                    PaintToast(hwnd);
                    return IntPtr.Zero;
            }
            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        private void PaintToast(IntPtr hwnd)
        {
            IntPtr hdc = BeginPaint(hwnd, out PAINTSTRUCT ps);
            try
            {
                var bgBrush = CreateSolidBrush(0x00201A18);     // BGR #181A20
                var borderBrush = CreateSolidBrush(0x0040332E); // BGR #2E3340
                var accentBrush = CreateSolidBrush(0x00FCB800); // BGR #00B8FC (Logi cyan)

                var fullRect = new RECT { Left = 0, Top = 0, Right = Width, Bottom = Height };
                FillRect(hdc, ref fullRect, borderBrush);

                var innerRect = new RECT { Left = 1, Top = 1, Right = Width - 1, Bottom = Height - 1 };
                FillRect(hdc, ref innerRect, bgBrush);

                var accentRect = new RECT { Left = 1, Top = 1, Right = 5, Bottom = Height - 1 };
                FillRect(hdc, ref accentRect, accentBrush);

                IntPtr font = CreateFont(-16, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
                IntPtr oldFont = SelectObject(hdc, font);

                SetBkMode(hdc, 1 /* TRANSPARENT */);
                SetTextColor(hdc, 0x00F2EFEF); // Crisp off-white

                var textRect = new RECT { Left = 16, Top = 0, Right = Width - 12, Bottom = Height };
                string text = _message;
                DrawText(hdc, text, text.Length, ref textRect, 0x00000024u /* DT_VCENTER | DT_SINGLELINE */ | 0x00008000u /* DT_END_ELLIPSIS */);

                SelectObject(hdc, oldFont);
                DeleteObject(font);
                DeleteObject(bgBrush);
                DeleteObject(borderBrush);
                DeleteObject(accentBrush);
            }
            finally
            {
                EndPaint(hwnd, ref ps);
            }
        }

        public void Dispose()
        {
            if (_hwnd != IntPtr.Zero) PostMessage(_hwnd, WM_APP_QUIT, IntPtr.Zero, IntPtr.Zero);
        }

        private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public uint cbSize; public uint style; public IntPtr lpfnWndProc; public int cbClsExtra;
            public int cbWndExtra; public IntPtr hInstance; public IntPtr hIcon; public IntPtr hCursor;
            public IntPtr hbrBackground; public string? lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public POINT pt; }
        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc; public bool fErase; public RECT rcPaint; public bool fRestore; public bool fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? lpModuleName);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);
        [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr hWnd, IntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);
        [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hWnd, IntPtr uIDEvent);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern void PostQuitMessage(int nExitCode);
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
        [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd, out PAINTSTRUCT lpPaint);
        [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);
        [DllImport("user32.dll")] private static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawText(IntPtr hDC, string lpchText, int nCount, ref RECT lpRect, uint uFormat);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(uint crColor);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateFont(int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight, uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
        [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] private static extern uint SetTextColor(IntPtr hdc, uint color);
    }
}

