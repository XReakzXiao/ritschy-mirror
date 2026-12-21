using System;
using Vortice.Direct3D11;

namespace RitschyMirror;

public interface ICaptureSource : IDisposable
{
	int Width { get; }

	int Height { get; }

	bool InputIsHdr { get; }

	ID3D11ShaderResourceView? Srv { get; }

	bool PollsWithoutWaiting { get; }

	bool CursorVisible { get; }

	int CursorX { get; }

	int CursorY { get; }

	int CursorW { get; }

	int CursorH { get; }

	ID3D11ShaderResourceView? CursorSrv { get; }

	void RefreshSourceState();

	bool TryAcquire(ID3D11DeviceContext ctx, int timeoutMs = 16);

	bool Recover();

	void ApplyLiveConfig(MirrorConfig cfg);
}
