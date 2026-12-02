using System.Drawing;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 托盘右键菜单的配色表，直接从面板的 <see cref="ThemeTokens"/> 取色。
///
/// 为什么改到这里：改版前菜单用的是另一套 ThemePalette（纯灰 + 系统 accent），
/// 面板用的是蓝灰 + 固定蓝。同一个程序的右键菜单和面板像两个产品，
/// 而且菜单的 hover 用 <c>ControlPaint.Light(accent, 0.4f)</c> —— 在深色菜单上
/// 会闪成一大块亮蓝。现在只有一套 token，菜单的 hover 是淡淡的强调色。
///
/// 注意：给 Win32 菜单的颜色必须是**实色**，半透明色在这里会被画成纯色或直接错色，
/// 所以统一用 <see cref="ThemeTokens.Over"/> 压到菜单底色上。
/// </summary>
internal sealed class ModernMenuColors : ProfessionalColorTable
{
    private readonly ThemeTokens _t;
    private readonly Color _surface;

    public ModernMenuColors(ThemeTokens tokens)
    {
        _t = tokens;
        _surface = tokens.Surface;
        UseSystemColors = false;
    }

    private Color Flat(Color c) => ThemeTokens.Over(c, _surface);

    public override Color MenuBorder => Flat(_t.LineStrong);

    public override Color ToolStripBorder => Flat(_t.Line);

    public override Color ToolStripDropDownBackground => _surface;

    public override Color ToolStripContentPanelGradientBegin => _surface;

    public override Color ToolStripContentPanelGradientEnd => _surface;

    public override Color ToolStripPanelGradientBegin => _surface;

    public override Color ToolStripPanelGradientEnd => _surface;

    public override Color MenuStripGradientBegin => _surface;

    public override Color MenuStripGradientEnd => _surface;

    public override Color ToolStripGradientBegin => _surface;

    public override Color ToolStripGradientMiddle => _surface;

    public override Color ToolStripGradientEnd => _surface;

    // ---- 悬停 / 按下：一个淡强调色，一个略深的表面 ----
    public override Color MenuItemSelected => Flat(_t.AccentSoft);

    public override Color MenuItemSelectedGradientBegin => Flat(_t.AccentSoft);

    public override Color MenuItemSelectedGradientEnd => Flat(_t.AccentSoft);

    public override Color MenuItemBorder => _surface; // 不要描边，靠底色区分

    public override Color MenuItemPressedGradientBegin => _t.Surface2;

    public override Color MenuItemPressedGradientMiddle => _t.Surface2;

    public override Color MenuItemPressedGradientEnd => _t.Surface2;

    public override Color CheckBackground => _t.Accent;

    public override Color CheckPressedBackground => _t.Accent;

    public override Color CheckSelectedBackground => _t.Accent;

    public override Color SeparatorDark => Flat(_t.Line);

    public override Color SeparatorLight => Flat(_t.Line);

    public override Color ImageMarginGradientBegin => _surface;

    public override Color ImageMarginGradientMiddle => _surface;

    public override Color ImageMarginGradientEnd => _surface;
}
