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
    private const int IdleMs = 60; // 给采样、绘制和屏幕刷新留出时间，在 100 毫秒内开始缩小。

    // 一个采样点及其单调时钟时间，避免系统改时影响判断。
    private struct Sample
    {
        public Point Position;
        public long Time;
    }

    private readonly Queue<Sample> history = new Queue<Sample>(); // 仅保留最近的轨迹。
    private Point lastPosition; // 最近一次有效移动的位置。
    private long lastMotion;    // 最近一次有效移动的时间（毫秒）。

    public bool Visible { get; private set; } // 当前是否显示放大箭头。

    /// <summary>输入一次位置采样。忽略轻微抖动，并按显示器缩放调整距离阈值。</summary>
    public void Move(Point position, long now, int dpi)
    {
        if ((Visible || history.Count > 0) &&
            Math.Abs(position.X - lastPosition.X) < 3 && Math.Abs(position.Y - lastPosition.Y) < 3)
            return;

        lastPosition = position;
        lastMotion = now;
        if (Visible)
            return;

        while (history.Count > 0 && now - history.Peek().Time > WindowMs)
            history.Dequeue();
        history.Enqueue(new Sample { Position = position, Time = now });

        // 仅统计同一轴上的连续大幅折返。
        int distance = StrokeDip * dpi / 96;
        Visible = HasShake(true, distance) || HasShake(false, distance);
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

    /// <summary>到达这个时刻后，放大箭头开始逐渐缩小。</summary>
    public long IdleAt { get { return lastMotion + IdleMs; } }

    /// <summary>定时检查是否已停稳。</summary>
    public bool IsIdle(long now)
    {
        return now >= IdleAt;
    }

    /// <summary>丢弃旧轨迹，下一次移动重新识别。</summary>
    public void Reset()
    {
        history.Clear();
        Visible = false;
    }
}
