using System.Threading;
using System.Windows.Forms;

namespace RitschyMirror;

internal static class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    // Named-Objekte für Single-Instance (Mutex) + „Einstellungen zeigen"-Signal an die laufende Instanz.
    // Eigener Namensraum der Offline-Edition, damit ein alter/abgestuerzter Prozess der
    // Upstream-Version den Start nicht blockiert und die beiden Editionen getrennt bleiben.
    internal const string ShowSettingsEvent = "RitschyMirrorZHCN.Offline.ShowSettings.Event";
    private const string MutexName = "RitschyMirrorZHCN.Offline.SingleInstance.Mutex";

    [STAThread]
    private static int Main(string[] args)
    {
        // Unsichtbarer, separates Watchdog-Prozess fuer das opt-in GPU-RealTime-Experiment.
        // Muss VOR dem Single-Instance-Mutex laufen, damit er als eigene Instanz starten darf.
        if (args.Length >= 2 && args[0] == "--gpu-realtime-watchdog")
            return GpuRealtimeWatchdog.Run(args);
        if (args.Length >= 3 && args[0] == "--restart-after-exit")
            return AppRestartHelper.Run(args);

        // Single-Instance: läuft schon eine Kopie, bitten wir sie nur, die Einstellungen
        // zu öffnen, und beenden uns. Verhindert doppelte Tray-Icons und Mirror-Sessions.
        using var mutex = new Mutex(initiallyOwned: false, MutexName, out _);
        bool ownsMutex = false;
        // WaitOne(0) unterscheidet zuverlaessig: neuer Mutex wird sofort uebernommen,
        // laufende Zweitinstanz -> false, verwaiste (abandoned) Instanz -> Exception + Uebernahme.
        try { ownsMutex = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { ownsMutex = true; }
        if (!ownsMutex)
        {
            try { EventWaitHandle.OpenExisting(ShowSettingsEvent).Set(); } catch { }
            return 0;
        }

        // Per-Monitor-V2 programmatisch (zuverlaessiger als Manifest bei .NET) —
        // sonst werden Vollbild-Koordinaten/Groessen vom Windows-Scaling verfaelscht.
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try { Application.Run(new TrayContext(Environment.GetCommandLineArgs())); }
        finally { try { mutex.ReleaseMutex(); } catch { } }
        return 0;
    }
}
