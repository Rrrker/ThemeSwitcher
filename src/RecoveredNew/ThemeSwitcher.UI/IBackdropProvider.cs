using System.Drawing;

namespace ThemeSwitcher.UI;

/// <summary>
/// 由父容器提供“局部背景”。
///
/// 面板的背景是一整块纵向渐变，而里面的自绘控件（弧线、滑条、开关、分段控件）
/// 各自只负责画自己的内容。如果它们用 <c>g.Clear(父底色)</c> 填背景，
/// 就会在渐变上补出一块块纯色补丁——浅色主题下尤其明显，像贴了几个白方块。
///
/// 所以约定：父容器实现这个接口并画出该控件位置对应的一小片渐变，
/// 控件只管调用，不关心渐变怎么算。
/// </summary>
public interface IBackdropProvider
{
    /// <summary>
    /// 把父容器的背景画进 <paramref name="childBounds"/>（控件在父容器中的矩形）。
    /// </summary>
    void PaintBackdrop(Graphics g, Rectangle childBounds);
}
