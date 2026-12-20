using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace RitschyMirror;

/// <summary>
/// Laufzeit-Konfiguration, gelesen aus mirror_config.json.
///
/// Zwei Wirk-Klassen (siehe <see cref="LiveKeys"/> / <see cref="StructKeys"/>):
///   • LIVE   — Bild/Geometrie, wirkt sofort per Hot-Reload (FileWatcher in MirrorEngine).
///   • STRUCT — Aufloesung/Display/Fenster-Modus, wirkt erst bei Render-Neustart.
///
/// Die Datei ist die EINZIGE Wahrheit: lokale GUI, lokaler HTTP-Agent und (Fallback)
/// das Cockpit ueber WinRM schreiben alle dieselbe Datei; der Render-Loop liest sie live.
/// </summary>
public sealed class MirrorConfig
{
    // ── Tonemapping / Bild (live) ────────────────────────────────────────
    [JsonPropertyName("tonemap_enabled")]  public bool TonemapEnabled { get; set; } = true;
    [JsonPropertyName("operator")]         public string Operator { get; set; } = "bt2390";
    [JsonPropertyName("source_peak_nits")] public float SourcePeakNits { get; set; } = 1000f;
    [JsonPropertyName("target_paperwhite")] public float TargetPaperwhite { get; set; } = 200f;
    [JsonPropertyName("exposure")]         public float Exposure { get; set; } = 0f;
    [JsonPropertyName("saturation")]       public float Saturation { get; set; } = 1f;
    [JsonPropertyName("contrast")]         public float Contrast { get; set; } = 1f;
    [JsonPropertyName("gamma")]            public float Gamma { get; set; } = 1f;
    [JsonPropertyName("content_offset_y")] public int ContentOffsetY { get; set; } = 0;

    // ── Layout / Geometrie (live) ────────────────────────────────────────
    // layout_mode: "fit" (1:1, nichts abgeschnitten) | "stretch" | "top_strip" (21:9→16:9 oben)
    //              | "crop_region" (frei definiertes Quell-Rechteck)
    [JsonPropertyName("layout_mode")]      public string LayoutMode { get; set; } = "top_strip";
    // Quell-Crop in 0..1 (nur fuer layout_mode="crop_region"): Ausschnitt der Quelle.
    [JsonPropertyName("crop_x")]           public float CropX { get; set; } = 0f;
    [JsonPropertyName("crop_y")]           public float CropY { get; set; } = 0f;
    [JsonPropertyName("crop_w")]           public float CropW { get; set; } = 1f;
    [JsonPropertyName("crop_h")]           public float CropH { get; set; } = 1f;
    // Maus-Cursor in die Ausgabe komponieren (Desktop Duplication liefert ihn separat).
    [JsonPropertyName("show_cursor")]      public bool ShowCursor { get; set; } = false;
    [JsonPropertyName("vsync")]            public bool Vsync { get; set; } = true;
    // Schlafmodus + Monitor-Abschaltung verhindern, solange gespiegelt wird (wie ein Videoplayer).
    // Default an; live umschaltbar (wirkt sofort am laufenden Mirror).
    [JsonPropertyName("keep_awake")]       public bool KeepAwake { get; set; } = true;

    // ── Leistung (GPU/CPU unter Last) ────────────────────────────────────
    // render_scale: Prozent der Ausgabefenster-Aufloesung fuer den teuren Shader-Pass.
    // Die Capture bleibt nativ; DXGI skaliert das Ergebnis auf das Zielfenster.
    [JsonPropertyName("render_scale")]     public int RenderScale { get; set; } = 75;
    // 0 = nur VSync/Display-Takt, >0 = zusaetzliche Obergrenze in Bildern/Sekunde (live).
    [JsonPropertyName("max_fps")]          public int MaxFps { get; set; } = 60;
    // Bei anhaltendem GPU-Druck (Present dauerhaft teuer) automatisch auf ein stabiles
    // 40-FPS-Ziel zurueckschalten; gilt bis zum naechsten Session-Neustart.
    [JsonPropertyName("adaptive_pacing")]  public bool AdaptivePacing { get; set; } = true;
    // Nicht blockierendes Present (DXGI_PRESENT_DO_NOT_WAIT). Verhindert, dass ein von
    // GPU-Konkurrenz belegter Present-Aufruf den Renderthread 0.1-3s blockiert; bei
    // "WasStillDrawing" wird der bereits gezeichnete Backbuffer beim naechsten Takt erneut
    // Presentet. Abschaltbar fuer altes blockierendes Verhalten.
    [JsonPropertyName("nonblocking_present")] public bool NonBlockingPresent { get; set; } = true;
    // Experimentell, default AUS: GPU-Schedulingklasse RealTime nur fuer diesen Prozess.
    // Nur zusammen mit priority_mode=high; CPU bleibt High/TimeCritical wie bisher. Externer
    // Watchdog + automatischer Fallback auf High bei Heartbeat-/Stall-/Skip-Problemen.
    [JsonPropertyName("gpu_realtime_experiment")] public bool GpuRealtimeExperiment { get; set; } = true;
    // "normal" | "above_normal" | "high" (Default in 1.3.3) — bewusst kein Realtime-Prozess.
    [JsonPropertyName("priority_mode")]    public string PriorityMode { get; set; } = "high";

    // ── Quelle: ganzer Monitor ODER ein Fenster (Neustart noetig) ────────
    // capture_mode: "monitor" (ganzer Bildschirm via Desktop Duplication, Default) |
    //               "window"  (ein Fenster / eine Vollbild-App via Windows.Graphics.Capture).
    // Im Fenster-Modus wird NUR das Fenster gespiegelt → beim Raustaben bleibt der Desktop unsichtbar.
    [JsonPropertyName("capture_mode")]     public string CaptureMode { get; set; } = "monitor";
    // Fenster-Identität (nur capture_mode="window"): Exe (primär, stabil) + Titel (sekundär, zum
    // Unterscheiden mehrerer Fenster derselben Exe). Analog zur umsteck-festen Monitor-Identität.
    [JsonPropertyName("window_exe")]       public string WindowExe { get; set; } = "";
    [JsonPropertyName("window_title")]     public string WindowTitle { get; set; } = "";

    // ── Struktur (Neustart noetig) ───────────────────────────────────────
    [JsonPropertyName("output_bit_depth")] public int OutputBitDepth { get; set; } = 10;
    // Monitor-Auswahl: bevorzugt über stabile Identität (key = monitorDevicePath, label = EDID-Name),
    // damit Umstecken / geänderte Enumerations-Reihenfolge die Auswahl NICHT verwürfelt. Der Index
    // bleibt als Abwärtskompat-Fallback (alte Configs ohne key) erhalten.
    [JsonPropertyName("source_display")]   public int SourceDisplay { get; set; } = 0;
    [JsonPropertyName("target_display")]   public int TargetDisplay { get; set; } = 0;
    [JsonPropertyName("source_key")]       public string SourceKey { get; set; } = "";
    [JsonPropertyName("source_label")]     public string SourceLabel { get; set; } = "";
    [JsonPropertyName("target_key")]       public string TargetKey { get; set; } = "";
    [JsonPropertyName("target_label")]     public string TargetLabel { get; set; } = "";
    // output_mode: "windowed" | "borderless" | "fullscreen_block" (Maus-Sperre).
    // Leer = aus dem alten `windowed`-Flag abgeleitet (Abwaerts-Kompatibilitaet).
    [JsonPropertyName("output_mode")]      public string OutputMode { get; set; } = "";
    // Aufgabenleisten-Symbol ausblenden (Standard an): Das Spiegel-Fenster bleibt sichtbar,
    // das Tray-Symbol bleibt erreichbar. Wirkt beim naechsten Render-Start; das Einstellungs-
    // fenster selbst uebernimmt den Wert beim naechsten Oeffnen.
    [JsonPropertyName("hide_taskbar_icon")] public bool HideTaskbarIcon { get; set; } = true;
    [JsonPropertyName("windowed")]         public bool Windowed { get; set; } = true;
    [JsonPropertyName("window_width")]     public int WindowWidth { get; set; } = 1280;
    [JsonPropertyName("window_height")]    public int WindowHeight { get; set; } = 720;
    // 0 = aus dem Ziel-Display ableiten; >0 = Override.
    [JsonPropertyName("output_width")]     public int OutputWidth { get; set; } = 0;
    [JsonPropertyName("output_height")]    public int OutputHeight { get; set; } = 0;

    /// <summary>Operator-String → Shader-Konstante (muss zu Tonemap.hlsl passen).</summary>
    public int OperatorId => Operator?.ToLowerInvariant() switch
    {
        "reinhard" => 1,
        "hable"    => 2,
        "aces"     => 3,
        _          => 0, // bt2390 (Default)
    };

    public int ResolveRenderScale() => Math.Clamp(RenderScale, 25, 100);
    public int ResolveMaxFps() => MaxFps <= 0 ? 0 : Math.Clamp(MaxFps, 15, 240);
    public string ResolvePriorityMode()
    {
        var p = (PriorityMode ?? "").Trim().ToLowerInvariant();
        return p is "normal" or "above_normal" or "high" ? p : "high";
    }

    /// <summary>Effektiver Fenster-Modus — leeres output_mode faellt auf das alte windowed-Flag zurueck.</summary>
    public string ResolveOutputMode()
    {
        var m = (OutputMode ?? "").Trim().ToLowerInvariant();
        if (m.Length == 0) return Windowed ? "windowed" : "borderless";
        // "exclusive" wurde entfernt. Alte Konfigurationen sicher auf den naechstliegenden
        // randlosen Vollbildmodus mit Maus-Sperre migrieren, statt ihn als ungueltig abzulehnen.
        if (m == "exclusive") return "fullscreen_block";
        if (m is "windowed" or "borderless" or "fullscreen_block") return m;
        return Windowed ? "windowed" : "borderless";
    }

    /// <summary>Effektiver Quellen-Modus: "window" oder (Default) "monitor".</summary>
    public string ResolveCaptureMode()
        => (CaptureMode ?? "").Trim().ToLowerInvariant() == "window" ? "window" : "monitor";

    // ── Schluessel-Whitelist (gegen Injection; LIVE wirkt sofort) ─────────
    public static readonly HashSet<string> LiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "tonemap_enabled", "operator", "source_peak_nits", "target_paperwhite",
        "exposure", "saturation", "contrast", "gamma", "content_offset_y", "vsync",
        "layout_mode", "crop_x", "crop_y", "crop_w", "crop_h", "show_cursor", "keep_awake",
        "max_fps", "adaptive_pacing", "nonblocking_present",
    };
    public static readonly HashSet<string> StructKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "output_bit_depth", "source_display", "target_display",
        "source_key", "source_label", "target_key", "target_label",
        "output_mode", "hide_taskbar_icon", "windowed",
        "render_scale", "priority_mode",
        "window_width", "window_height", "output_width", "output_height",
        "capture_mode", "window_exe", "window_title",
    };
    public static IEnumerable<string> AllKeys => LiveKeys.Concat(StructKeys);

    private static readonly JsonSerializerOptions ReadOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
    private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true };

    public static MirrorConfig Load(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<MirrorConfig>(json, ReadOpts) ?? new MirrorConfig();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[配置] 读取失败（{path}）：{ex.Message} — 将使用默认值/上次状态。");
            return new MirrorConfig();
        }
    }

    /// <summary>Ganzes Objekt schreiben (von der GUI genutzt).</summary>
    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, WriteOpts));

    /// <summary>
    /// Read-modify-write: nur whitelisted Schluessel aus <paramref name="patch"/> in die
    /// bestehende Datei mergen (unbekannte Felder bleiben erhalten). Spiegelt die Semantik
    /// von cockpit/services/mirror_control.set_config — daher bleibt der WinRM-Pfad kompatibel.
    /// Gibt das frische JSON-Objekt zurueck.
    /// </summary>
    public static JsonObject MergePatch(string path, JsonObject patch)
    {
        JsonObject current;
        try { current = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject(); }
        catch { current = new JsonObject(); }

        foreach (var kv in patch)
        {
            if (!LiveKeys.Contains(kv.Key) && !StructKeys.Contains(kv.Key)) continue;
            current[kv.Key] = kv.Value?.DeepClone();
        }
        File.WriteAllText(path, current.ToJsonString(WriteOpts));
        return current;
    }
}
