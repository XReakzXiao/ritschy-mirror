using System;
using System.Reflection;

namespace RitschyMirror;

internal static class AppInfo
{
	public const string Name = "RitschyMirrorZHCN";

	public const string RepoUrl = "https://github.com/RitschyRigz/ritschy-mirror";

	public const string Copyright = "© 2026 RitschyRigz（原作者）· MIT 许可证";

	public static string Version
	{
		get
		{
			Version version = Assembly.GetExecutingAssembly().GetName().Version;
			if ((object)version != null)
			{
				return $"{version.Major}.{version.Minor}.{version.Build}";
			}
			return "1.0.0";
		}
	}
}
