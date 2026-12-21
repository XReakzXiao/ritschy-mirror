using System;
using System.Runtime.InteropServices;
using Vortice.DXGI;
using Vortice.Direct3D11;
using WinRT;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace RitschyMirror;

public sealed class WindowCapture : ICaptureSource, IDisposable
{
	[ComImport]
	[System.Runtime.InteropServices.Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IGraphicsCaptureItemInterop
	{
		nint CreateForWindow([In] nint window, [In] ref Guid iid);

		nint CreateForMonitor([In] nint monitor, [In] ref Guid iid);
	}

	[ComImport]
	[System.Runtime.InteropServices.Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IDirect3DDxgiInterfaceAccess
	{
		nint GetInterface([In] ref Guid iid);
	}

	private readonly ID3D11Device _device;

	private readonly IDirect3DDevice _d3dDevice;

	private readonly GraphicsCaptureItem _item;

	private Direct3D11CaptureFramePool? _framePool;

	private GraphicsCaptureSession? _session;

	private ID3D11Texture2D? _copyTex;

	private ID3D11ShaderResourceView? _srv;

	private int _poolW;

	private int _poolH;

	private volatile bool _sourceLost;

	private bool _showCursor;

	private static readonly Guid GraphicsCaptureItemIid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");

	private static readonly Guid ID3D11Texture2DIid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

	public int Width { get; private set; }

	public int Height { get; private set; }

	public bool InputIsHdr { get; }

	public ID3D11ShaderResourceView? Srv => _srv;

	public bool PollsWithoutWaiting => true;

	public bool CursorVisible => false;

	public int CursorX => 0;

	public int CursorY => 0;

	public int CursorW => 0;

	public int CursorH => 0;

	public ID3D11ShaderResourceView? CursorSrv => null;

	public WindowCapture(ID3D11Device device, nint hwnd, bool inputIsHdr, bool showCursor)
	{
		_device = device;
		InputIsHdr = inputIsHdr;
		_showCursor = showCursor;
		try
		{
			_d3dDevice = CreateDirect3DDevice(device);
			_item = CreateItemForWindow(hwnd);
			_item.Closed += delegate
			{
				_sourceLost = true;
			};
			StartSession();
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	private void StartSession()
	{
		SizeInt32 size = _item.Size;
		_poolW = ((size.Width <= 0) ? 1 : size.Width);
		_poolH = ((size.Height <= 0) ? 1 : size.Height);
		if (Width == 0)
		{
			Width = _poolW;
			Height = _poolH;
		}
		_framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(_d3dDevice, DirectXPixelFormat.R16G16B16A16Float, 2, new SizeInt32
		{
			Width = _poolW,
			Height = _poolH
		});
		_session = _framePool.CreateCaptureSession(_item);
		_session.IsCursorCaptureEnabled = _showCursor;
		TryDisableBorder(_session);
		_session.StartCapture();
	}

	private void StopSession()
	{
		try
		{
			_session?.Dispose();
		}
		catch
		{
		}
		try
		{
			_framePool?.Dispose();
		}
		catch
		{
		}
		_session = null;
		_framePool = null;
	}

	private static void TryDisableBorder(GraphicsCaptureSession session)
	{
		try
		{
			if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
			{
				session.IsBorderRequired = false;
			}
		}
		catch
		{
		}
	}

	public bool TryAcquire(ID3D11DeviceContext ctx, int timeoutMs = 16)
	{
		if (_sourceLost)
		{
			throw new InvalidOperationException("采集窗口已关闭");
		}
		Direct3D11CaptureFramePool framePool = _framePool;
		if ((object)framePool == null)
		{
			return false;
		}
		using Direct3D11CaptureFrame direct3D11CaptureFrame = framePool.TryGetNextFrame();
		if ((object)direct3D11CaptureFrame == null)
		{
			return false;
		}
		using IDirect3DSurface surface = direct3D11CaptureFrame.Surface;
		using ID3D11Texture2D iD3D11Texture2D = GetTextureFromSurface(surface);
		Texture2DDescription description = iD3D11Texture2D.Description;
		EnsureTarget(description);
		ctx.CopyResource(_copyTex, iD3D11Texture2D);
		Width = (int)description.Width;
		Height = (int)description.Height;
		SizeInt32 contentSize = direct3D11CaptureFrame.ContentSize;
		if (contentSize.Width > 0 && contentSize.Height > 0 && (contentSize.Width != _poolW || contentSize.Height != _poolH))
		{
			_poolW = contentSize.Width;
			_poolH = contentSize.Height;
			try
			{
				framePool.Recreate(_d3dDevice, DirectXPixelFormat.R16G16B16A16Float, 2, contentSize);
			}
			catch
			{
			}
		}
		return true;
	}

	public bool Recover()
	{
		if (_sourceLost)
		{
			return false;
		}
		try
		{
			StopSession();
			StartSession();
			return true;
		}
		catch
		{
			StopSession();
			return false;
		}
	}

	public void RefreshSourceState()
	{
	}

	public void ApplyLiveConfig(MirrorConfig cfg)
	{
		if (cfg.ShowCursor == _showCursor)
		{
			return;
		}
		_showCursor = cfg.ShowCursor;
		try
		{
			if (_session != null)
			{
				_session.IsCursorCaptureEnabled = _showCursor;
			}
		}
		catch
		{
		}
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
		}
	}

	public void Dispose()
	{
		StopSession();
		_srv?.Dispose();
		_copyTex?.Dispose();
		_srv = null;
		_copyTex = null;
		try
		{
			_d3dDevice?.Dispose();
		}
		catch
		{
		}
	}

	private static GraphicsCaptureItem CreateItemForWindow(nint hwnd)
	{
		IGraphicsCaptureItemInterop graphicsCaptureItemInterop = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem").AsInterface<IGraphicsCaptureItemInterop>();
		Guid iid = GraphicsCaptureItemIid;
		nint num = graphicsCaptureItemInterop.CreateForWindow(hwnd, ref iid);
		GraphicsCaptureItem result = GraphicsCaptureItem.FromAbi(num);
		Marshal.Release(num);
		return result;
	}

	[DllImport("d3d11.dll", SetLastError = true)]
	private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

	private static IDirect3DDevice CreateDirect3DDevice(ID3D11Device d3dDevice)
	{
		using IDXGIDevice iDXGIDevice = d3dDevice.QueryInterface<IDXGIDevice>();
		nint graphicsDevice;
		int num = CreateDirect3D11DeviceFromDXGIDevice(iDXGIDevice.NativePointer, out graphicsDevice);
		if (num != 0)
		{
			Marshal.ThrowExceptionForHR(num);
		}
		IDirect3DDevice result = MarshalInterface<IDirect3DDevice>.FromAbi(graphicsDevice);
		Marshal.Release(graphicsDevice);
		return result;
	}

	private static ID3D11Texture2D GetTextureFromSurface(IDirect3DSurface surface)
	{
		IDirect3DDxgiInterfaceAccess direct3DDxgiInterfaceAccess = surface.As<IDirect3DDxgiInterfaceAccess>();
		Guid iid = ID3D11Texture2DIid;
		return new ID3D11Texture2D(direct3DDxgiInterfaceAccess.GetInterface(ref iid));
	}
}
