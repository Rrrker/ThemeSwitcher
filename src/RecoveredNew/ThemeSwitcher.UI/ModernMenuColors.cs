using System.Drawing;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

internal class ModernMenuColors : ProfessionalColorTable
{
	private readonly ThemePalette _pal;

	public override Color MenuBorder => _pal.Border;

	public override Color ToolStripBorder => _pal.Border;

	public override Color ToolStripContentPanelGradientBegin => _pal.SurfaceElevated;

	public override Color ToolStripContentPanelGradientEnd => _pal.SurfaceElevated;

	public override Color ToolStripPanelGradientBegin => _pal.SurfaceElevated;

	public override Color ToolStripPanelGradientEnd => _pal.SurfaceElevated;

	public override Color MenuStripGradientBegin => _pal.SurfaceElevated;

	public override Color MenuStripGradientEnd => _pal.SurfaceElevated;

	public override Color ToolStripGradientBegin => _pal.SurfaceElevated;

	public override Color ToolStripGradientMiddle => _pal.SurfaceElevated;

	public override Color ToolStripGradientEnd => _pal.SurfaceElevated;

	public override Color MenuItemSelected => ControlPaint.Light(_pal.Accent, 0.4f);

	public override Color MenuItemSelectedGradientBegin => ControlPaint.Light(_pal.Accent, 0.4f);

	public override Color MenuItemSelectedGradientEnd => ControlPaint.Light(_pal.Accent, 0.4f);

	public override Color MenuItemBorder => _pal.Accent;

	public override Color MenuItemPressedGradientBegin => _pal.SurfaceVariant;

	public override Color MenuItemPressedGradientMiddle => _pal.SurfaceVariant;

	public override Color MenuItemPressedGradientEnd => _pal.SurfaceVariant;

	public override Color CheckBackground => _pal.Accent;

	public override Color CheckPressedBackground => _pal.Accent;

	public override Color CheckSelectedBackground => _pal.Accent;

	public override Color SeparatorDark => _pal.Border;

	public override Color SeparatorLight => _pal.Border;

	public override Color ImageMarginGradientBegin => _pal.SurfaceElevated;

	public override Color ImageMarginGradientMiddle => _pal.SurfaceElevated;

	public override Color ImageMarginGradientEnd => _pal.SurfaceElevated;

	public ModernMenuColors(ThemePalette pal)
	{
		_pal = pal;
	}
}
