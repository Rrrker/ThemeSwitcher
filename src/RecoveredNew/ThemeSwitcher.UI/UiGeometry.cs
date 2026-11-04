using System.Drawing;
using System.Drawing.Drawing2D;

namespace ThemeSwitcher.UI;

internal static class UiGeometry
{
	public static GraphicsPath RoundedRect(Rectangle r, int radius)
	{
		GraphicsPath graphicsPath = new GraphicsPath();
		int num = radius * 2;
		if (num >= r.Width)
		{
			num = r.Width;
		}
		if (num >= r.Height)
		{
			num = r.Height;
		}
		graphicsPath.AddArc(r.X, r.Y, num, num, 180f, 90f);
		graphicsPath.AddArc(r.Right - num, r.Y, num, num, 270f, 90f);
		graphicsPath.AddArc(r.Right - num, r.Bottom - num, num, num, 0f, 90f);
		graphicsPath.AddArc(r.X, r.Bottom - num, num, num, 90f, 90f);
		graphicsPath.CloseFigure();
		return graphicsPath;
	}
}
