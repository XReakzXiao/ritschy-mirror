namespace RitschyMirror;

internal readonly struct MonitorMeta
{
	public readonly string Friendly;

	public readonly string DevicePath;

	public MonitorMeta(string friendly, string devicePath)
	{
		Friendly = friendly;
		DevicePath = devicePath;
	}
}
