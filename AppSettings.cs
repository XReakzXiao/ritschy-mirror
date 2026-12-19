using System.Text.Json;
using System.Text.Json.Serialization;

namespace RitschyMirror;

/// <summary>
/// App-Ebene (app_settings.json) — getrennt von mirror_config.json (Render-Parameter).
/// Offline-Build: nur noch der automatische Spiegel-Start. Alte agent_*-Felder in
/// bestehenden Dateien werden beim Lesen ignoriert und nie verwendet.
/// </summary>
public sealed class AppSettings
{
    // Spiegelung beim App-Start automatisch beginnen (sonst nur Tray-idle).
    [JsonPropertyName("autostart_mirror")] public bool AutostartMirror { get; set; } = false;

    private static readonly JsonSerializerOptions ReadOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
    private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true };

    public static AppSettings Load(string path)
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), ReadOpts) ?? new AppSettings(); }
        catch { return new AppSettings(); }
    }

    public void Save(string path)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(this, WriteOpts)); } catch { }
    }
}
