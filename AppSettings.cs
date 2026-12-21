using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RitschyMirror;

public sealed class AppSettings
{
	private static readonly JsonSerializerOptions ReadOpts = new JsonSerializerOptions
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true
	};

	private static readonly JsonSerializerOptions WriteOpts = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	[JsonPropertyName("autostart_mirror")]
	public bool AutostartMirror { get; set; }

	public static AppSettings Load(string path)
	{
		try
		{
			return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), ReadOpts) ?? new AppSettings();
		}
		catch
		{
			return new AppSettings();
		}
	}

	public void Save(string path)
	{
		try
		{
			File.WriteAllText(path, JsonSerializer.Serialize(this, WriteOpts));
		}
		catch
		{
		}
	}
}
