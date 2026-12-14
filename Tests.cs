using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>模拟手势并验证真实窗口，不移动鼠标，不发送点击。</summary>
internal static class Tests
{
    // 读取测试窗口的屏幕位置和命中目标。
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out Rect bounds);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr handle);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr handle, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, int flags);

    /// <summary>断言失败时给出对应场景。</summary>
    private static void Check(bool pass, string label)
    {
        if (!pass) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }

    /// <summary>按固定时间间隔回放一维轨迹。</summary>
    private static ShakeDetector Replay(int interval, int dpi, params int[] positions)
    {
        var detector = new ShakeDetector();
        for (int i = 0; i < positions.Length; i++)
            detector.Move(new Point(positions[i], 0), i * interval, dpi);
        return detector;
    }

    /// <summary>在 400 毫秒内走完五段大幅行程，在目标点触发。</summary>
    private static void Shake(PointerWindow window, Point tip)
    {
        for (int i = 0; i < 6; i++)
            window.Track(new Point(tip.X + (1 - i % 2) * 360, tip.Y), i * 80);
    }

    /// <summary>以固定采样间隔往返，改变每帧距离来模拟连续变速，最后一帧回到起点。</summary>
    private static int Swing(PointerWindow window, Point tip, int start, int step, int frames)
    {
        int size = 0;
        for (int i = 1; i <= frames; i++)
            size = Frame(window, new Point(tip.X + (i % 2) * step, tip.Y), start + i * 20);
        return size;
    }

    /// <summary>读取动画实际显示的宽度，确认缩放时尖端一直固定在同一个点击点。</summary>
    private static int Frame(PointerWindow window, Point tip, int now)
    {
        window.Track(tip, now);
        Rect rect;
        GetWindowRect(window.Handle, out rect);
        int size = rect.Right - rect.Left;
        int inset = (int)Math.Round(size * 8.0 / 120);
        if (!IsWindowVisible(window.Handle) || rect.Left + inset != tip.X || rect.Top + inset != tip.Y)
            throw new Exception("animation hotspot drift at " + now);
        return size;
    }

    /// <summary>使用不抢焦点的普通应用窗口，验证箭头确实出现在窗口前方。</summary>
    private sealed class TestSurface : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
    }

    /// <summary>等桌面合成完成后，只读取测试区域的一个像素，不保存屏幕图像。</summary>
    private static Color ScreenColor(Point point)
    {
        DwmFlush();
        IntPtr dc = GetDC(IntPtr.Zero);
        try
        {
            return ColorTranslator.FromWin32((int)GetPixel(dc, point.X, point.Y));
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
    }

    /// <summary>黑白两种背景分别验证实际绘制结果，防止窗口虽可见却排在应用后面。</summary>
    private static void CheckOverlay(PointerWindow window, Point tip, Color background)
    {
        using (var surface = new TestSurface { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual, BackColor = background, AutoScaleMode = AutoScaleMode.None })
        {
            surface.Bounds = new Rectangle(tip.X - 20, tip.Y - 20, 260, 260);
            // 短暂置顶后降回普通窗口，避免后台启动的测试窗口被当前应用挡住。
            surface.TopMost = true;
            surface.Show();
            surface.TopMost = false;
            surface.Refresh();
            Point sample = new Point(tip.X + 22, tip.Y + 60);
            Check(ScreenColor(sample).ToArgb() == background.ToArgb(), "test surface " + background.Name);
            Shake(window, tip);
            int size = Swing(window, tip, 400, 150, 12);
            int inset = (int)Math.Round(size * 8.0 / 120);
            using (var arrow = PointerWindow.DrawArrow(size))
            {
                Color expected = arrow.GetPixel(inset + 22, inset + 60);
                Color actual = ScreenColor(sample);
                Check(Math.Abs(expected.R - actual.R) + Math.Abs(expected.G - actual.G) +
                    Math.Abs(expected.B - actual.B) < 18 && (GetWindowLong(window.Handle, -20) & 8) != 0,
                    "composited arrow above " + background.Name + " window");
            }
            // 在同一次动画中切换下方应用的置顶状态，验证原指针可随时恢复。
            surface.TopMost = true;
            window.Track(tip, 660);
            Check(!window.CursorHidden, "keep system cursor over another topmost window");
            surface.TopMost = false;
            window.Track(tip, 680);
            window.Track(tip, 1000);
            Check(ScreenColor(sample).ToArgb() == background.ToArgb(), "background restored");
        }
    }

    /// <summary>覆盖不同方向、速度、缩放、停稳和混合 DPI 屏幕。</summary>
    [STAThread]
    private static void Main()
    {
        Program.SetProcessDpiAwarenessContext(new IntPtr(-4));
        // 校验渐变、明暗双描边、阴影和透明背景。
        using (var arrow = PointerWindow.DrawArrow(120))
        {
            Color head = arrow.GetPixel(18, 30), tail = arrow.GetPixel(49, 97);
            Check(head.G > 170 && head.B > 200 && head.R < 40 && tail.R > 180 && tail.B > 140 &&
                arrow.GetPixel(9, 42).R > 245 && arrow.GetPixel(7, 42).R < 80 &&
                arrow.GetPixel(4, 42).A > 0 && arrow.GetPixel(4, 42).A < 128 &&
                arrow.GetPixel(100, 20).A == 0, "gradient, dual outline and soft shadow");
        }
        Check(!Replay(60, 96, 0, 100, 320, 550, 820, 1000).Visible, "one-way");
        Check(!Replay(60, 96, 0, 250, 0).Visible, "single return");
        Check(!Replay(50, 96, 0, 18, -18, 19, -21, 20).Visible, "jitter");
        Check(!Replay(80, 96, 0, 320, 0, 320, 0).Visible, "three reversals are insufficient");
        Check(!Replay(60, 96, 0, 140, 0, 140, 0, 140, 0).Visible, "quick small swings");
        Check(!Replay(120, 96, 0, 320, 0, 320, 0, 320).Visible, "slow wide swings");
        Check(!Replay(70, 192, 0, 250, 0, 250, 0, 250).Visible, "DPI threshold");
        Check(Replay(110, 96, 0, 160, 0, 160, 0, 160).Visible, "exact gesture threshold");
        // 不同缩放下，相同的逻辑速度应产生同一目标尺寸，折返不应抵消路程。
        var horizontal = Replay(80, 96, 0, 200, 0, 200, 0, 200);
        var scaled = Replay(80, 192, 0, 400, 0, 400, 0, 400);
        Check(horizontal.TargetScale > 0.6 && horizontal.TargetScale < 0.7 &&
            Math.Abs(horizontal.TargetScale - scaled.TargetScale) < 0.001, "DPI independent reversal speed");
        var shake = Replay(75, 168, 0, 310, 300, -10, 320, 0, 310);
        Check(shake.Visible, "horizontal shake with noise");
        shake.Move(new Point(195, 0), 600, 168);
        shake.Move(new Point(196, 0), 650, 168);
        Check(!shake.IsIdle(659) && shake.IsIdle(660), "60 ms idle delay and small jitter");
        shake.Reset();
        Check(!shake.Visible, "reset");
        for (int i = 0; i < 6; i++)
            shake.Move(new Point(-100, i % 2 * 320), 1000 + i * 90, 144);
        Check(shake.Visible, "vertical shake with negative coordinates");

        using (var window = new PointerWindow())
        {
            Check((GetWindowLong(window.Handle, -20) & 8) != 0, "topmost before first frame");
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle bounds = screen.Bounds;
                Point tip = new Point(bounds.Left + 250, bounds.Top + 250);
                CheckOverlay(window, tip, Color.Black);
                CheckOverlay(window, tip, Color.White);
                uint dpi, y;
                GetDpiForMonitor(MonitorFromPoint(tip, 2), 0, out dpi, out y);
                IntPtr active = GetForegroundWindow();
                Shake(window, tip);
                int start = Frame(window, tip, 400);
                int early = Swing(window, tip, 400, 150, 2);
                int middle = Swing(window, tip, 440, 150, 4);
                int late = Swing(window, tip, 520, 150, 4);
                int full = Swing(window, tip, 600, 150, 4);
                Check(start == 28 * dpi / 96 && full == 120 * dpi / 96 &&
                    start < early && early < middle && middle < late && late < full,
                    "smooth growth at " + dpi + " DPI");
                // 全程每 20 毫秒移动，旧版在这一段会一直保持最大尺寸。
                int medium = Swing(window, tip, 680, 70, 10);
                int slow = Swing(window, tip, 880, 32, 10);
                Console.WriteLine("Fast / medium / slow (px): {0} / {1} / {2}", full, medium, slow);
                Check(full > medium && medium > slow && slow > start,
                    "slowing down shrinks the arrow while still moving");
                int faster = Swing(window, tip, 1080, 150, 2);
                Check(slow < faster && faster < full && Swing(window, tip, 1120, 150, 14) == full,
                    "speeding up smoothly without another trigger");
                int stopped = full;
                for (int i = 1; i <= 6; i++)
                    stopped = Frame(window, tip, 1400 + i * 15);
                Check(stopped < full, "visibly smaller by 90 ms after stopping");
                Check(WindowFromPoint(new Point(tip.X + 10, tip.Y + 35)) != window.Handle &&
                    GetForegroundWindow() == active, "click-through and no activation");
                Swing(window, tip, 1490, 150, 16);
                Point corner = new Point(bounds.Right - 1, bounds.Bottom - 1);
                Check(Frame(window, new Point(corner.X, tip.Y), 1830) == full &&
                    Frame(window, new Point(tip.X, corner.Y), 1850) == full &&
                    Frame(window, corner, 1870) == full && !window.CursorHidden,
                    "fixed direction and visible system cursor at edges");
                // 保持放大状态跨屏移动，不重新触发手势。
                Point end = tip;
                foreach (Screen other in Screen.AllScreens)
                {
                    if (other.Bounds == bounds) continue;
                    end = new Point(other.Bounds.Left + 320, other.Bounds.Top + 320);
                    GetDpiForMonitor(MonitorFromPoint(end, 2), 0, out dpi, out y);
                }
                full = Frame(window, end, 1890);
                Check(full == 120 * dpi / 96, "cross-monitor tracking");
                late = Frame(window, end, 1950);
                middle = Frame(window, end, 2010);
                early = Frame(window, end, 2070);
                Check(full > late && late > middle && middle > early && early > 28 * dpi / 96,
                    "gradual shrink with stable hotspot");
                window.Track(end, 2250);
                Check(!IsWindowVisible(window.Handle), "hide when stationary");

                // 以每帧 6 个物理像素持续慢移，确认无需停下即可退出放大状态。
                Shake(window, tip);
                Swing(window, tip, 400, 150, 14);
                for (int i = 1; i <= 24; i++)
                    window.Track(new Point(tip.X + 6 * i, tip.Y), 680 + i * 20);
                Check(!IsWindowVisible(window.Handle) && !window.CursorHidden,
                    "normal cursor restored during continuous slow motion");
            }
        }
    }
}
