using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ThemeSwitcher.Native;

namespace ThemeSwitcher.UI;

public class ModernForm : Form
{
	protected readonly ThemePalette Pal;

	public ModernForm(ThemePalette pal)
	{
		Pal = pal;
		DoubleBuffered = true;
		BackColor = pal.Surface;
		ForeColor = pal.OnSurface;
		Font = FontHelper.Ui9;
		SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, value: true);
		base.StartPosition = FormStartPosition.CenterScreen;
	}

	protected override void OnHandleCreated(EventArgs e)
	{
		base.OnHandleCreated(e);
		if (base.IsHandleCreated)
		{
			Win32.ApplyRoundedCorners(base.Handle);
			Win32.ApplyImmersiveDarkMode(base.Handle, Pal.IsDark);
		}
	}

	public static GraphicsPath RoundedPath(Rectangle r, int radius)
	{
		GraphicsPath graphicsPath = new GraphicsPath();
		int num = radius * 2;
		graphicsPath.AddArc(r.X, r.Y, num, num, 180f, 90f);
		graphicsPath.AddArc(r.Right - num, r.Y, num, num, 270f, 90f);
		graphicsPath.AddArc(r.Right - num, r.Bottom - num, num, num, 0f, 90f);
		graphicsPath.AddArc(r.X, r.Bottom - num, num, num, 90f, 90f);
		graphicsPath.CloseFigure();
		return graphicsPath;
	}
}
