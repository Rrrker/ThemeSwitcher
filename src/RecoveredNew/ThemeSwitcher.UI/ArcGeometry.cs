using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ThemeSwitcher.UI;

/// <summary>
/// 24 小时弧线的几何。
///
/// 用一条三次贝塞尔曲线承载一整天：t=0 是 00:00，t=1 是 24:00。
/// 弧线、刻度、两端的拖动手柄全部由同一条曲线采样得出，
/// 所以浅色时段的起止点永远精确落在弧线上，不会出现“手柄飘出轨道”的问题。
///
/// 设计稿里的点来自 mockups/panel.js，这里一一对应：
///   P0(10,78) P1(92,38) P2(240,38) P3(322,78)，视箱 -2,30,336,70。
/// </summary>
public static class ArcGeometry
{
    public const float ViewX = -2f;
    public const float ViewY = 30f;
    public const float ViewW = 336f;
    public const float ViewH = 70f;

    private static readonly PointF P0 = new(10f, 78f);
    private static readonly PointF P1 = new(92f, 38f);
    private static readonly PointF P2 = new(240f, 38f);
    private static readonly PointF P3 = new(322f, 78f);

    /// <summary>按时间比例取弧上的点。t ∈ [0,1]。</summary>
    public static PointF PointAt(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float u = 1f - t;
        float a = u * u * u;
        float b = 3f * u * u * t;
        float c = 3f * u * t * t;
        float d = t * t * t;
        return new PointF(
            a * P0.X + b * P1.X + c * P2.X + d * P3.X,
            a * P0.Y + b * P1.Y + c * P2.Y + d * P3.Y);
    }

    /// <summary>按“当天第几分钟”取弧上的点。</summary>
    public static PointF PointAtMinute(double minuteOfDay) =>
        PointAt((float)(Math.Clamp(minuteOfDay, 0, 1440) / 1440.0));

    /// <summary>
    /// 生成 [t0,t1] 区间的折线路径。
    ///
    /// 为什么不用 GraphicsPath 的贝塞尔 + 虚线：
    /// 弯曲路径上的 dash 长度和角度都不可控，浅色时段的起止点会对不准刻度。
    /// 采样成折线后，每个点都能精确对应一个时刻。
    /// </summary>
    public static PointF[] SamplePath(float t0, float t1, int segments)
    {
        if (segments < 1)
        {
            segments = 1;
        }
        var pts = new PointF[segments + 1];
        for (int i = 0; i <= segments; i++)
        {
            float t = t0 + (t1 - t0) * i / segments;
            pts[i] = PointAt(t);
        }
        return pts;
    }

    /// <summary>把折线转成 GraphicsPath（用于描边）。</summary>
    public static GraphicsPath BuildPath(float t0, float t1, int segments)
    {
        var path = new GraphicsPath();
        PointF[] pts = SamplePath(t0, t1, segments);
        if (pts.Length >= 2)
        {
            path.AddLines(pts);
        }
        return path;
    }

    /// <summary>
    /// 反解：给定视箱内的点，找出曲线上最接近的 t。
    ///
    /// 拖动时用这个把鼠标位置映射回时刻。用等距粗采样 + 局部细化，
    /// 精度足够（约 0.2 分钟），又不用解三次方程。
    /// </summary>
    public static float NearestT(PointF target)
    {
        float best = 0f;
        float bestD = float.MaxValue;

        const int coarse = 200;
        for (int i = 0; i <= coarse; i++)
        {
            float t = i / (float)coarse;
            PointF p = PointAt(t);
            float dx = p.X - target.X;
            float dy = p.Y - target.Y;
            float d = dx * dx + dy * dy;
            if (d < bestD)
            {
                bestD = d;
                best = t;
            }
        }

        // 在最好的粗采样点附近细化，步长缩到 1/20。
        float span = 1f / coarse;
        float lo = Math.Max(0f, best - span);
        float hi = Math.Min(1f, best + span);
        const int fine = 20;
        for (int i = 0; i <= fine; i++)
        {
            float t = lo + (hi - lo) * i / fine;
            PointF p = PointAt(t);
            float dx = p.X - target.X;
            float dy = p.Y - target.Y;
            float d = dx * dx + dy * dy;
            if (d < bestD)
            {
                bestD = d;
                best = t;
            }
        }
        return best;
    }

    /// <summary>刻度位置：每 tickHours 小时一根。</summary>
    public static IEnumerable<(float T, PointF P)> Ticks(int tickHours = 6)
    {
        for (int h = 0; h <= 24; h += tickHours)
        {
            float t = h / 24f;
            yield return (t, PointAt(t));
        }
    }

    /// <summary>
    /// 把视箱坐标映射成控件坐标。
    ///
    /// 曲线横向只占 312px 宽（10→322），但控件可能更宽。
    /// 用等比缩放 + 居中，保证弧线不会被拉扁。
    /// </summary>
    public static GraphicsPath ScaledPath(RectangleF bounds, float t0, float t1, int segments)
    {
        var path = new GraphicsPath();
        PointF[] pts = SamplePath(t0, t1, segments);
        for (int i = 0; i < pts.Length; i++)
        {
            pts[i] = ToClient(pts[i], bounds);
        }
        if (pts.Length >= 2)
        {
            path.AddLines(pts);
        }
        return path;
    }

    /// <summary>视箱坐标 → 控件坐标。</summary>
    public static PointF ToClient(PointF p, RectangleF bounds)
    {
        float sx = bounds.Width / ViewW;
        float sy = bounds.Height / ViewH;
        // 取较小缩放比，避免纵向被压扁。
        float s = Math.Min(sx, sy);
        float offX = bounds.X + (bounds.Width - ViewW * s) / 2f;
        float offY = bounds.Y + (bounds.Height - ViewH * s) / 2f;
        return new PointF(offX + (p.X - ViewX) * s, offY + (p.Y - ViewY) * s);
    }

    /// <summary>控件坐标 → 视箱坐标（拖动时用）。</summary>
    public static PointF ToView(PointF p, RectangleF bounds)
    {
        float sx = bounds.Width / ViewW;
        float sy = bounds.Height / ViewH;
        float s = Math.Min(sx, sy);
        if (s <= 0f)
        {
            return p;
        }
        float offX = bounds.X + (bounds.Width - ViewW * s) / 2f;
        float offY = bounds.Y + (bounds.Height - ViewH * s) / 2f;
        return new PointF(ViewX + (p.X - offX) / s, ViewY + (p.Y - offY) / s);
    }

    /// <summary>把时刻吸附到 step 分钟。</summary>
    public static int Snap(double minuteOfDay, int step = 15)
    {
        if (step <= 1)
        {
            return (int)Math.Round(minuteOfDay);
        }
        return (int)(Math.Round(minuteOfDay / step) * step);
    }
}
