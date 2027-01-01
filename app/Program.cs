using System;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace BoonOverlay
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 0 || !args[0].StartsWith("--check")) L.Initialize();
            if (args.Length > 0) return Check.Run(args);

            bool restart;
            using (new Mutex(true, "BoonOverlay.Single" + Watcher.TestProcess, out bool first))
            {
                if (!first) { Forms.MessageBox.Show(L.Get("app.running"), L.Get("app.name")); return 0; }
                try { restart = RunOverlay(); }
                catch (Exception e) { Forms.MessageBox.Show(e.Message, L.Get("app.name")); return 1; }
            }
            // Release the window and the single-instance lock before restarting after a language change.
            if (restart) System.Diagnostics.Process.Start(System.Reflection.Assembly.GetExecutingAssembly().Location);
            return 0;
        }

        static bool RunOverlay()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var watcher = new Watcher();
            var window = new OverlayWindow();
            window.Show();
            var controller = new OverlayController(watcher, window);
            using (var tray = new Tray(app, window, controller, watcher.Log))
            {
                controller.Start(tray.ShowError);
                // Process timer ticks, hotkeys, and tray events until the application shuts down.
                app.Run();
                return tray.Restart;
            }
        }
    }
}
