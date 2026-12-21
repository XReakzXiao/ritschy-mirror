namespace RitschyMirror;

public sealed class WindowInfo
{
	public nint Hwnd { get; set; }

	public string Title { get; set; } = "";

	public string Exe { get; set; } = "";

	public int Pid { get; set; }

	public string DisplayName
	{
		get
		{
			if (!string.IsNullOrWhiteSpace(Exe))
			{
				return Title + "  (" + Exe + ")";
			}
			return Title;
		}
	}
}
