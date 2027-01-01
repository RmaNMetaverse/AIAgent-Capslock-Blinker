using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace AIAgentCapslockBlinker
{
    internal static class TrayExitTests
    {
        [STAThread]
        private static void Main()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            string home = Path.Combine(Path.GetTempPath(), "capslock-tray-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            try
            {
                using (var context = new IndicatorTray(Path.Combine(home, "sessions"), home,
                    Path.Combine(home, "AIAgent-CapslockBlinker.exe")))
                using (var timer = new Timer { Interval = 300 })
                {
                    var light = (ToolStripMenuItem)Field(context, "physicalLight");
                    if (!light.Checked) throw new Exception("Physical LED should start enabled.");
                    light.Checked = false;
                    timer.Tick += delegate {
                        timer.Stop();
                        var menu = (ContextMenuStrip)Field(context, "menu");
                        Find(menu, "Test tray icon (keyboard if enabled)").PerformClick();
                        if (!(bool)Field(context, "blinking") || !(bool)Field(context, "pulseOn"))
                            throw new Exception("The tray test did not start blinking.");
                        if (!Object.ReferenceEquals(((NotifyIcon)Field(context, "tray")).Icon, Field(context, "activeIcon")))
                            throw new Exception("The tray icon did not show the active pulse.");
                        Find(menu, "Exit").PerformClick();
                    };
                    timer.Start();
                    Application.Run(context);
                    context.Dispose();
                }
                Console.WriteLine("Tray test and Exit passed.");
            }
            finally { Directory.Delete(home, true); }
        }

        private static object Field(object value, string name)
        {
            return value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(value);
        }

        private static ToolStripMenuItem Find(ContextMenuStrip menu, string text)
        {
            foreach (ToolStripItem item in menu.Items)
                if (item.Text == text) return (ToolStripMenuItem)item;
            throw new Exception("Missing menu item: " + text);
        }
    }
}
