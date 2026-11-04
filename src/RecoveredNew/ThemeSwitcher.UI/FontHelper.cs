using System;
using System.Drawing;
using System.Drawing.Text;

namespace ThemeSwitcher.UI;

public static class FontHelper
{
	private static readonly string PreferredFamily;

	public static Font Ui9 { get; }

	public static Font Ui8 { get; }

	public static Font Ui9Bold { get; }

	public static Font Ui14Bold { get; }

	static FontHelper()
	{
		PreferredFamily = ResolveFamily();
		Ui9 = new Font(PreferredFamily, 9f, FontStyle.Regular);
		Ui8 = new Font(PreferredFamily, 8f, FontStyle.Regular);
		Ui9Bold = new Font(PreferredFamily, 9f, FontStyle.Bold);
		Ui14Bold = new Font(PreferredFamily, 14f, FontStyle.Bold);
	}

	private static string ResolveFamily()
	{
		try
		{
			using InstalledFontCollection installedFontCollection = new InstalledFontCollection();
			FontFamily[] families = installedFontCollection.Families;
			foreach (FontFamily fontFamily in families)
			{
				if (string.Equals(fontFamily.Name, "Segoe UI Variable Text", StringComparison.OrdinalIgnoreCase))
				{
					return fontFamily.Name;
				}
			}
		}
		catch
		{
		}
		return "Segoe UI";
	}
}
