namespace RitschyMirror;

public sealed class DisplayInfo
{
	public int Index { get; set; }

	public string Name { get; set; } = "";

	public string Friendly { get; set; } = "";

	public string Key { get; set; } = "";

	public string Resolution { get; set; } = "";

	public bool Hdr { get; set; }

	public string Adapter { get; set; } = "";

	public int Left { get; set; }

	public int Top { get; set; }

	public int Right { get; set; }

	public int Bottom { get; set; }

	public string DisplayName
	{
		get
		{
			if (!string.IsNullOrWhiteSpace(Friendly))
			{
				return Friendly;
			}
			return Name;
		}
	}
}
