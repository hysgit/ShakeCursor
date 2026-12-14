using System;
using System.Collections.Generic;
using System.Drawing;

/// <summary>按最近一段时间的移动轨迹识别甩动，坐标使用屏幕物理像素。</summary>
internal sealed class ShakeDetector
{
    // 需要在此时间内连续走完五段方向交替的大幅行程。
    private const int WindowMs = 550;
    private const int StrokeDip = 160; // 每段的最小距离，按显示器 DPI 换算为物理像素。
    private const int RequiredTurns = 4; // 小于四次折返不触发。
    private const int IdleMs = 60; // 未触发手势时，停稳后暂停采样。
    private const double SpeedFilterMs = 40; // 平滑每帧速度，抑制换向瞬间的短暂波动。
    private const double NormalSpeed = 350, FullSpeed = 3600; // 正常和最大尺寸对应的逻辑像素/秒。

    // 一个采样点及其单调时钟时间，避免系统改时影响判断。
    private struct Sample
    {
        public Point Position;
        public long Time;
    }

    private readonly Queue<Sample> history = new Queue<Sample>(); // 仅保留最近的轨迹。
    private Point lastPosition; // 最近一次有效移动的位置。
    private long lastMotion;    // 最近一次有效移动的时间（毫秒）。
    private long lastSample;    // 上次采样时间，静止帧也要参与测速。
    private double speed;       // 平滑后的移动速度（逻辑像素/秒）。

    public bool Visible { get; private set; } // 当前是否显示放大箭头。
    // 将速度映射到 0 至 1 的目标缩放进度，慢速移动时回到原大小。
    public double TargetScale { get { return Math.Max(0, (speed - NormalSpeed) / (FullSpeed - NormalSpeed)); } }

    /// <summary>输入一次位置采样。忽略轻微抖动，并按显示器缩放调整距离阈值。</summary>
    public void Move(Point position, long now, int dpi)
    {
        long elapsed = now - lastSample;
        lastSample = now;
        if (Visible || history.Count > 0)
        {
            // 逐段计算路程，左右往返时速度不会因为方向相反而抵消。
            double dx = position.X - lastPosition.X, dy = position.Y - lastPosition.Y;
            bool moved = Math.Abs(dx) >= 3 || Math.Abs(dy) >= 3;
            if (elapsed > 0)
            {
                double distance = moved ? Math.Sqrt(dx * dx + dy * dy) * 96 / dpi : 0;
                double current = Math.Min(FullSpeed, distance * 1000 / elapsed);
                speed += (current - speed) * (1 - Math.Exp(-elapsed / SpeedFilterMs));
            }
            if (!moved) return;
        }

        lastPosition = position;
        lastMotion = now;
        if (Visible)
            return;

        while (history.Count > 0 && now - history.Peek().Time > WindowMs)
            history.Dequeue();
        history.Enqueue(new Sample { Position = position, Time = now });

        // 仅统计同一轴上的连续大幅折返。
        int minStroke = StrokeDip * dpi / 96;
        Visible = HasShake(true, minStroke) || HasShake(false, minStroke);
        if (Visible)
            history.Clear();
    }

    /// <summary>跟踪波峰和波谷，未达到最小行程的局部反向移动不算折返。</summary>
    private bool HasShake(bool horizontal, int distance)
    {
        int low = int.MaxValue, high = int.MinValue; // 初始行程的两个极值。
        int direction = 0, peak = 0, turns = 0;     // 方向、当前极值、有效折返次数。
        foreach (Sample sample in history)
        {
            int value = horizontal ? sample.Position.X : sample.Position.Y;
            if (direction == 0)
            {
                low = Math.Min(low, value);
                high = Math.Max(high, value);
                if (high - low >= distance)
                {
                    direction = value == high ? 1 : -1;
                    peak = value;
                }
            }
            else if ((value - peak) * direction > 0)
                peak = value;
            else if ((peak - value) * direction >= distance)
            {
                if (++turns == RequiredTurns)
                    return true;
                direction = -direction;
                peak = value;
            }
        }
        return false;
    }

    /// <summary>定时检查是否已停稳。</summary>
    public bool IsIdle(long now)
    {
        return now - lastMotion >= IdleMs;
    }

    /// <summary>丢弃旧轨迹，下一次移动重新识别。</summary>
    public void Reset()
    {
        history.Clear();
        speed = 0;
        Visible = false;
    }
}
