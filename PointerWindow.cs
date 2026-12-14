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
    private const int Topmost = 0x8, ExStyleIndex = -20; // WS_EX_TOPMOST 和 GWL_EXSTYLE。
    private const int MouseInput = 0x00FF; // WM_INPUT，仅用来唤醒采样定时器。
    private readonly Timer timer = new Timer { Interval = 15 }; // 鼠标静止时停止采样。
    private readonly ShakeDetector detector = new ShakeDetector(); // 当前手势状态。
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(); // 单调计时。
    private const int GrowMs = 240, ShrinkMs = 280; // 从正常大小到最大及反向过渡的时长。
    private const int Small = 28, Large = 120; // 96 DPI 下的画布边长，包含描边和阴影。
    private long lastFrame; // 上次绘制的单调时钟时间。
    private double progress; // 线性动画进度，反向播放时从当前位置继续。
    private int imageSize; // 已上传的画布边长（物理像素），零表示窗口已隐藏。
    private readonly bool canHideCursor; // 系统是否支持临时隐藏原指针。
    internal bool CursorHidden { get; private set; } // 只恢复本工具主动隐藏的指针。
    private bool flipX, flipY; // 靠近右边或底边时向屏幕内部绘制。

    /// <summary>注册后台鼠标移动通知，保持其他应用原有的输入行为。</summary>
    internal PointerWindow()
    {
        CreateHandle(new CreateParams {
            Style = unchecked((int)0x80000000), // WS_POPUP
            // 后台进程首次显示时调用 SetWindowPos 成功也可能没有置顶，必须在创建时指定。
            ExStyle = Topmost | Layered | Transparent | ToolWindow | NoActivate
        });
        var mouse = new RawDevice { Page = 1, Usage = 2, Flags = 0x100, Target = Handle };
        if (!RegisterRawInputDevices(ref mouse, 1, Marshal.SizeOf(mouse)))
            throw new Win32Exception();
        canHideCursor = MagInitialize();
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

        try
        {
            Track(cursor.Position, clock.ElapsedMilliseconds);
        }
        catch
        {
            // 绘制失败也不能让系统指针一直隐藏。
            Hide();
            throw;
        }
    }

    /// <summary>根据指针当前位置和时间更新手势、显示状态和缩放比例。</summary>
    internal void Track(Point position, long now)
    {
        IntPtr monitor = MonitorFromPoint(position, 2); // 最近的显示器。
        uint dpi, vertical;
        if (GetDpiForMonitor(monitor, 0, out dpi, out vertical) != 0)
            dpi = 96;
        detector.Move(position, now, (int)dpi);
        if (!detector.Visible)
        {
            if (detector.IsIdle(now)) Hide();
            return;
        }

        // 一帧可能跨过停稳时刻，分别计算放大和缩小时间，避免帧率波动改变动画速度。
        if (imageSize == 0) lastFrame = now;
        long elapsed = now - lastFrame;
        long shrink = Math.Min(elapsed, Math.Max(0, now - detector.IdleAt));
        lastFrame = now;
        progress = Math.Min(1, progress + (elapsed - shrink) / (double)GrowMs) - shrink / (double)ShrinkMs;
        if (progress <= 0 && detector.IsIdle(now))
        {
            Hide();
            return;
        }

        // 平滑起步、缓停；收起途中继续移动时不跳回初始尺寸。
        double eased = progress * progress * (3 - 2 * progress);
        int size = (int)Math.Round((Small + (Large - Small) * eased) * dpi / 96);
        ShowAt(position, (int)dpi, size);
    }

    /// <summary>保持箭头尖端对准实际点击点，跨屏时重新计算大小和朝向。</summary>
    private void ShowAt(Point tip, int dpi, int size)
    {
        Rectangle bounds = Screen.FromPoint(tip).Bounds;
        int full = Large * dpi / 96; // 用最终大小决定朝向，避免原地缩放时突然翻转。
        int inset = (int)Math.Round(size * 8.0 / Large); // 白色尖端距画布边缘的距离。
        bool left = tip.X + full * 2 / 3 >= bounds.Right;
        bool up = tip.Y + full >= bounds.Bottom;
        Point origin = new Point(tip.X - (left ? size - 1 - inset : inset),
            tip.Y - (up ? size - 1 - inset : inset));
        if (imageSize != size || flipX != left || flipY != up)
        {
            using (Bitmap arrow = DrawArrow(size, left, up))
                Upload(arrow, origin);
            flipX = left;
            flipY = up;
        }

        // 保持置顶且不激活，鼠标点击仍由下方应用接收。
        if (!SetWindowPos(Handle, new IntPtr(-1), origin.X, origin.Y, 0, 0, 0x51))
        {
            Hide();
            return;
        }
        imageSize = size;

        // 显示成功不代表没有遮挡。失去置顶或指向其他置顶窗口时，保留系统指针。
        IntPtr target = GetAncestor(WindowFromPoint(tip), 2); // GA_ROOT，取命中控件的顶层窗口。
        bool hideOriginal = canHideCursor && IsWindowVisible(Handle) &&
            (GetWindowLong(Handle, ExStyleIndex) & Topmost) != 0 && target != IntPtr.Zero &&
            (GetWindowLong(target, ExStyleIndex) & Topmost) == 0;
        if (hideOriginal != CursorHidden && MagShowSystemCursor(!hideOriginal))
            CursorHidden = hideOriginal;
    }

    /// <summary>青蓝至紫红渐变，白色内边与深色外边在明暗背景上都保持对比度。</summary>
    internal static Bitmap DrawArrow(int size, bool left, bool up)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (Graphics canvas = Graphics.FromImage(bitmap))
        using (var rim = new Pen(Color.FromArgb(29, 25, 65), 10) { LineJoin = LineJoin.Round })
        using (var edge = new Pen(Color.White, 6.5f) { LineJoin = LineJoin.Round })
        using (var fill = new LinearGradientBrush(new Point(11, 11), new Point(52, 105), Color.Cyan, Color.Magenta))
        {
            fill.InterpolationColors = new ColorBlend {
                Colors = new[] { Color.FromArgb(2, 245, 232), Color.FromArgb(0, 153, 255),
                    Color.FromArgb(115, 65, 255), Color.FromArgb(255, 51, 173) },
                Positions = new[] { 0f, 0.37f, 0.68f, 1f }
            };
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            canvas.ScaleTransform(size / (float)Large, size / (float)Large);
            // 保持竖直的左边、水平的右肩和纤细的斜柄。
            Point[] outline = {
                new Point(11, 11), new Point(11, 89), new Point(31, 70), new Point(47, 106),
                new Point(61, 100), new Point(45, 64), new Point(73, 64)
            };
            // 阴影在描边外逐层变淡，反向显示时仍然向下投影。
            canvas.TranslateTransform(0, up ? -2 : 2);
            for (int radius = 6; radius >= 1; radius--)
                using (var shadow = new Pen(Color.FromArgb(5 * (7 - radius), 0, 0, 0), edge.Width + radius * 2)
                    { LineJoin = LineJoin.Round })
                    canvas.DrawPolygon(shadow, outline);
            canvas.TranslateTransform(0, up ? 2 : -2);
            canvas.DrawPolygon(rim, outline);
            canvas.DrawPolygon(edge, outline);
            canvas.FillPolygon(fill, outline);
        }
        if (left) bitmap.RotateFlip(RotateFlipType.RotateNoneFlipX);
        if (up) bitmap.RotateFlip(RotateFlipType.RotateNoneFlipY);
        return bitmap;
    }

    /// <summary>使用每像素透明度，位图只在尺寸或方向改变时上传。</summary>
    private void Upload(Bitmap image, Point destination)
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
            if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref destination, ref size, dc,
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
        if (CursorHidden && MagShowSystemCursor(true))
            CursorHidden = false;
        if (imageSize != 0)
            ShowWindow(Handle, 0);
        imageSize = 0;
        progress = 0;
        timer.Stop();
        detector.Reset();
    }

    /// <summary>退出时释放定时器和窗口。</summary>
    public void Dispose()
    {
        Hide();
        if (canHideCursor) MagUninitialize();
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

    // 仅在放大期间切换系统指针的可见性，不替换系统光标文件或方案。
    [DllImport("Magnification.dll")] private static extern bool MagInitialize();
    [DllImport("Magnification.dll")] private static extern bool MagShowSystemCursor(bool show);
    [DllImport("Magnification.dll")] private static extern bool MagUninitialize();

    // 分层窗口的显示和位图资源管理。
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, int flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr order, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point position,
        ref Size size, IntPtr source, ref Point origin, int key, ref uint blend, int flags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
