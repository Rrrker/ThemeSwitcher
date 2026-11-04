using System.Windows.Forms;

namespace ThemeSwitcher.UI;

public class ModernMenuRenderer : ToolStripProfessionalRenderer
{
	private readonly ThemePalette _pal;

	public ModernMenuRenderer(ThemePalette pal)
		: base(new ModernMenuColors(pal))
	{
		_pal = pal;
		base.RoundedEdges = true;
	}

	protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
	{
		if (!e.Item.Enabled)
		{
			e.TextColor = _pal.OnSurfaceSecondary;
		}
		else if (e.Item.Selected || e.Item is ToolStripMenuItem { Checked: not false })
		{
			e.TextColor = _pal.OnSurface;
		}
		else
		{
			e.TextColor = _pal.OnSurface;
		}
		base.OnRenderItemText(e);
	}
}
