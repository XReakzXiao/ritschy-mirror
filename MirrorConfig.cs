using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace RitschyMirror;

public sealed class MirrorConfig
{
	public static readonly HashSet<string> LiveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"tonemap_enabled", "operator", "source_peak_nits", "target_paperwhite", "exposure", "saturation", "contrast", "gamma", "content_offset_y", "vsync",
		"layout_mode", "crop_x", "crop_y", "crop_w", "crop_h", "show_cursor", "keep_awake", "max_fps", "adaptive_pacing", "nonblocking_present"
	};

	public static readonly HashSet<string> StructKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"output_bit_depth", "source_display", "target_display", "source_key", "source_label", "target_key", "target_label", "output_mode", "hide_taskbar_icon", "windowed",
		"render_scale", "priority_mode", "window_width", "window_height", "output_width", "output_height", "capture_mode", "window_exe", "window_title"
	};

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

	[JsonPropertyName("tonemap_enabled")]
	public bool TonemapEnabled { get; set; } = true;

	[JsonPropertyName("operator")]
	public string Operator { get; set; } = "bt2390";

	[JsonPropertyName("source_peak_nits")]
	public float SourcePeakNits { get; set; } = 1000f;

	[JsonPropertyName("target_paperwhite")]
	public float TargetPaperwhite { get; set; } = 200f;

	[JsonPropertyName("exposure")]
	public float Exposure { get; set; }

	[JsonPropertyName("saturation")]
	public float Saturation { get; set; } = 1f;

	[JsonPropertyName("contrast")]
	public float Contrast { get; set; } = 1f;

	[JsonPropertyName("gamma")]
	public float Gamma { get; set; } = 1f;

	[JsonPropertyName("content_offset_y")]
	public int ContentOffsetY { get; set; }

	[JsonPropertyName("layout_mode")]
	public string LayoutMode { get; set; } = "top_strip";

	[JsonPropertyName("crop_x")]
	public float CropX { get; set; }

	[JsonPropertyName("crop_y")]
	public float CropY { get; set; }

	[JsonPropertyName("crop_w")]
	public float CropW { get; set; } = 1f;

	[JsonPropertyName("crop_h")]
	public float CropH { get; set; } = 1f;

	[JsonPropertyName("show_cursor")]
	public bool ShowCursor { get; set; }

	[JsonPropertyName("vsync")]
	public bool Vsync { get; set; } = true;

	[JsonPropertyName("keep_awake")]
	public bool KeepAwake { get; set; } = true;

	[JsonPropertyName("render_scale")]
	public int RenderScale { get; set; } = 75;

	[JsonPropertyName("max_fps")]
	public int MaxFps { get; set; } = 60;

	[JsonPropertyName("adaptive_pacing")]
	public bool AdaptivePacing { get; set; } = true;

	[JsonPropertyName("nonblocking_present")]
	public bool NonBlockingPresent { get; set; } = true;

	[JsonPropertyName("gpu_realtime_experiment")]
	public bool GpuRealtimeExperiment { get; set; } = true;

	[JsonPropertyName("priority_mode")]
	public string PriorityMode { get; set; } = "high";

	[JsonPropertyName("capture_mode")]
	public string CaptureMode { get; set; } = "monitor";

	[JsonPropertyName("window_exe")]
	public string WindowExe { get; set; } = "";

	[JsonPropertyName("window_title")]
	public string WindowTitle { get; set; } = "";

	[JsonPropertyName("output_bit_depth")]
	public int OutputBitDepth { get; set; } = 10;

	[JsonPropertyName("source_display")]
	public int SourceDisplay { get; set; }

	[JsonPropertyName("target_display")]
	public int TargetDisplay { get; set; }

	[JsonPropertyName("source_key")]
	public string SourceKey { get; set; } = "";

	[JsonPropertyName("source_label")]
	public string SourceLabel { get; set; } = "";

	[JsonPropertyName("target_key")]
	public string TargetKey { get; set; } = "";

	[JsonPropertyName("target_label")]
	public string TargetLabel { get; set; } = "";

	[JsonPropertyName("output_mode")]
	public string OutputMode { get; set; } = "";

	[JsonPropertyName("hide_taskbar_icon")]
	public bool HideTaskbarIcon { get; set; } = true;

	[JsonPropertyName("windowed")]
	public bool Windowed { get; set; } = true;

	[JsonPropertyName("window_width")]
	public int WindowWidth { get; set; } = 1280;

	[JsonPropertyName("window_height")]
	public int WindowHeight { get; set; } = 720;

	[JsonPropertyName("output_width")]
	public int OutputWidth { get; set; }

	[JsonPropertyName("output_height")]
	public int OutputHeight { get; set; }

	public int OperatorId => Operator?.ToLowerInvariant() switch
	{
		"reinhard" => 1, 
		"hable" => 2, 
		"aces" => 3, 
		_ => 0, 
	};

	public static IEnumerable<string> AllKeys => LiveKeys.Concat(StructKeys);

	public int ResolveRenderScale()
	{
		return Math.Clamp(RenderScale, 25, 100);
	}

	public int ResolveMaxFps()
	{
		if (MaxFps > 0)
		{
			return Math.Clamp(MaxFps, 15, 240);
		}
		return 0;
	}

	public string ResolvePriorityMode()
	{
		string text = (PriorityMode ?? "").Trim().ToLowerInvariant();
		bool flag;
		switch (text)
		{
		case "normal":
		case "above_normal":
		case "high":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag)
		{
			return "high";
		}
		return text;
	}

	public string ResolveOutputMode()
	{
		string text = (OutputMode ?? "").Trim().ToLowerInvariant();
		if (text.Length == 0)
		{
			if (!Windowed)
			{
				return "borderless";
			}
			return "windowed";
		}
		bool flag;
		switch (text)
		{
		case "exclusive":
			return "fullscreen_block";
		case "windowed":
		case "borderless":
		case "fullscreen_block":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			return text;
		}
		if (!Windowed)
		{
			return "borderless";
		}
		return "windowed";
	}

	public string ResolveCaptureMode()
	{
		if (!((CaptureMode ?? "").Trim().ToLowerInvariant() == "window"))
		{
			return "monitor";
		}
		return "window";
	}

	public static MirrorConfig Load(string path)
	{
		try
		{
			return JsonSerializer.Deserialize<MirrorConfig>(File.ReadAllText(path), ReadOpts) ?? new MirrorConfig();
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine($"[配置] 读取失败（{path}）：{ex.Message} — 将使用默认值/上次状态。");
			return new MirrorConfig();
		}
	}

	public void Save(string path)
	{
		File.WriteAllText(path, JsonSerializer.Serialize(this, WriteOpts));
	}

	public static JsonObject MergePatch(string path, JsonObject patch)
	{
		JsonObject jsonObject;
		try
		{
			jsonObject = (JsonNode.Parse(File.ReadAllText(path)) as JsonObject) ?? new JsonObject();
		}
		catch
		{
			jsonObject = new JsonObject();
		}
		foreach (KeyValuePair<string, JsonNode> item in patch)
		{
			if (LiveKeys.Contains(item.Key) || StructKeys.Contains(item.Key))
			{
				jsonObject[item.Key] = item.Value?.DeepClone();
			}
		}
		File.WriteAllText(path, jsonObject.ToJsonString(WriteOpts));
		return jsonObject;
	}
}
