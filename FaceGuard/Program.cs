using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using Suite.Shared;

namespace FaceGuard
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // Watchdog mode: wait for FaceGuard to exit; if it exits while locked
            // (e.g. killed from Task Manager), lock Windows.
            if (args.Length >= 2 && args[0] == "--watchdog")
            {
                try
                {
                    using (var p = Process.GetProcessById(int.Parse(args[1]))) p.WaitForExit();
                }
                catch { }
                if (LockFlag.Get()) Win32.LockWindows();
                return 0;
            }

            using (var mutex = new Mutex(true, @"Local\FaceGuard.SingleInstance", out bool first))
            {
                if (!first)
                {
                    MessageBox.Show("FaceGuard is already running (see the system tray).", "FaceGuard",
                                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
#if NET
                Application.SetHighDpiMode(HighDpiMode.SystemAware);
#endif
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                Paths.EnsureDirs();
                LockFlag.Set(false);                       // clear a stale flag from a crash
                OverlayGuard.Release("FaceGuard");         // clear a stale overlay claim

                if (!Paths.ModelsPresent)
                    using (var d = new ModelDownloadForm()) d.ShowDialog();

                var settings = FgSettings.Load();
                Application.Run(new MainForm(settings.StartMinimized));
                return 0;
            }
        }
    }
}
