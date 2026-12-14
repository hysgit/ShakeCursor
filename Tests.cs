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

    /// <summary>覆盖不同方向、速度、缩放、停稳和混合 DPI 屏幕。</summary>
    [STAThread]
    private static void Main()
    {
        Program.SetProcessDpiAwarenessContext(new IntPtr(-4));
        Check(!Replay(60, 96, 0, 100, 320, 550, 820, 1000).Visible, "one-way");
        Check(!Replay(60, 96, 0, 250, 0).Visible, "single return");
        Check(!Replay(50, 96, 0, 18, -18, 19, -21, 20).Visible, "jitter");
        Check(!Replay(220, 96, 0, 220, 0, 220).Visible, "slow movement");
        Check(!Replay(70, 192, 0, 100, 0, 100).Visible, "DPI threshold");
        var shake = Replay(80, 168, 0, 150, 140, -10, 180);
        Check(shake.Visible, "horizontal shake with noise");
        shake.Move(new Point(195, 0), 600, 168);
        shake.Move(new Point(196, 0), 930, 168);
        Check(!shake.IsIdle(949) && shake.IsIdle(950), "idle delay and small jitter");
        shake.Reset();
        Check(!shake.Visible, "reset");
        for (int i = 0; i < 4; i++)
            shake.Move(new Point(-100, i % 2 * 240), 1000 + i * 90, 144);
        Check(shake.Visible, "vertical shake with negative coordinates");

        using (var window = new PointerWindow())
        {
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle bounds = screen.Bounds;
                Point tip = new Point(bounds.Left + 250, bounds.Top + 250);
                uint dpi, y;
                GetDpiForMonitor(MonitorFromPoint(tip, 2), 0, out dpi, out y);
                IntPtr active = GetForegroundWindow();
                // 回放两次折返并停在目标点，走与实际采样相同的处理流程。
                for (int i = 0; i < 4; i++)
                    window.Track(new Point(tip.X + (1 - i % 2) * 300, tip.Y), i * 80);
                Rect rect;
                GetWindowRect(window.Handle, out rect);
                Check(IsWindowVisible(window.Handle) && rect.Left == tip.X - 5 * dpi / 96 &&
                    rect.Top == tip.Y - 5 * dpi / 96 && rect.Right - rect.Left == 108 * dpi / 96,
                    "position and size at " + dpi + " DPI");
                Check(WindowFromPoint(new Point(tip.X + 10, tip.Y + 35)) != window.Handle &&
                    GetForegroundWindow() == active, "click-through and no activation");
                Point corner = new Point(bounds.Right - 1, bounds.Bottom - 1);
                window.Track(corner, 320);
                GetWindowRect(window.Handle, out rect);
                Check(rect.Left >= bounds.Right - 108 * dpi / 96 && rect.Right < bounds.Right + 12 &&
                    rect.Bottom < bounds.Bottom + 12, "bottom right edge");
                // 保持放大状态跨屏移动，不重新触发手势。
                Point end = corner;
                foreach (Screen other in Screen.AllScreens)
                {
                    if (other.Bounds == bounds) continue;
                    end = new Point(other.Bounds.Left + 320, other.Bounds.Top + 320);
                    window.Track(end, 400);
                    GetWindowRect(window.Handle, out rect);
                    GetDpiForMonitor(MonitorFromPoint(end, 2), 0, out dpi, out y);
                    Check(rect.Left == end.X - 5 * dpi / 96 && rect.Top == end.Y - 5 * dpi / 96 &&
                        rect.Right - rect.Left == 108 * dpi / 96, "cross-monitor tracking");
                }
                window.Track(end, 750);
                Check(!IsWindowVisible(window.Handle), "hide when stationary");
            }
        }
    }
}
