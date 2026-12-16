using System;
using System.IO;
using System.Runtime.InteropServices;

namespace TexStudio.Services;

public sealed class TrayService : IDisposable
{
    private const int WmApp = 0x8000;
    private const int WmTrayIcon = WmApp + 1;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;
    private const int NimAdd = 0x00000000;
    private const int NimModify = 0x00000001;
    private const int NimDelete = 0x00000002;
    private const int NifMessage = 0x00000001;
    private const int NifIcon = 0x00000002;
    private const int NifTip = 0x00000004;
    private const int NifInfo = 0x00000010;
    private const int NifIconHidden = 0x00000080;
    private const int MfString = 0x00000000;
    private const int MfSeparator = 0x00000800;
    private const int TpmRightButton = 0x0002;
    private const int TpmReturnCmd = 0x0100;
    private const int TpmNoNotify = 0x0080;
    private const int CmdShow = 1001;
    private const int CmdCapture = 1002;
    private const int CmdExit = 1003;
    private const uint IdiApplication = 32512;
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("Comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass, IntPtr dwRefData);
    [DllImport("Comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);
    [DllImport("Comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);
    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);
    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    private readonly IntPtr _hwnd;
    private readonly IntPtr _hIcon;
    private readonly bool _ownsIcon;
    private readonly SubclassProc _proc;
    private NOTIFYICONDATA _data;
    private string _captureShortcut;
    private bool _disposed;
    private bool _balloonShown;

    public event Action? ShowRequested;
    public event Action? ToggleRequested;
    public event Action? CaptureRequested;
    public event Action? ExitRequested;

    public TrayService(IntPtr hwnd, string captureShortcut)
    {
        _hwnd = hwnd;
        _captureShortcut = captureShortcut;
        var logo = IntPtr.Zero;
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "logo.ico");
            if (File.Exists(iconPath))
                logo = LoadImage(IntPtr.Zero, iconPath, ImageIcon, 16, 16, LrLoadFromFile);
        }
        catch { }
        _ownsIcon = logo != IntPtr.Zero;
        _hIcon = logo != IntPtr.Zero ? logo : LoadIcon(IntPtr.Zero, new IntPtr(IdiApplication));
        _proc = SubclassCallback;
        SetWindowSubclass(_hwnd, _proc, new UIntPtr(2), IntPtr.Zero);
        _data = CreateData();
        _data.uFlags = NifMessage | NifIcon | NifTip;
        _data.uCallbackMessage = WmTrayIcon;
        _data.hIcon = _hIcon;
        _data.szTip = "TexStudio OCR";
        Shell_NotifyIcon(NimAdd, ref _data);
    }

    private NOTIFYICONDATA CreateData()
    {
        return new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            szTip = "",
            szInfo = "",
            szInfoTitle = "",
        };
    }

    private IntPtr SubclassCallback(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == WmTrayIcon)
        {
            var ev = (int)(lParam.ToInt64() & 0xFFFF);
            if (ev == WmLButtonUp) ToggleRequested?.Invoke();
            else if (ev == WmLButtonDblClk) ShowRequested?.Invoke();
            else if (ev == WmRButtonUp || ev == WmContextMenu) ShowMenu();
            return IntPtr.Zero;
        }
        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        try
        {
            AppendMenu(menu, MfString, new UIntPtr(CmdShow), "显示主窗口");
            AppendMenu(menu, MfSeparator, UIntPtr.Zero, null);
            AppendMenu(menu, MfString, new UIntPtr(CmdCapture), "截图识别 (" + _captureShortcut + ")");
            AppendMenu(menu, MfSeparator, UIntPtr.Zero, null);
            AppendMenu(menu, MfString, new UIntPtr(CmdExit), "退出");
            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            var cmd = TrackPopupMenu(menu, TpmRightButton | TpmReturnCmd | TpmNoNotify, pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
            PostMessage(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);
            switch (cmd)
            {
                case CmdShow: ShowRequested?.Invoke(); break;
                case CmdCapture: CaptureRequested?.Invoke(); break;
                case CmdExit: ExitRequested?.Invoke(); break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void UpdateCaptureShortcut(string shortcut)
    {
        _captureShortcut = shortcut;
    }

    public void ShowBalloon(string title, string text)
    {
        if (_disposed || _balloonShown) return;
        _balloonShown = true;
        var data = CreateData();
        data.uFlags = NifInfo;
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = 1;
        Shell_NotifyIcon(NimModify, ref data);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var data = CreateData();
        Shell_NotifyIcon(NimDelete, ref data);
        if (_ownsIcon && _hIcon != IntPtr.Zero)
        {
            try { DestroyIcon(_hIcon); } catch { }
        }
        try { RemoveWindowSubclass(_hwnd, _proc, new UIntPtr(2)); } catch { }
    }
}
