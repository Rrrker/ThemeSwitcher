using System.Drawing;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 托盘右键菜单的渲染器：只改文字颜色，其它交给
/// <see cref="ToolStripProfessionalRenderer"/> + <see cref="ModernMenuColors"/>。
///
/// 文字颜色三档和面板一致：可用 = Text，禁用 = TextMuted（"当前：浅色"那一行就是禁用的）。
/// </summary>
public sealed class ModernMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly ThemeTokens _tokens;

    public ModernMenuRenderer(ThemeTokens tokens)
        : base(new ModernMenuColors(tokens))
    {
        _tokens = tokens;
        RoundedEdges = true;
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? _tokens.Text : _tokens.TextMuted;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(_tokens.Surface);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }
}
