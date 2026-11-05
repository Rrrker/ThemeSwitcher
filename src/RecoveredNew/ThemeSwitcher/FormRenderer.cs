using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using ThemeSwitcher.Core;
using ThemeSwitcher.Forms;
using ThemeSwitcher.Models;
using ThemeSwitcher.UI;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher;

/// <summary>
/// 调试用：把快捷面板离屏绘制成 PNG。
///
/// 意义：这是 WinForms 自绘界面，靠读代码没法确认弧线、字号、间距对不对。
/// 有了它就能无人值守出图核对，不必每次手动截屏。
/// 只在带 --render-panel 参数时调用，正常运行时完全不参与。
/// </summary>
internal static class FormRenderer
{
    /// <summary>PNG 文件头，用来确认落盘内容真的是 PNG 而不是半截文件。</summary>
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    public static void RenderPanelToFile(Config config, string path) => Render(config, path, null);

    /// <summary>渲染指定明暗版本，用于深浅两版对照。</summary>
    public static void RenderPanelToFile(Config config, string path, bool dark) =>
        Render(config, path, dark);

    /// <summary>
    /// 校验渲染产物：文件存在、非空、且确实以 PNG 头开始。
    ///
    /// 存在意义：渲染“没抛异常”不等于“出了正确的图”。磁盘写到一半、
    /// 路径被重定向、GDI 保存静默失败都会留下 0 字节或半截文件，
    /// 而调用方只看退出码就会当成通过。
    /// </summary>
    public static bool VerifyRendered(string path, out string problem)
    {
        problem = string.Empty;
        try
        {
            string full = Path.GetFullPath(path);
            if (!File.Exists(full))
            {
                problem = "渲染产物不存在: " + full;
                return false;
            }

            var info = new FileInfo(full);
            if (info.Length <= PngSignature.Length)
            {
                problem = $"渲染产物为空或过小（{info.Length} 字节）: {full}";
                return false;
            }

            var head = new byte[PngSignature.Length];
            using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (fs.Read(head, 0, head.Length) != head.Length)
                {
                    problem = "渲染产物读不到完整的 PNG 头: " + full;
                    return false;
                }
            }

            for (int i = 0; i < PngSignature.Length; i++)
            {
                if (head[i] != PngSignature[i])
                {
                    problem = "渲染产物不是有效的 PNG（文件头不匹配）: " + full;
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            problem = "校验渲染产物失败: " + ex.Message;
            return false;
        }
    }

    private static void Render(Config config, string path, bool? forceDark)
    {
        // 强制走真实布局路径：创建窗体、摆控件，再 DrawToBitmap。
        using var form = new QuickPanelForm(config, forceDark);

        // 窗体必须先创建句柄，否则布局里的 CreateGraphics 会失败。
        form.Show();
        Application.DoEvents();
        // 让未处理的消息跑完，避免控件还没绘制完就被拷走。
        Application.DoEvents();

        int w = form.Width;
        int h = form.Height;
        Logger.Info($"渲染面板 {w}x{h} -> {path}");
        Console.WriteLine($"面板尺寸 {w}x{h}");

        string fullPath = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // DrawToBitmap 产出的位图在部分环境下会被 GDI 句柄占住，
        // 直接 Save 会抛 "A generic error occurred in GDI+"。
        // 这里先叠到干净位图，再经内存流落盘——两步都绕开了有问题的句柄路径。
        using (var source = new Bitmap(w, h))
        {
            form.DrawToBitmap(source, new Rectangle(0, 0, w, h));

            using var clean = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(clean))
            {
                g.DrawImageUnscaled(source, 0, 0);
            }

            // 先编码到内存，再一次性写文件：避免 Image.Save 直接写盘时的编码器问题。
            using var ms = new MemoryStream();
            clean.Save(ms, ImageFormat.Png);
            File.WriteAllBytes(fullPath, ms.ToArray());
        }

        form.Hide();
    }
}
