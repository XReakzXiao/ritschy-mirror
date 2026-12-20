using System.Diagnostics;

namespace RitschyMirror;

/// <summary>
/// Kleiner, unsichtbarer Helfer fuer den vollstaendigen Software-Neustart. Er wartet, bis
/// die alte Instanz inklusive Single-Instance-Mutex wirklich beendet ist, und startet erst
/// dann dieselbe EXE neu. So kann der Neustart nicht am noch gehaltenen Mutex scheitern.
/// Laeuft vor dem Mutex-Check in Program.Main und erbt das bereits elevate Token.
/// </summary>
internal static class AppRestartHelper
{
    public static int Run(string[] args)
    {
        if (args.Length < 3 || !int.TryParse(args[1], out int parentPid)) return 2;
        string exe = args[2];
        try { using var parent = Process.GetProcessById(parentPid); parent.WaitForExit(15000); } catch { }
        try
        {
            // Nicht die (ggf. hohe) Prioritaet des alten Renderprozesses an den neuen Tray-Lauf vererben.
            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal; } catch { }
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
            };
            Process.Start(psi);
            return 0;
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory, "app_restart_error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] 重启新进程失败：{ex.Message}{Environment.NewLine}"); } catch { }
            return 3;
        }
    }
}
