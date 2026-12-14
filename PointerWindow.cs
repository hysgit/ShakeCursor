using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>只显示放大箭头的透明窗口，不抢焦点、不拦截鼠标，也不修改系统光标。</summary>
internal sealed class PointerWindow : NativeWindow, IDisposable
{
    // 分层透明工具窗口，不接收激活，不出现在任务栏。
    private const int Layered = 0x80000, Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;
    private const int MouseInput = 0x00FF; // WM_INPUT，仅用来唤醒采样定时器。
    private readonly Timer timer = new Timer { Interval = 15 }; // 鼠标静止时停止采样。
    private readonly ShakeDetector detector = new ShakeDetector(); // 当前手势状态。
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(); // 单调计时。
    private int imageDpi; // 已上传的箭头位图对应的显示器 DPI。
    private bool flipX, flipY; // 靠近右边或底边时向屏幕内部绘制。

    /// <summary>注册后台鼠标移动通知，保持其他应用原有的输入行为。</summary>
    internal PointerWindow()
    {
        CreateHandle(new CreateParams {
            Style = unchecked((int)0x80000000), // WS_POPUP
            ExStyle = Layered | Transparent | ToolWindow | NoActivate
        });
        var mouse = new RawDevice { Page = 1, Usage = 2, Flags = 0x100, Target = Handle };
        if (!RegisterRawInputDevices(ref mouse, 1, Marshal.SizeOf(mouse)))
            throw new Win32Exception();
        timer.Tick += Sample;
    }

    /// <summary>高回报率鼠标也只在定时器节拍上执行采样。</summary>
    protected override void WndProc(ref Message message)
    {
        if (message.Msg == MouseInput && !timer.Enabled)
        {
            timer.Start();
            Sample(this, EventArgs.Empty);
        }
        base.WndProc(ref message);
    }

    /// <summary>只在系统指针可见时跟踪，避免干扰隐藏指针的应用。</summary>
    private void Sample(object sender, EventArgs args)
    {
        var cursor = new CursorInfo { Size = Marshal.SizeOf(typeof(CursorInfo)) };
        if (!GetCursorInfo(ref cursor) || cursor.Flags != 1)
        {
            Hide();
            return;
        }

        Track(cursor.Position, clock.ElapsedMilliseconds);
    }

    /// <summary>根据指针当前位置和时间更新手势、显示状态和缩放比例。</summary>
    internal void Track(Point position, long now)
    {
        IntPtr monitor = MonitorFromPoint(position, 2); // 最近的显示器。
        uint dpi, vertical;
        if (GetDpiForMonitor(monitor, 0, out dpi, out vertical) != 0)
            dpi = 96;
        detector.Move(position, now, (int)dpi);
        if (detector.IsIdle(now))
            Hide();
        else if (detector.Visible)
            ShowAt(position, (int)dpi);
    }

    /// <summary>保持箭头尖端对准实际点击点，跨屏时重新计算大小和朝向。</summary>
    private void ShowAt(Point tip, int dpi)
    {
        Rectangle bounds = Screen.FromPoint(tip).Bounds;
        int size = 108 * dpi / 96; // 含描边的方形画布边长。
        int inset = 5 * dpi / 96; // 箭头尖端距画布边缘的距离。
        bool left = tip.X + size * 2 / 3 >= bounds.Right;
        bool up = tip.Y + size >= bounds.Bottom;
        if (imageDpi != dpi || flipX != left || flipY != up)
        {
            using (Bitmap arrow = DrawArrow(size, left, up))
                Upload(arrow);
            imageDpi = dpi;
            flipX = left;
            flipY = up;
        }

        // HWND_TOPMOST，保持原尺寸、显示且不激活窗口。
        SetWindowPos(Handle, new IntPtr(-1), tip.X - (left ? size - inset : inset),
            tip.Y - (up ? size - inset : inset), 0, 0, 0x51);
    }

    /// <summary>绘制带黑边和白色外轮廓的箭头，使其在深浅背景上都清晰。</summary>
    internal static Bitmap DrawArrow(int size, bool left, bool up)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (Graphics canvas = Graphics.FromImage(bitmap))
        using (var outer = new Pen(Color.White, 8) { LineJoin = LineJoin.Round })
        using (var inner = new Pen(Color.Black, 4) { LineJoin = LineJoin.Round })
        {
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            canvas.ScaleTransform(size / 108f, size / 108f);
            Point[] outline = {
                new Point(5, 5), new Point(5, 83), new Point(25, 64), new Point(42, 102),
                new Point(58, 95), new Point(41, 58), new Point(69, 58)
            };
            canvas.DrawPolygon(outer, outline);
            canvas.FillPolygon(Brushes.White, outline);
            canvas.DrawPolygon(inner, outline);
        }
        if (left) bitmap.RotateFlip(RotateFlipType.RotateNoneFlipX);
        if (up) bitmap.RotateFlip(RotateFlipType.RotateNoneFlipY);
        return bitmap;
    }

    /// <summary>使用每像素透明度，位图只在尺寸或方向改变时上传。</summary>
    private void Upload(Bitmap image)
    {
        IntPtr dc = CreateCompatibleDC(IntPtr.Zero); // 内存绘图上下文。
        IntPtr bitmap = image.GetHbitmap(Color.FromArgb(0));
        IntPtr old = SelectObject(dc, bitmap);
        try
        {
            Size size = image.Size;
            Point origin = Point.Empty;
            // BLENDFUNCTION 的四字节依次为源覆盖、保留、全局不透明度、源 Alpha。
            uint blend = 0x01FF0000;
            if (!UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, dc,
                ref origin, 0, ref blend, 2))
                throw new Win32Exception();
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    /// <summary>收起放大箭头，等待下一次输入。</summary>
    private void Hide()
    {
        if (imageDpi != 0)
            ShowWindow(Handle, 0);
        imageDpi = 0;
        timer.Stop();
        detector.Reset();
    }

    /// <summary>退出时释放定时器和窗口。</summary>
    public void Dispose()
    {
        timer.Dispose();
        DestroyHandle();
    }

    // Win32 原始输入设备注册信息和光标可见性、位置。
    [StructLayout(LayoutKind.Sequential)]
    private struct RawDevice { public ushort Page, Usage; public int Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { public int Size, Flags; public IntPtr Cursor; public Point Position; }

    // 输入通知、物理坐标和显示器缩放。
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(ref RawDevice device, int count, int size);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, int flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    // 分层窗口的显示和位图资源管理。
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr order, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, IntPtr position,
        ref Size size, IntPtr source, ref Point origin, int key, ref uint blend, int flags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
