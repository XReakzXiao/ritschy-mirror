using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace RitschyMirror;

internal static class AppIcon
{
	public static Icon Load(bool small = true)
	{
		return LoadNamed("app.ico", small);
	}

	public static Icon LoadStatus(bool running)
	{
		return LoadNamed(running ? "app_on.ico" : "app_off.ico", small: true);
	}

	private static Icon LoadNamed(string resource, bool small)
	{
		try
		{
			using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
			if (stream != null)
			{
				return small ? new Icon(stream, SystemInformation.SmallIconSize) : new Icon(stream, 256, 256);
			}
		}
		catch
		{
		}
		return (Icon)SystemIcons.Application.Clone();
	}
}
