using System;
using System.Drawing;
using System.IO;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace BoonOverlay
{
    internal sealed class Tray : IDisposable
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly Forms.NotifyIcon icon;
        readonly IntPtr handle;
        readonly System.Windows.Threading.DispatcherTimer language =
            new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        internal bool Restart { get; private set; }

        internal Tray(System.Windows.Application app, OverlayWindow window, OverlayController controller, Action<string> log)
        {
            icon = new Forms.NotifyIcon { Icon = MakeIcon(), Visible = true, Text = L.Get("app.tooltip") };
            var toggle = new Forms.ToolStripMenuItem(L.Get("app.show")) { Checked = true };
            var startup = new Forms.ToolStripMenuItem(L.Get("app.startup")) { Checked = StartsWithWindows() };
            void Relaunch() { language.Stop(); Restart = true; app.Shutdown(); }
            language.Tick += (s, e) => { if (L.Changed()) Relaunch(); };
            language.Start();
            void Toggle() => toggle.Checked = controller.ToggleAdvice();
            toggle.Click += (s, e) => Toggle();
            startup.Click += (s, e) => { startup.Checked = !startup.Checked; SetStartup(startup.Checked); };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add(toggle);
            menu.Items.Add(L.Get("app.showPlan"), null, (s, e) => controller.TogglePlan());
            var languages = new Forms.ToolStripMenuItem("Language / 언어");
            foreach (var option in new[] { "auto", L.Korean, L.English })
            {
                string label = option == "auto" ? L.Get("app.auto") : option == L.Korean ? "한국어" : "English";
                var item = new Forms.ToolStripMenuItem(label) { Checked = option == L.Preference };
                item.Click += (s, e) =>
                {
                    try { L.SavePreference(option); }
                    catch (Exception ex) { Forms.MessageBox.Show(ex.Message); return; }
                    Relaunch();
                };
                languages.DropDownItems.Add(item);
            }
            menu.Items.Add(languages);
            menu.Items.Add(startup);
            menu.Items.Add(L.Get("app.log"), null, (s, e) => { if (File.Exists(Watcher.LogFile)) System.Diagnostics.Process.Start(Watcher.LogFile); });
            menu.Items.Add(L.Get("app.quit"), null, (s, e) => app.Shutdown());
            icon.ContextMenuStrip = menu;
            icon.ShowBalloonTip(4000, L.Get("app.enabled"), L.Get("app.welcome"), Forms.ToolTipIcon.None);

            handle = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(handle).AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg != 0x0312) return IntPtr.Zero;
                if (w.ToInt32() == 1) Toggle();
                else controller.TogglePlan();
                handled = true;
                return IntPtr.Zero;
            });
            if (!Native.RegisterHotKey(handle, 1, 0x4000, 0x77)) { log(L.Get("app.busy8")); toggle.Text = L.Get("app.showShort"); }
            else log(L.Get("log.started"));

            if (!Native.RegisterHotKey(handle, 2, 0x4000, 0x78)) log(L.Get("app.busy9"));
        }

        internal void ShowError(string message) => icon.Text = Cut(L.Get("app.prefix") + message);

        public void Dispose()
        {
            language.Stop();
            Native.UnregisterHotKey(handle, 1);
            Native.UnregisterHotKey(handle, 2);
            icon.Visible = false;
            icon.Dispose();
        }

        static string Cut(string s) => s.Length > 63 ? s.Substring(0, 63) : s;
        static string Exe => "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"";
        static bool StartsWithWindows() { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue("BoonOverlay") as string == Exe; }
        static void SetStartup(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (on) k.SetValue("BoonOverlay", Exe); else k.DeleteValue("BoonOverlay", false);
        }

        static Icon MakeIcon()
        {
            using (var b = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.FillEllipse(Brushes.Black, 1, 1, 30, 30);
                    using (var gold = new SolidBrush(Color.FromArgb(255, 214, 49)))
                        g.FillPolygon(gold, new[] { new PointF(16, 5), new PointF(26, 16), new PointF(16, 27), new PointF(6, 16) });
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }
    }
}
