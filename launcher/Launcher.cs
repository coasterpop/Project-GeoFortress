using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("Project Geo-Fortress")]
[assembly: AssemblyProduct("Project Geo-Fortress")]
[assembly: AssemblyVersion("0.1.1.0")]
[assembly: AssemblyFileVersion("0.1.1.0")]

internal static class Launcher
{
    [STAThread]
    private static int Main(string[] args)
    {
        string directory = AppDomain.CurrentDomain.BaseDirectory;
        string script = Path.Combine(directory, "launcher.ps1");
        if (!File.Exists(script)) { directory=Path.Combine(directory,"launcher"); script=Path.Combine(directory,"launcher.ps1"); }
        try
        {
            if (!File.Exists(script)) throw new FileNotFoundException("launcher.ps1 is missing. Keep the EXE in the launcher folder.");
            if (!File.Exists(Path.Combine(directory, "assets", "launcher-layout.png")))
                throw new FileNotFoundException("The launcher artwork is missing.");
            foreach(string asset in new[]{"project-sword.ico","letter-project.png","letter-fortress.png","letter-subtitle.png","letter-play.png","letter-settings.png","letter-exit.png"})
                if(!File.Exists(Path.Combine(directory,"assets",asset))) throw new FileNotFoundException("Launcher asset is missing: "+asset);
            if (args.Length == 1 && args[0] == "--check") return 0;
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = "-NoProfile -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\"",
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using (Process process = Process.Start(start))
            {
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("The launcher exited with code " + process.ExitCode + ". See generated/launcher for session logs.");
            }
            return 0;
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "Project Geo-Fortress", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
