using System;
using System.Runtime.InteropServices;
using System.Text;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Mathematics;

namespace RitschyMirror;

public sealed class Renderer : IDisposable
{
	private struct ShaderParams
	{
		public float Exposure;

		public float SrcPeak;

		public float TargetPaperwhite;

		public float Saturation;

		public float Contrast;

		public float Gamma;

		public int OperatorId;

		public int TonemapEnabled;

		public int SrcIsLinear;

		public int OutputIsHdr;

		public float CropMinX;

		public float CropMinY;

		public float CropMaxX;

		public float CropMaxY;

		public float SrcScale;

		public float Pad0;
	}

	private readonly ID3D11Device _device;

	private readonly ID3D11DeviceContext _ctx;

	private readonly IDXGISwapChain1 _swapChain;

	private ID3D11RenderTargetView _rtv;

	private readonly ID3D11VertexShader _vs;

	private readonly ID3D11PixelShader _ps;

	private readonly ID3D11PixelShader _psCursor;

	private readonly ID3D11SamplerState _sampler;

	private readonly ID3D11Buffer _cbuffer;

	private readonly ID3D11BlendState _blend;

	public int Width { get; private set; }

	public int Height { get; private set; }

	public Renderer(IDXGIFactory2 factory, ID3D11Device device, ID3D11DeviceContext ctx, nint hwnd, int width, int height, int bitDepth)
	{
		_device = device;
		_ctx = ctx;
		Width = width;
		Height = height;
		try
		{
			Format format = ((bitDepth >= 10) ? Format.R10G10B10A2_UNorm : Format.B8G8R8A8_UNorm);
			SwapChainDescription1 desc = new SwapChainDescription1
			{
				Width = (uint)width,
				Height = (uint)height,
				Format = format,
				Stereo = false,
				SampleDescription = new SampleDescription(1u, 0u),
				BufferUsage = Usage.RenderTargetOutput,
				BufferCount = 2u,
				Scaling = Scaling.Stretch,
				SwapEffect = SwapEffect.FlipDiscard,
				AlphaMode = AlphaMode.Ignore,
				Flags = SwapChainFlags.None
			};
			_swapChain = factory.CreateSwapChainForHwnd(_device, hwnd, desc);
			factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter);
			CreateRtv();
			byte[] shaderBytecode = CompileShader("VSMain", "vs_5_0");
			byte[] shaderBytecode2 = CompileShader("PSMain", "ps_5_0");
			byte[] shaderBytecode3 = CompileShader("PSCursor", "ps_5_0");
			_vs = _device.CreateVertexShader(shaderBytecode);
			_ps = _device.CreatePixelShader(shaderBytecode2);
			_psCursor = _device.CreatePixelShader(shaderBytecode3);
			_blend = _device.CreateBlendState(new BlendDescription(Blend.SourceAlpha, Blend.InverseSourceAlpha));
			_sampler = _device.CreateSamplerState(new SamplerDescription
			{
				Filter = Filter.MinMagMipLinear,
				AddressU = TextureAddressMode.Clamp,
				AddressV = TextureAddressMode.Clamp,
				AddressW = TextureAddressMode.Clamp,
				ComparisonFunc = ComparisonFunction.Never,
				MinLOD = 0f,
				MaxLOD = float.MaxValue
			});
			_cbuffer = _device.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<ShaderParams>(), BindFlags.ConstantBuffer));
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	private static byte[] CompileShader(string entryPoint, string profile)
	{
		Blob blob;
		Blob errorBlob;
		Result result = Compiler.Compile(Encoding.UTF8.GetBytes("\nTexture2D    Src : register(t0);\nSamplerState Smp : register(s0);\n\ncbuffer Params : register(b0)\n{\n    float Exposure;          // Belichtung in Stops\n    float SrcPeak;           // Quell-Spitzenluminanz in WEISSPUNKT-Einheiten (1.0 = kein Headroom)\n    float TargetPaperwhite;  // SDR-Weisspunkt in nits (nur noch fuer den HDR-Ausgabe-Pfad)\n    float Saturation;\n    float Contrast;\n    float Gamma;\n    int   OperatorId;        // 0 bt2390, 1 reinhard, 2 hable, 3 aces\n    int   TonemapEnabled;    // 0/1\n    int   SrcIsLinear;       // 1 = Puffer ist bereits linear (FP16/scRGB), 0 = sRGB-kodiert\n    int   OutputIsHdr;       // 1 = HDR-Passthrough (kein Tonemap, scRGB raus)\n    float2 CropMin;          // Quell-Crop in UV (0..1), Default (0,0)\n    float2 CropMax;          // Quell-Crop in UV (0..1), Default (1,1)\n    float SrcScale;          // Puffer-Wert → Arbeitslicht (1.0 = Weisspunkt)\n    float _pad;\n};\n\nstruct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };\n\nVSOut VSMain(uint id : SV_VertexID)\n{\n    VSOut o;\n    float2 uv = float2((id << 1) & 2, id & 2); // (0,0) (2,0) (0,2)\n    o.uv  = uv;\n    o.pos = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);\n    return o;\n}\n\n// ── Farb-Helfer ───────────────────────────────────────────────────────────\nfloat3 SrgbToLinear(float3 c)\n{\n    return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4);\n}\nfloat3 LinearToSrgb(float3 c)\n{\n    c = saturate(c);\n    return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1.0 / 2.4) - 0.055;\n}\nfloat Luminance(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }\n\n// ── Tonemap-Operatoren (Eingabe linear, 1.0 = Weisspunkt) ──────────────────\nfloat3 TmReinhard(float3 x, float wp)\n{\n    // Extended Reinhard mit Weisspunkt\n    float3 num = x * (1.0 + x / (wp * wp));\n    return num / (1.0 + x);\n}\nfloat3 TmHable(float3 x)\n{\n    const float A=0.15,B=0.50,C=0.10,D=0.20,E=0.02,F=0.30;\n    return ((x*(A*x+C*B)+D*E)/(x*(A*x+B)+D*F))-E/F;\n}\nfloat3 Hable(float3 x, float wp)\n{\n    float3 w = TmHable(float3(wp,wp,wp));\n    return TmHable(x) / w;\n}\nfloat3 TmAces(float3 x)\n{\n    const float a=2.51,b=0.03,c=2.43,d=0.59,e=0.14;\n    return saturate((x*(a*x+b))/(x*(c*x+d)+e));\n}\n// Vereinfachtes BT.2390-artiges Roll-off auf der Luminanz\nfloat3 TmBt2390(float3 x, float wp)\n{\n    float L = max(Luminance(x), 1e-5);\n    float Lt = (L * (1.0 + L / (wp * wp))) / (1.0 + L); // weicher Knie-Verlauf\n    return x * (Lt / L);\n}\n\nfloat4 PSMain(VSOut i) : SV_Target\n{\n    // Quell-Crop: sichtbare UV (0..1 ueber den Viewport) auf das Crop-Rechteck der\n    // Quelle abbilden. Ohne Crop ist CropMin=(0,0)/CropMax=(1,1) → Identitaet.\n    float2 suv = CropMin + i.uv * (CropMax - CropMin);\n    float3 col = Src.Sample(Smp, suv).rgb;\n\n    // Eingangsfarbraum -> lineares Arbeitslicht (1.0 = Weisspunkt).\n    // WICHTIG: DXGI Desktop Duplication und WGC liefern mit R16G16B16A16_FLOAT IMMER\n    // lineares scRGB — auch wenn der Monitor im SDR-Modus laeuft (nachgemessen). Ein\n    // sRGB-Dekodieren waere dort ein ZWEITES Gamma und macht das Bild dramatisch zu\n    // dunkel. Dekodiert wird also nur ein wirklich sRGB-kodierter Puffer (8-bit-Quellen).\n    if (SrcIsLinear)\n        col = max(col, 0);\n    else\n        col = SrgbToLinear(saturate(col));\n    col *= SrcScale;   // scRGB: 80/Weisspunkt · SDR-Quelle: 1.0 (Weiss ist schon Weiss)\n\n    col *= exp2(Exposure);\n\n    // Tonemapping nur, wenn die Quelle ueberhaupt Headroom UEBER dem Weisspunkt hat.\n    // Eine SDR-Quelle (SrcPeak == 1) hat keinen — sie zu rollen wuerde ein bereits\n    // fertiges 1:1-Bild bloss abdunkeln. So merkt der Tonemapper selbst, ob HDR anliegt.\n    if (TonemapEnabled && !OutputIsHdr && SrcPeak > 1.0001)\n    {\n        float wp = SrcPeak;\n        if      (OperatorId == 1) col = TmReinhard(col, wp);\n        else if (OperatorId == 2) col = Hable(col, wp);\n        else if (OperatorId == 3) col = TmAces(col);\n        else                      col = TmBt2390(col, wp);\n    }\n\n    // Saettigung\n    float l = Luminance(col);\n    col = lerp(float3(l, l, l), col, Saturation);\n    // Kontrast um Mittelgrau\n    col = (col - 0.18) * Contrast + 0.18;\n    col = max(col, 0);\n    // Gamma-Trim\n    col = pow(max(col, 1e-6), 1.0 / max(Gamma, 1e-3));\n\n    if (OutputIsHdr)\n        return float4(col * TargetPaperwhite / 80.0, 1); // zurueck nach scRGB\n    return float4(LinearToSrgb(col), 1);\n}\n\n// Maus-Cursor: bereits dekodierte BGRA-Textur (display-referred) direkt mit Alpha ausgeben.\nfloat4 PSCursor(VSOut i) : SV_Target\n{\n    return Src.Sample(Smp, i.uv);\n}\n\n"), entryPoint, "tonemap.hlsl", profile, out blob, out errorBlob);
		try
		{
			if (result.Failure || (object)blob == null)
			{
				string value = (((object)errorBlob == null) ? "未知编译错误" : Encoding.UTF8.GetString(errorBlob.AsBytes()).Trim());
				throw new InvalidOperationException($"着色器 {entryPoint} ({profile}) 编译失败: {value}");
			}
			return blob.AsBytes();
		}
		finally
		{
			blob?.Dispose();
			errorBlob?.Dispose();
		}
	}

	private void CreateRtv()
	{
		using ID3D11Texture2D resource = _swapChain.GetBuffer<ID3D11Texture2D>(0u);
		_rtv = _device.CreateRenderTargetView(resource);
	}

	public void Render(ICaptureSource cap, MirrorConfig cfg)
	{
		int width = cap.Width;
		int height = cap.Height;
		(Viewport vp, float cMinX, float cMinY, float cMaxX, float cMaxY) tuple = ComputeLayout(width, height, cfg);
		Viewport item = tuple.vp;
		float item2 = tuple.cMinX;
		float item3 = tuple.cMinY;
		float item4 = tuple.cMaxX;
		float item5 = tuple.cMaxY;
		(float Scale, float Peak) tuple2 = ResolveSourceLight(cap.InputIsHdr, cfg);
		float item6 = tuple2.Scale;
		float item7 = tuple2.Peak;
		ShaderParams value = new ShaderParams
		{
			Exposure = cfg.Exposure,
			SrcPeak = item7,
			TargetPaperwhite = cfg.TargetPaperwhite,
			Saturation = cfg.Saturation,
			Contrast = cfg.Contrast,
			Gamma = cfg.Gamma,
			OperatorId = cfg.OperatorId,
			TonemapEnabled = (cfg.TonemapEnabled ? 1 : 0),
			SrcIsLinear = 1,
			OutputIsHdr = 0,
			CropMinX = item2,
			CropMinY = item3,
			CropMaxX = item4,
			CropMaxY = item5,
			SrcScale = item6
		};
		_ctx.UpdateSubresource(in value, _cbuffer);
		if (!(item.X <= 0.01f) || !(item.Y <= 0.01f) || !(item.X + item.Width >= (float)Width - 0.01f) || !(item.Y + item.Height >= (float)Height - 0.01f))
		{
			_ctx.ClearRenderTargetView(_rtv, new Color4(0f, 0f, 0f));
		}
		_ctx.OMSetRenderTargets(_rtv);
		_ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
		_ctx.VSSetShader(_vs);
		_ctx.PSSetSampler(0u, _sampler);
		_ctx.PSSetConstantBuffer(0u, _cbuffer);
		_ctx.OMSetBlendState(null);
		_ctx.RSSetViewport(item);
		_ctx.PSSetShader(_ps);
		_ctx.PSSetShaderResource(0u, cap.Srv);
		_ctx.Draw(3u, 0u);
		if (cfg.ShowCursor && cap.CursorVisible && cap.CursorSrv != null && cap.CursorW > 0)
		{
			float num = item4 - item2;
			float num2 = item5 - item3;
			float num3 = ((float)cap.CursorX / (float)width - item2) / num;
			float num4 = ((float)cap.CursorY / (float)height - item3) / num2;
			float num5 = (float)cap.CursorW / (float)width / num;
			float num6 = (float)cap.CursorH / (float)height / num2;
			if (num3 < 1f && num4 < 1f && num3 + num5 > 0f && num4 + num6 > 0f)
			{
				Viewport viewport = new Viewport(item.X + num3 * item.Width, item.Y + num4 * item.Height, num5 * item.Width, num6 * item.Height, 0f, 1f);
				_ctx.OMSetBlendState(_blend);
				_ctx.RSSetViewport(viewport);
				_ctx.PSSetShader(_psCursor);
				_ctx.PSSetShaderResource(0u, cap.CursorSrv);
				_ctx.Draw(3u, 0u);
				_ctx.OMSetBlendState(null);
			}
		}
	}

	private (Viewport vp, float cMinX, float cMinY, float cMaxX, float cMaxY) ComputeLayout(int srcW, int srcH, MirrorConfig cfg)
	{
		float num = Width;
		float num2 = Height;
		string text = (cfg.LayoutMode ?? "top_strip").Trim().ToLowerInvariant();
		float num3 = 0f;
		float num4 = 0f;
		float num5 = 1f;
		float num6 = 1f;
		float num7 = srcW;
		float num8 = srcH;
		if (text == "crop_region")
		{
			num3 = Math.Clamp(cfg.CropX, 0f, 1f);
			num4 = Math.Clamp(cfg.CropY, 0f, 1f);
			num5 = Math.Clamp(cfg.CropX + cfg.CropW, 0f, 1f);
			num6 = Math.Clamp(cfg.CropY + cfg.CropH, 0f, 1f);
			if (num5 <= num3)
			{
				num5 = Math.Min(1f, num3 + 0.01f);
			}
			if (num6 <= num4)
			{
				num6 = Math.Min(1f, num4 + 0.01f);
			}
			num7 = (float)srcW * (num5 - num3);
			num8 = (float)srcH * (num6 - num4);
		}
		if (num7 < 1f)
		{
			num7 = 1f;
		}
		if (num8 < 1f)
		{
			num8 = 1f;
		}
		Viewport item;
		if (!(text == "stretch"))
		{
			if (text == "top_strip")
			{
				float height = (float)Math.Round((double)num * (double)num8 / (double)num7);
				item = new Viewport(0f, cfg.ContentOffsetY, num, height, 0f, 1f);
			}
			else
			{
				double num9 = (double)num7 / (double)num8;
				double num10 = (double)num / (double)num2;
				float num11;
				float num12;
				if (num9 > num10)
				{
					num11 = num;
					num12 = (float)((double)num / num9);
				}
				else
				{
					num12 = num2;
					num11 = (float)((double)num2 * num9);
				}
				float x = (num - num11) / 2f;
				float y = (num2 - num12) / 2f + (float)cfg.ContentOffsetY;
				item = new Viewport(x, y, num11, num12, 0f, 1f);
			}
		}
		else
		{
			item = new Viewport(0f, cfg.ContentOffsetY, num, num2, 0f, 1f);
		}
		return (vp: item, cMinX: num3, cMinY: num4, cMaxX: num5, cMaxY: num6);
	}

	private static (float Scale, float Peak) ResolveSourceLight(bool srcIsHdr, MirrorConfig cfg)
	{
		if (!srcIsHdr)
		{
			return (Scale: 1f, Peak: 1f);
		}
		float num = Math.Max(cfg.TargetPaperwhite, 1f);
		return (Scale: 80f / num, Peak: Math.Max(cfg.SourcePeakNits / num, 1f));
	}

	public bool Present(bool vsync, bool nonBlocking)
	{
		if (!nonBlocking)
		{
			_swapChain.Present(vsync ? 1u : 0u, PresentFlags.None);
			return true;
		}
		Result result = _swapChain.Present(vsync ? 1u : 0u, PresentFlags.DoNotWait);
		if (result.Success)
		{
			return true;
		}
		if (result == Vortice.DXGI.ResultCode.WasStillDrawing)
		{
			return false;
		}
		result.CheckError();
		return true;
	}

	public void Dispose()
	{
		_rtv?.Dispose();
		_cbuffer?.Dispose();
		_blend?.Dispose();
		_sampler?.Dispose();
		_psCursor?.Dispose();
		_ps?.Dispose();
		_vs?.Dispose();
		_swapChain?.Dispose();
	}
}
