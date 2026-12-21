using System;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.DXGI;
using Vortice.Direct3D11;

namespace RitschyMirror;

public sealed class DuplicationCapture : ICaptureSource, IDisposable
{
	private readonly ID3D11Device _device;

	private readonly IDXGIOutput6 _output;

	private IDXGIOutputDuplication? _dup;

	private ID3D11Texture2D? _copyTex;

	private ID3D11ShaderResourceView? _srv;

	private ID3D11Texture2D? _cursorTex;

	private ID3D11ShaderResourceView? _cursorSrv;

	private byte[]? _shapeBuf;

	public int Width { get; private set; }

	public int Height { get; private set; }

	public bool InputIsHdr { get; private set; }

	public ID3D11ShaderResourceView? Srv => _srv;

	public bool PollsWithoutWaiting => false;

	public bool CursorVisible { get; private set; }

	public int CursorX { get; private set; }

	public int CursorY { get; private set; }

	public int CursorW { get; private set; }

	public int CursorH { get; private set; }

	public ID3D11ShaderResourceView? CursorSrv => _cursorSrv;

	public DuplicationCapture(ID3D11Device device, IDXGIOutput6 output)
	{
		_device = device;
		_output = output;
		OutputDescription1 description = output.Description1;
		Width = description.DesktopCoordinates.Right - description.DesktopCoordinates.Left;
		Height = description.DesktopCoordinates.Bottom - description.DesktopCoordinates.Top;
		InputIsHdr = ReadHdrState();
		_dup = output.DuplicateOutput1(_device, 1u, new Format[1] { Format.R16G16B16A16_Float });
	}

	private bool ReadHdrState()
	{
		try
		{
			ColorSpaceType colorSpace = _output.Description1.ColorSpace;
			return colorSpace == ColorSpaceType.RgbFullG10NoneP709 || colorSpace == ColorSpaceType.RgbFullG2084NoneP2020;
		}
		catch
		{
			return InputIsHdr;
		}
	}

	public void RefreshSourceState()
	{
		InputIsHdr = ReadHdrState();
	}

	public bool TryAcquire(ID3D11DeviceContext ctx, int timeoutMs = 16)
	{
		IDXGIOutputDuplication dup = _dup;
		if ((object)dup == null)
		{
			return false;
		}
		OutduplFrameInfo frameInfo;
		IDXGIResource desktopResource;
		Result result = dup.AcquireNextFrame((uint)timeoutMs, out frameInfo, out desktopResource);
		if (result == Vortice.DXGI.ResultCode.WaitTimeout)
		{
			return false;
		}
		result.CheckError();
		try
		{
			using ID3D11Texture2D iD3D11Texture2D = desktopResource.QueryInterface<ID3D11Texture2D>();
			EnsureTarget(iD3D11Texture2D.Description);
			ctx.CopyResource(_copyTex, iD3D11Texture2D);
			UpdateCursor(frameInfo);
		}
		finally
		{
			desktopResource?.Dispose();
			dup.ReleaseFrame();
		}
		return true;
	}

	private void EnsureTarget(Texture2DDescription src)
	{
		if (!(_copyTex != null) || _copyTex.Description.Width != src.Width || _copyTex.Description.Height != src.Height)
		{
			_srv?.Dispose();
			_copyTex?.Dispose();
			Texture2DDescription description = src;
			description.BindFlags = BindFlags.ShaderResource;
			description.Usage = ResourceUsage.Default;
			description.CPUAccessFlags = CpuAccessFlags.None;
			description.MiscFlags = ResourceOptionFlags.None;
			_copyTex = _device.CreateTexture2D(in description);
			_srv = _device.CreateShaderResourceView(_copyTex);
			Width = (int)src.Width;
			Height = (int)src.Height;
		}
	}

	private void UpdateCursor(OutduplFrameInfo fi)
	{
		IDXGIOutputDuplication dup = _dup;
		if ((object)dup == null)
		{
			return;
		}
		try
		{
			if (fi.LastMouseUpdateTime != 0L)
			{
				CursorVisible = fi.PointerPosition.Visible;
				CursorX = fi.PointerPosition.Position.X;
				CursorY = fi.PointerPosition.Position.Y;
			}
			if (fi.PointerShapeBufferSize == 0)
			{
				return;
			}
			int pointerShapeBufferSize = (int)fi.PointerShapeBufferSize;
			if (_shapeBuf == null || _shapeBuf.Length < pointerShapeBufferSize)
			{
				_shapeBuf = new byte[pointerShapeBufferSize];
			}
			GCHandle gCHandle = GCHandle.Alloc(_shapeBuf, GCHandleType.Pinned);
			try
			{
				dup.GetFramePointerShape((uint)pointerShapeBufferSize, gCHandle.AddrOfPinnedObject(), out var _, out var pointerShapeInfo);
				BuildCursorTexture(_shapeBuf, pointerShapeInfo);
			}
			finally
			{
				gCHandle.Free();
			}
		}
		catch
		{
		}
	}

	private void BuildCursorTexture(byte[] buf, OutduplPointerShapeInfo info)
	{
		int type = (int)info.Type;
		int width = (int)info.Width;
		int num = ((type == 1) ? ((int)info.Height / 2) : ((int)info.Height));
		int pitch = (int)info.Pitch;
		if (width <= 0 || num <= 0)
		{
			return;
		}
		byte[] array = new byte[width * num * 4];
		if (type == 2 || type == 4)
		{
			for (int i = 0; i < num; i++)
			{
				for (int j = 0; j < width; j++)
				{
					int num2 = i * pitch + j * 4;
					int num3 = (i * width + j) * 4;
					array[num3] = buf[num2];
					array[num3 + 1] = buf[num2 + 1];
					array[num3 + 2] = buf[num2 + 2];
					array[num3 + 3] = ((type == 2) ? buf[num2 + 3] : byte.MaxValue);
				}
			}
		}
		else
		{
			int num4 = num * pitch;
			for (int k = 0; k < num; k++)
			{
				for (int l = 0; l < width; l++)
				{
					int num5 = l / 8;
					int num6 = 7 - l % 8;
					int num7 = (buf[k * pitch + num5] >> num6) & 1;
					int num8 = (buf[num4 + k * pitch + num5] >> num6) & 1;
					int num9 = (k * width + l) * 4;
					if (num7 == 0 && num8 == 0)
					{
						array[num9 + 3] = byte.MaxValue;
					}
					else if (num7 == 0 && num8 == 1)
					{
						int num10 = num9 + 1;
						int num11 = num9 + 2;
						byte b;
						array[num9 + 3] = (b = byte.MaxValue);
						array[num9] = (array[num10] = (array[num11] = b));
					}
					else if (num7 == 1 && num8 == 0)
					{
						array[num9 + 3] = 0;
					}
					else
					{
						array[num9 + 3] = byte.MaxValue;
					}
				}
			}
		}
		_cursorSrv?.Dispose();
		_cursorTex?.Dispose();
		Texture2DDescription description = new Texture2DDescription
		{
			Width = (uint)width,
			Height = (uint)num,
			MipLevels = 1u,
			ArraySize = 1u,
			Format = Format.B8G8R8A8_UNorm,
			SampleDescription = new SampleDescription(1u, 0u),
			Usage = ResourceUsage.Default,
			BindFlags = BindFlags.ShaderResource,
			CPUAccessFlags = CpuAccessFlags.None,
			MiscFlags = ResourceOptionFlags.None
		};
		GCHandle gCHandle = GCHandle.Alloc(array, GCHandleType.Pinned);
		try
		{
			SubresourceData subresourceData = new SubresourceData(gCHandle.AddrOfPinnedObject(), (uint)(width * 4));
			_cursorTex = _device.CreateTexture2D(in description, new SubresourceData[1] { subresourceData });
			_cursorSrv = _device.CreateShaderResourceView(_cursorTex);
			CursorW = width;
			CursorH = num;
		}
		finally
		{
			gCHandle.Free();
		}
	}

	public bool Recover()
	{
		try
		{
			_dup?.Dispose();
		}
		catch
		{
		}
		_dup = null;
		try
		{
			_dup = _output.DuplicateOutput1(_device, 1u, new Format[1] { Format.R16G16B16A16_Float });
			RefreshSourceState();
			return true;
		}
		catch
		{
			_dup = null;
			return false;
		}
	}

	public void ApplyLiveConfig(MirrorConfig cfg)
	{
	}

	public void Dispose()
	{
		_cursorSrv?.Dispose();
		_cursorTex?.Dispose();
		_srv?.Dispose();
		_copyTex?.Dispose();
		_dup?.Dispose();
	}
}
