using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ThemeSwitcher.UI;

/// <summary>
/// 面板里全部图标，统一在 16×16 的设计格里、统一 1.5px 圆头描边。
///
/// 为什么集中在一处：改版前三个图标分别是 15px / 12.7px / 18px 三套尺寸、
/// 各自手写一遍坐标，光看代码根本发现不了它们其实不一样大 —— 只有把面板渲染出来
/// 并排看才看得出来。集中之后"同一套尺寸"变成结构上保证的事。
///
/// 为什么手绘而不是字体图标：字体图标在不同机器上会缺字或回落到 emoji，
/// 而这里只有三个图形，手绘的 30 行代码比引入一个图标字体更可控。
/// </summary>
internal static class UiIcons
{
    /// <summary>设计格边长。所有图标都按这个格子给坐标，调用方只传缩放后的矩形。</summary>
    public const float Box = 16f;

    /// <summary>描边宽度（设计格单位）。</summary>
    public const float Stroke = 1.5f;

    /// <summary>太阳：圆 + 8 道短射线。用于「当前是浅色时段」与「屏幕亮度」。</summary>
    public static void Sun(Graphics g, RectangleF box, Color color, float alpha = 1f)
    {
        float s = box.Width / Box;
        float cx = box.X + box.Width / 2f;
        float cy = box.Y + box.Height / 2f;

        using var pen = MakePen(color, s, alpha);
        g.DrawEllipse(pen, cx - 3f * s, cy - 3f * s, 6f * s, 6f * s);
        for (int i = 0; i < 8; i++)
        {
            // 45° 一份。射线从 4.9 画到 6.6：短、留白大，16px 下才不会糊成一团齿轮。
            double a = Math.PI * i / 4.0;
            var p1 = new PointF(
                cx + (float)Math.Cos(a) * 4.9f * s,
                cy + (float)Math.Sin(a) * 4.9f * s);
            var p2 = new PointF(
                cx + (float)Math.Cos(a) * 6.6f * s,
                cy + (float)Math.Sin(a) * 6.6f * s);
            g.DrawLine(pen, p1, p2);
        }
    }

    /// <summary>
    /// 月亮：两个圆求交，用「远离另一圆心」的外弧 + 「朝向另一圆心」的内弧
    /// 闭合成新月。
    ///
    /// 为什么不再手填两段 AddArc 的角度：那样两段的端点根本对不上，
    /// 描边后会在连接处留下一个缺口 —— 16px 下看着就是个"破了个口的 C"。
    /// 现在端点由圆交点算出来，两条弧严格首尾相接，圆头端点自然融合。
    /// </summary>
    public static void Moon(Graphics g, RectangleF box, Color color, float alpha = 1f)
    {
        float s = box.Width / Box;
        var c1 = new PointF(8f, 8.2f);   // 外圆：新月的外缘
        float r1 = 6.1f;
        var c2 = new PointF(11.1f, 6.0f); // 内圆：咬掉的那口
        float r2 = 5.5f;

        if (!TryIntersect(c1, r1, c2, r2, out PointF p1, out PointF p2))
        {
            // 两圆不相交（参数被改坏时）：退回画个圆，至少不崩。
            using var fallback = MakePen(color, s, alpha);
            g.DrawEllipse(fallback,
                box.X + (c1.X - r1) * s, box.Y + (c1.Y - r1) * s, r1 * 2 * s, r1 * 2 * s);
            return;
        }

        float a1 = Angle(c1, p1);
        float a2 = Angle(c1, p2);
        float b1 = Angle(c2, p1);
        float b2 = Angle(c2, p2);

        // 外弧：走"远离内圆心"的那一侧（新月的外缘）。
        float sweepOuter = PickSweep(a1, a2, Angle(c1, c2), far: true);
        // 内弧：从 p2 回到 p1，走"朝向外圆心"的那一侧（凹进去的那口）。
        float sweepInner = PickSweep(b2, b1, Angle(c2, c1), far: false);

        using var pen = MakePen(color, s, alpha);
        using var path = new GraphicsPath();

        // 自己采样成折线，而不是 AddArc：AddArc 会在"当前点"和"新弧起点"之间补一条
        // 连接线，两端只要有一点浮点误差就会留下一条可见的弦（16px 下就是一道划痕）。
        // 采样点两段严格首尾相接，闭合后不会有任何多余线段。
        const int steps = 40;
        var points = new List<PointF>(steps * 2 + 2);
        for (int i = 0; i <= steps; i++)
        {
            points.Add(OnCircle(box, c1, r1, a1 + sweepOuter * i / steps, s));
        }
        for (int i = 0; i <= steps; i++)
        {
            points.Add(OnCircle(box, c2, r2, b2 + sweepInner * i / steps, s));
        }
        path.AddLines(points.ToArray());
        path.CloseFigure();
        g.DrawPath(pen, path);
    }

    private static PointF OnCircle(RectangleF box, PointF c, float r, float deg, float scale)
    {
        double a = deg * Math.PI / 180.0;
        return new PointF(
            box.X + (c.X + r * (float)Math.Cos(a)) * scale,
            box.Y + (c.Y + r * (float)Math.Sin(a)) * scale);
    }

    private static float Angle(PointF from, PointF to) =>
        MathF.Atan2(to.Y - from.Y, to.X - from.X) * 180f / MathF.PI;

    private static float Norm360(float a) => ((a % 360f) + 360f) % 360f;

    private static float AngularDistance(float a, float b)
    {
        float d = MathF.Abs(Norm360(a) - Norm360(b));
        return MathF.Min(d, 360f - d);
    }

    /// <summary>在"顺时针"与"逆时针"两条弧里挑一条：far=true 取中点离 reference 最远的那条。</summary>
    private static float PickSweep(float from, float to, float reference, bool far)
    {
        float cw = Norm360(to - from);
        float ccw = -(360f - cw);
        float dCw = AngularDistance(from + cw / 2f, reference);
        float dCcw = AngularDistance(from + ccw / 2f, reference);
        return far ? (dCw >= dCcw ? cw : ccw) : (dCw <= dCcw ? cw : ccw);
    }

    /// <summary>两圆交点（标准解析解）。无交点时返回 false。</summary>
    private static bool TryIntersect(PointF c1, float r1, PointF c2, float r2,
        out PointF p1, out PointF p2)
    {
        p1 = p2 = PointF.Empty;
        float dx = c2.X - c1.X;
        float dy = c2.Y - c1.Y;
        float d = MathF.Sqrt(dx * dx + dy * dy);
        // 相切/接近相切时 h 会退化成 0：两个交点重合，弧角相等，
        // 采样出来是一条零长或整圈的折线。留 0.05 的余量，宁可走兜底圆。
        if (d < 0.001f
            || d >= r1 + r2 - 0.05f
            || d <= MathF.Abs(r1 - r2) + 0.05f)
        {
            return false;
        }

        float a = (r1 * r1 - r2 * r2 + d * d) / (2f * d);
        float h = MathF.Sqrt(MathF.Max(0f, r1 * r1 - a * a));
        float mx = c1.X + a * dx / d;
        float my = c1.Y + a * dy / d;
        float ox = -dy * h / d;
        float oy = dx * h / d;
        p1 = new PointF(mx + ox, my + oy);
        p2 = new PointF(mx - ox, my - oy);
        return true;
    }

    /// <summary>关闭：16px 格里 11px 宽的叉。命中的是外面 32×32 的盒子，不是这个叉。</summary>
    public static void Close(Graphics g, RectangleF box, Color color, float alpha = 1f)
    {
        float s = box.Width / Box;
        using var pen = MakePen(color, s, alpha);
        float a = 5.0f * s;
        float b = 11.0f * s;
        g.DrawLine(pen, box.X + a, box.Y + a, box.X + b, box.Y + b);
        g.DrawLine(pen, box.X + b, box.Y + a, box.X + a, box.Y + b);
    }

    private static Pen MakePen(Color color, float scale, float alpha)
    {
        var pen = new Pen(alpha >= 0.999f ? color : Blend(color, alpha), Stroke * scale)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        return pen;
    }

    private static Color Blend(Color c, float alpha) =>
        Color.FromArgb((int)Math.Round(c.A * alpha), c.R, c.G, c.B);
}
