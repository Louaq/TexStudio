using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace TexStudio.Services;

public sealed class ScreenshotResult
{
    public string? Path { get; set; }
    public bool Cancelled { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 原生 Win32 截图：BitBlt 捕获虚拟屏幕，独立原生窗口 + GDI 缓存位图绘制遮罩与选区。
/// </summary>
public sealed class ScreenshotService
{
    public const string ScreenshotPrefix = "screenshot-";
    public const string TempPrefix = "simpletex-";

    private const string ClassName = "TexStudioNativeScreenshotOverlay";
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;
    private const uint SrcCopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const uint WsPopup = 0x80000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsExToolWindow = 0x00000080;
    private const int SwShow = 5;
    private const uint WmDestroy = 0x0002;
    private const uint WmPaint = 0x000F;
    private const uint WmEraseBkgnd = 0x0014;
    private const uint WmSetCursor = 0x0020;
    private const uint WmKeyDown = 0x0100;
    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonDown = 0x0204;
    private const int VkEscape = 0x1B;
    private const int IdcCross = 32515;
    private const uint MonitorDefaultToNearest = 2;
    private static readonly IntPtr DpiAwarenessPerMonitorV2 = new(-4);

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        [MarshalAs(UnmanagedType.Bool)] public bool fErase;
        public RECT rcPaint;
        [MarshalAs(UnmanagedType.Bool)] public bool fRestore;
        [MarshalAs(UnmanagedType.Bool)] public bool fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int width, int height, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx([In] ref WNDCLASSEX lpwcx);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);
    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT lpPaint);
    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);
    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);
    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    private static extern IntPtr SetCursor(IntPtr hCursor);
    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);
    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    private static readonly WndProcDelegate StaticWndProc = StaticWndProcImpl;
    private static readonly object ClassLock = new();
    private static bool _classRegistered;
    private static ScreenshotService? _active;

    private Bitmap? _screenshot;
    private Rectangle _bounds;
    private Rectangle _hintMonitor;
    private IntPtr _brightDc;
    private IntPtr _dimDc;
    private IntPtr _backDc;
    private IntPtr _brightHBitmap;
    private IntPtr _dimHBitmap;
    private IntPtr _backHBitmap;
    private bool _dragging;
    private Point _start;
    private Point _end;
    private string? _result;
    private bool _cancelled;
    private string? _error;

    public Task<ScreenshotResult> CaptureInteractiveAsync()
    {
        var tcs = new TaskCompletionSource<ScreenshotResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => RunOverlay(tcs))
        {
            IsBackground = true,
            Name = "TexStudioScreenshot",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private void RunOverlay(TaskCompletionSource<ScreenshotResult> tcs)
    {
        IntPtr hwnd = IntPtr.Zero;
        Bitmap? full = null;
        try
        {
            try { SetThreadDpiAwarenessContext(DpiAwarenessPerMonitorV2); } catch { }
            full = CaptureVirtualScreen(out var bounds);
            _screenshot = full;
            _bounds = bounds;
            _dragging = false;
            _start = Point.Empty;
            _end = Point.Empty;
            _result = null;
            _cancelled = false;
            _error = null;
            _hintMonitor = Rectangle.Empty;
            _active = this;
            EnsureClassRegistered();
            PrepareBuffers(full, bounds);

            hwnd = CreateWindowEx(
                WsExTopmost | WsExToolWindow,
                ClassName,
                "TexStudio Screenshot",
                WsPopup | WsVisible,
                bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            ShowWindow(hwnd, SwShow);
            UpdateWindow(hwnd);
            SetForegroundWindow(hwnd);
            SetFocus(hwnd);
            SetCursor(LoadCursor(IntPtr.Zero, new IntPtr(IdcCross)));

            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("启动原生截图失败", ex);
            _result = null;
            _error = ex.Message;
        }
        finally
        {
            if (hwnd != IntPtr.Zero)
            {
                try { DestroyWindow(hwnd); } catch { }
            }
            _active = null;
            ReleaseBuffers();
            _screenshot = null;
            full?.Dispose();
            var result = new ScreenshotResult { Path = _result, Cancelled = _cancelled, Error = _error };
            _result = null;
            _cancelled = false;
            _error = null;
            tcs.TrySetResult(result);
        }
    }

    private void PrepareBuffers(Bitmap full, Rectangle bounds)
    {
        var hintMonitor = new Rectangle(0, 0, bounds.Width, bounds.Height);
        try
        {
            if (GetCursorPos(out var cursor))
            {
                var hmon = MonitorFromPoint(cursor, MonitorDefaultToNearest);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (hmon != IntPtr.Zero && GetMonitorInfo(hmon, ref mi))
                {
                    hintMonitor = new Rectangle(
                        mi.rcMonitor.Left - bounds.Left,
                        mi.rcMonitor.Top - bounds.Top,
                        Math.Max(1, mi.rcMonitor.Right - mi.rcMonitor.Left),
                        Math.Max(1, mi.rcMonitor.Bottom - mi.rcMonitor.Top));
                }
            }
        }
        catch { }
        _hintMonitor = hintMonitor;

        using (var dim = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(dim))
            {
                g.DrawImage(full, 0, 0, full.Width, full.Height);
                using var veil = new SolidBrush(Color.FromArgb(72, 0, 0, 0));
                g.FillRectangle(veil, 0, 0, full.Width, full.Height);
            }
            _dimHBitmap = dim.GetHbitmap();
        }
        _brightHBitmap = full.GetHbitmap();
        using (var back = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppPArgb))
        {
            _backHBitmap = back.GetHbitmap();
        }
        _dimDc = CreateCompatibleDC(IntPtr.Zero);
        _brightDc = CreateCompatibleDC(IntPtr.Zero);
        _backDc = CreateCompatibleDC(IntPtr.Zero);
        if (_dimDc != IntPtr.Zero) SelectObject(_dimDc, _dimHBitmap);
        if (_brightDc != IntPtr.Zero) SelectObject(_brightDc, _brightHBitmap);
        if (_backDc != IntPtr.Zero) SelectObject(_backDc, _backHBitmap);
    }

    private void ReleaseBuffers()
    {
        if (_dimDc != IntPtr.Zero) { DeleteDC(_dimDc); _dimDc = IntPtr.Zero; }
        if (_brightDc != IntPtr.Zero) { DeleteDC(_brightDc); _brightDc = IntPtr.Zero; }
        if (_backDc != IntPtr.Zero) { DeleteDC(_backDc); _backDc = IntPtr.Zero; }
        if (_dimHBitmap != IntPtr.Zero) { DeleteObject(_dimHBitmap); _dimHBitmap = IntPtr.Zero; }
        if (_brightHBitmap != IntPtr.Zero) { DeleteObject(_brightHBitmap); _brightHBitmap = IntPtr.Zero; }
        if (_backHBitmap != IntPtr.Zero) { DeleteObject(_backHBitmap); _backHBitmap = IntPtr.Zero; }
    }

    private static void EnsureClassRegistered()
    {
        if (_classRegistered) return;
        lock (ClassLock)
        {
            if (_classRegistered) return;
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(StaticWndProc),
                hInstance = GetModuleHandle(null),
                hCursor = LoadCursor(IntPtr.Zero, new IntPtr(IdcCross)),
                lpszClassName = ClassName,
            };
            RegisterClassEx(ref wc);
            _classRegistered = true;
        }
    }

    private static IntPtr StaticWndProcImpl(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var self = _active;
        if (self == null) return DefWindowProc(hwnd, msg, wParam, lParam);
        return self.HandleMessage(hwnd, msg, wParam, lParam);
    }

    private IntPtr HandleMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WmPaint:
                Paint(hwnd);
                return IntPtr.Zero;
            case WmEraseBkgnd:
                return new IntPtr(1);
            case WmSetCursor:
                SetCursor(LoadCursor(IntPtr.Zero, new IntPtr(IdcCross)));
                return new IntPtr(1);
            case WmLButtonDown:
                _dragging = true;
                _start = ClientPoint(lParam);
                _end = _start;
                SetCapture(hwnd);
                InvalidateRect(hwnd, IntPtr.Zero, false);
                return IntPtr.Zero;
            case WmMouseMove:
                if (_dragging)
                {
                    _end = ClientPoint(lParam);
                    InvalidateRect(hwnd, IntPtr.Zero, false);
                }
                return IntPtr.Zero;
            case WmLButtonUp:
                if (_dragging)
                {
                    _dragging = false;
                    _end = ClientPoint(lParam);
                    ReleaseCapture();
                    FinishSelection(hwnd);
                }
                return IntPtr.Zero;
            case WmRButtonDown:
                Cancel(hwnd);
                return IntPtr.Zero;
            case WmKeyDown:
                if (wParam.ToInt32() == VkEscape) Cancel(hwnd);
                return IntPtr.Zero;
            case WmDestroy:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private static Point ClientPoint(IntPtr lParam)
    {
        var v = lParam.ToInt64();
        return new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF));
    }

    private Rectangle SelectionRect()
    {
        var x = Math.Min(_start.X, _end.X);
        var y = Math.Min(_start.Y, _end.Y);
        return new Rectangle(x, y, Math.Abs(_start.X - _end.X), Math.Abs(_start.Y - _end.Y));
    }

    private void Paint(IntPtr hwnd)
    {
        var hdc = BeginPaint(hwnd, out var ps);
        if (hdc == IntPtr.Zero) return;
        try
        {
            var img = _screenshot;
            if (img == null) return;
            var w = img.Width;
            var h = img.Height;
            var sel = SelectionRect();
            var src = Rectangle.Intersect(sel, new Rectangle(0, 0, w, h));
            var hasSel = sel.Width > 0 && sel.Height > 0 && src.Width > 0 && src.Height > 0;

            if (_backDc != IntPtr.Zero && _dimDc != IntPtr.Zero)
            {
                // 1) 在离屏后备缓冲中合成整帧：暗化底图 + 选区亮图 + 边框/提示
                BitBlt(_backDc, 0, 0, w, h, _dimDc, 0, 0, SrcCopy);
                if (hasSel && _brightDc != IntPtr.Zero)
                    BitBlt(_backDc, src.X, src.Y, src.Width, src.Height, _brightDc, src.X, src.Y, SrcCopy);

                using (var g = Graphics.FromHdc(_backDc))
                {
                    if (hasSel)
                    {
                        using var pen = new Pen(Color.FromArgb(255, 20, 108, 203), 2);
                        g.DrawRectangle(pen, sel.X, sel.Y, Math.Max(1, sel.Width - 1), Math.Max(1, sel.Height - 1));
                    }
                    DrawHint(g);
                    if (hasSel)
                        DrawCoords(g, sel, w);
                }

                // 2) 一次性把合成好的整帧刷到窗口 DC，避免闪烁
                BitBlt(hdc, 0, 0, w, h, _backDc, 0, 0, SrcCopy);
            }
            else
            {
                // 兼容回退路径
                using var g0 = Graphics.FromHdc(hdc);
                g0.DrawImage(img, 0, 0, w, h);
                if (hasSel && _brightDc != IntPtr.Zero)
                    BitBlt(hdc, src.X, src.Y, src.Width, src.Height, _brightDc, src.X, src.Y, SrcCopy);
                if (hasSel)
                {
                    using var pen = new Pen(Color.FromArgb(255, 20, 108, 203), 2);
                    g0.DrawRectangle(pen, sel.X, sel.Y, Math.Max(1, sel.Width - 1), Math.Max(1, sel.Height - 1));
                }
                DrawHint(g0);
                if (hasSel)
                    DrawCoords(g0, sel, w);
            }
        }
        finally
        {
            EndPaint(hwnd, ref ps);
        }
    }

    private static GraphicsPath RoundRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void DrawHint(Graphics g)
    {
        const string text = "拖拽选择要识别的区域 | ESC 或右键取消";
        using var font = new Font("Microsoft YaHei UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
        var size = g.MeasureString(text, font);
        var mon = _hintMonitor.Width > 0 ? _hintMonitor : new Rectangle(0, 0, _bounds.Width, _bounds.Height);
        var centerX = mon.X + mon.Width / 2f;
        var boxW = size.Width + 28f;
        var minX = mon.X + 8f;
        var maxX = mon.Right - boxW - 8f;
        if (maxX < minX) maxX = minX;
        var x = Math.Clamp(centerX - boxW / 2f, minX, maxX);
        var y = mon.Y + 18f;
        var rect = new RectangleF(x, y, boxW, size.Height + 12f);
        using var path = RoundRect(rect, 6f);
        using var bg = new SolidBrush(Color.FromArgb(200, 16, 16, 20));
        g.FillPath(bg, path);
        using var brush = new SolidBrush(Color.White);
        g.DrawString(text, font, brush, rect.X + 14, rect.Y + 6);
    }

    private void DrawCoords(Graphics g, Rectangle sel, int width)
    {
        var text = "X:" + (_bounds.Left + sel.X) + " Y:" + (_bounds.Top + sel.Y) + " | W:" + sel.Width + " H:" + sel.Height;
        using var font = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
        var size = g.MeasureString(text, font);
        var x = (float)sel.X;
        var y = sel.Y - size.Height - 8;
        if (y < 4) y = sel.Y + 4;
        var maxX = Math.Max(4f, width - size.Width - 16);
        if (x > maxX) x = maxX;
        var rect = new RectangleF(x, y, size.Width + 12, size.Height + 6);
        using var path = RoundRect(rect, 4f);
        using var bg = new SolidBrush(Color.FromArgb(190, 16, 16, 20));
        g.FillPath(bg, path);
        using var brush = new SolidBrush(Color.White);
        g.DrawString(text, font, brush, rect.X + 6, rect.Y + 3);
    }

    private void FinishSelection(IntPtr hwnd)
    {
        var sel = SelectionRect();
        var img = _screenshot;
        Logger.Info("[shot] finish start=" + _start.X + "," + _start.Y + " end=" + _end.X + "," + _end.Y + " sel=" + sel.X + "," + sel.Y + " " + sel.Width + "x" + sel.Height + " img=" + (img != null ? img.Width + "x" + img.Height : "null") + " bounds=" + _bounds.X + "," + _bounds.Y + " " + _bounds.Width + "x" + _bounds.Height);
        if (img == null)
        {
            _error = "截图图像为空";
            DestroyWindow(hwnd);
            return;
        }
        if (sel.Width < 11 || sel.Height < 11)
        {
            // 单击：选择鼠标所在显示器
            var screenX = _bounds.Left + _end.X;
            var screenY = _bounds.Top + _end.Y;
            var hmon = MonitorFromPoint(new POINT { X = screenX, Y = screenY }, MonitorDefaultToNearest);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (hmon != IntPtr.Zero && GetMonitorInfo(hmon, ref mi))
            {
                sel = new Rectangle(
                    mi.rcMonitor.Left - _bounds.Left,
                    mi.rcMonitor.Top - _bounds.Top,
                    Math.Max(1, mi.rcMonitor.Right - mi.rcMonitor.Left),
                    Math.Max(1, mi.rcMonitor.Bottom - mi.rcMonitor.Top));
            }
            else
            {
                _start = Point.Empty;
                _end = Point.Empty;
                InvalidateRect(hwnd, IntPtr.Zero, false);
                return;
            }
        }
        try
        {
            var src = Rectangle.Intersect(sel, new Rectangle(0, 0, img.Width, img.Height));
            if (src.Width <= 0 || src.Height <= 0)
            {
                _result = null;
                _error = "选区超出屏幕范围";
            }
            else
            {
                using var cropped = img.Clone(src, img.PixelFormat);
                _result = SaveTempPng(cropped);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("裁剪截图失败", ex);
            _result = null;
            _error = ex.Message;
        }
        Logger.Info("[shot] selection saved: " + (_result ?? "null"));
        DestroyWindow(hwnd);
    }

    private void Cancel(IntPtr hwnd)
    {
        _dragging = false;
        _result = null;
        _cancelled = true;
        Logger.Info("[shot] cancel");
        DestroyWindow(hwnd);
    }

    private static Bitmap CaptureVirtualScreen(out Rectangle bounds)
    {
        var x = GetSystemMetrics(SmXVirtualScreen);
        var y = GetSystemMetrics(SmYVirtualScreen);
        var w = Math.Max(1, GetSystemMetrics(SmCxVirtualScreen));
        var h = Math.Max(1, GetSystemMetrics(SmCyVirtualScreen));
        bounds = new Rectangle(x, y, w, h);

        var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            var hdcDest = g.GetHdc();
            var hdcSrc = GetDC(IntPtr.Zero);
            try
            {
                if (!BitBlt(hdcDest, 0, 0, w, h, hdcSrc, x, y, SrcCopy | CaptureBlt))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdcSrc);
                g.ReleaseHdc(hdcDest);
            }
        }
        return bmp;
    }

    public static string SaveTempPng(Bitmap bitmap)
    {
        var name = ScreenshotPrefix + DateTimeOffset.Now.ToUnixTimeMilliseconds() + ".png";
        byte[] png;
        try
        {
            using var ms = new MemoryStream();
            using (var safe = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(safe))
                {
                    g.DrawImage(bitmap, 0, 0, bitmap.Width, bitmap.Height);
                }
                safe.Save(ms, ImageFormat.Png);
            }
            png = ms.ToArray();
        }
        catch (Exception ex)
        {
            Logger.Error("截图 PNG 编码失败", ex);
            throw new IOException("截图编码失败: " + ex.Message, ex);
        }

        var dirs = new System.Collections.Generic.List<string>();
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
                dirs.Add(Path.Combine(local, "TexStudio", "temp"));
        }
        catch { }
        try
        {
            var temp = Path.GetTempPath();
            if (!string.IsNullOrWhiteSpace(temp))
                dirs.Add(temp);
        }
        catch { }
        try
        {
            dirs.Add(Path.Combine(AppContext.BaseDirectory, "temp"));
        }
        catch { }

        Exception? last = null;
        foreach (var dir in dirs)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, name);
                File.WriteAllBytes(path, png);
                return path;
            }
            catch (Exception ex)
            {
                last = ex;
                Logger.Error("保存截图失败: " + dir, ex);
            }
        }
        throw new IOException("无法保存截图文件: " + (last?.Message ?? "临时目录不可用"), last);
    }
}
