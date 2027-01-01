using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace AIAgentCapslockBlinker
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length != 0 && args[0] == AgentActivity.HookArgument)
            {
                if (args.Length == 3) AgentActivity.RunHook(args[1], args[2], Console.In, Console.Out, AgentActivity.DirectoryPath);
                return;
            }

            string executable = AppIdentity.CanonicalExecutable(Application.ExecutablePath);
            bool firstInstance;
            using (var instance = new Mutex(true, AppIdentity.TrayMutex, out firstInstance))
            {
                if (!firstInstance) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (args.Length == 1 && args[0] == "--remove-hooks")
                {
                    RemoveHooks(home, executable);
                }
                else
                {
                    string codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
                    if (String.IsNullOrWhiteSpace(codexHome)) codexHome = Path.Combine(home, ".codex");
                    using (var tray = new IndicatorTray(Path.Combine(codexHome, "sessions"), home, executable))
                        Application.Run(tray);
                }
                instance.ReleaseMutex();
            }
        }

        private static void RemoveHooks(string home, string executable)
        {
            bool removed = true;
            foreach (AgentIntegration integration in AgentIntegration.ForUser(home))
            {
                try { integration.Configure(executable, false); }
                catch (ArgumentException) { removed = false; }
                catch (InvalidOperationException) { removed = false; }
                catch (System.Security.SecurityException) { removed = false; }
                catch (UnauthorizedAccessException) { removed = false; }
                catch (IOException) { removed = false; }
            }
            MessageBox.Show(removed ? "Agent hooks removed." : "Some agent settings could not be updated.", AppIdentity.Name,
                MessageBoxButtons.OK, removed ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
    }

    internal sealed class IndicatorTray : ApplicationContext
    {
        private readonly TurnMonitor monitor;
        private readonly AutomaticAgents automaticAgents;
        private readonly KeyboardLed keyboardLed = new KeyboardLed();
        private readonly AgentIntegration[] integrations;
        private readonly string executable;
        private readonly Timer timer;
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem status;
        private readonly ToolStripMenuItem pause;
        private readonly ToolStripMenuItem physicalLight;
        private readonly ToolStripMenuItem startup;
        private readonly Icon idleIcon = LoadIcon("TrayIdle.ico");
        private readonly Icon activeIcon = LoadIcon("TrayActive.ico");
        private readonly Icon warningIcon = LoadIcon("TrayWarning.ico");
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private bool blinking;
        private bool pulseOn;
        private bool lightUnavailable;
        private bool exitRequested;
        private int blinkCycle = BlinkSpeed.Read();
        private long testUntil;
        private long nextToggle;
        private long nextKeyboardProbe;

        internal IndicatorTray(string sessions, string home, string executable)
        {
            this.executable = executable;
            monitor = new TurnMonitor(sessions, AgentActivity.DirectoryPath);
            integrations = AgentIntegration.ForUser(home);
            var discovery = new AgentDiscovery(home, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            automaticAgents = new AutomaticAgents(integrations, discovery, executable);
            menu = new ContextMenuStrip();
            status = new ToolStripMenuItem("Starting monitor...") { Enabled = false };
            pause = new ToolStripMenuItem("Pause blinking") { CheckOnClick = true };
            physicalLight = new ToolStripMenuItem("Use physical Caps Lock light (this session)")
                { CheckOnClick = true, Checked = true };
            startup = new ToolStripMenuItem("Start with Windows");
            MigrateStartup();
            pause.CheckedChanged += delegate { if (pause.Checked) testUntil = 0; Tick(); };
            physicalLight.CheckedChanged += delegate {
                if (!physicalLight.Checked) keyboardLed.Restore();
                lightUnavailable = false;
                nextToggle = clock.ElapsedMilliseconds;
                nextKeyboardProbe = 0;
                Tick();
            };
            startup.Click += ToggleStartup;
            menu.Opening += delegate { UpdateStartupItem(); };
            menu.Items.AddRange(new ToolStripItem[] {
                status, new ToolStripSeparator(), pause, physicalLight, BuildSpeedMenu(), BuildAgentsMenu(),
                new ToolStripMenuItem("Test tray icon (keyboard if enabled)", null, delegate {
                    testUntil = clock.ElapsedMilliseconds + Math.Max(5000, 2 * blinkCycle);
                    Tick();
                }), startup, new ToolStripSeparator(),
                new ToolStripMenuItem("Exit", null, delegate {
                    exitRequested = true;
                    Tick();
                })
            });
            tray = new NotifyIcon { Icon = idleIcon, Text = AppIdentity.Name, ContextMenuStrip = menu, Visible = true };
            timer = new Timer { Interval = 50 };
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        private void Tick()
        {
            long now = clock.ElapsedMilliseconds;
            bool testing = now < testUntil;
            int active = monitor.ActiveCount;
            bool shouldBlink = !exitRequested && (testing || (!pause.Checked && active > 0));
            if (shouldBlink != blinking)
            {
                blinking = shouldBlink;
                pulseOn = false;
                lightUnavailable = false;
                nextToggle = now;
                nextKeyboardProbe = now;
                if (!blinking) keyboardLed.Restore();
            }

            if (blinking && now >= nextToggle)
            {
                pulseOn = !pulseOn;
                if (physicalLight.Checked && now >= nextKeyboardProbe)
                {
                    lightUnavailable = !keyboardLed.TrySet(pulseOn);
                    if (lightUnavailable) nextKeyboardProbe = now + 2000;
                }
                nextToggle = now + blinkCycle / 2;
            }
            if (exitRequested)
            {
                ExitThread();
                return;
            }

            string message;
            if (lightUnavailable) message = "Physical Caps Lock LED unavailable";
            else if (testing) message = physicalLight.Checked ? "Testing keyboard light and tray icon" : "Testing activity indicator";
            else if (pause.Checked) message = "Blinking paused";
            else if (active > 0) message = active == 1 ? "1 active AI turn" : active + " active AI turns";
            else if (monitor.Unavailable) message = "Codex history unavailable";
            else if (!monitor.Ready) message = "Starting monitor...";
            else message = "No active turns";
            if (status.Text != message)
            {
                status.Text = message;
                tray.Text = AppIdentity.Name + " · " + message;
            }
            Icon icon = lightUnavailable || monitor.Unavailable && !blinking ? warningIcon : pulseOn ? activeIcon : idleIcon;
            if (tray.Icon != icon) tray.Icon = icon;
        }

        private ToolStripMenuItem BuildSpeedMenu()
        {
            var menuItem = new ToolStripMenuItem("Blink speed");
            var fast = new ToolStripMenuItem("Fast (0.5 s)", null, delegate { SetSpeed(500); });
            var normal = new ToolStripMenuItem("Normal (1 s)", null, delegate { SetSpeed(1000); });
            var slow = new ToolStripMenuItem("Slow (2 s)", null, delegate { SetSpeed(2000); });
            var custom = new ToolStripMenuItem("Custom…", null, delegate {
                int? selection = BlinkSpeed.Choose(blinkCycle);
                if (selection.HasValue) SetSpeed(selection.Value);
            });
            menuItem.DropDownItems.AddRange(new ToolStripItem[] { fast, normal, slow, new ToolStripSeparator(), custom });
            menuItem.DropDownOpening += delegate {
                fast.Checked = blinkCycle == 500;
                normal.Checked = blinkCycle == 1000;
                slow.Checked = blinkCycle == 2000;
                custom.Checked = !(fast.Checked || normal.Checked || slow.Checked);
                custom.Text = custom.Checked ? String.Format("Custom ({0:0.0} s)…", blinkCycle / 1000M) : "Custom…";
            };
            return menuItem;
        }

        private void SetSpeed(int value)
        {
            blinkCycle = value;
            nextToggle = clock.ElapsedMilliseconds + blinkCycle / 2;
            if (!BlinkSpeed.Save(value))
                tray.ShowBalloonTip(3500, "Blink speed changed", "Windows could only apply this speed for the current session.", ToolTipIcon.Warning);
        }

        private ToolStripMenuItem BuildAgentsMenu()
        {
            var menuItem = new ToolStripMenuItem("Agent connections");
            menuItem.DropDownItems.Add(new ToolStripMenuItem("Codex — automatic") { Enabled = false });
            menuItem.DropDownItems.Add(new ToolStripSeparator());
            var items = new ToolStripMenuItem[integrations.Length];
            for (int index = 0; index < integrations.Length; index++)
            {
                items[index] = new ToolStripMenuItem(integrations[index].Label) { Enabled = false };
                menuItem.DropDownItems.Add(items[index]);
            }
            menuItem.DropDownOpening += delegate {
                ConnectionState[] states = automaticAgents.States;
                for (int index = 0; index < integrations.Length; index++)
                    items[index].Text = integrations[index].Label + " — " + ConnectionLabel(states[index]);
            };
            return menuItem;
        }

        private static string ConnectionLabel(ConnectionState state)
        {
            switch (state)
            {
                case ConnectionState.Connected: return "Configured";
                case ConnectionState.SetupUnavailable: return "Hook setup unavailable";
                case ConnectionState.NotDetected: return "Undetected";
                default: return "Checking";
            }
        }

        private void MigrateStartup()
        {
            try { StartupEntry.Migrate(executable); }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        private static Icon LoadIcon(string name)
        {
            using (Stream stream = typeof(IndicatorTray).Assembly.GetManifestResourceStream(name))
                return new Icon(stream, SystemInformation.SmallIconSize);
        }

        private void UpdateStartupItem()
        {
            try { startup.Checked = StartupEntry.IsEnabled(); }
            catch (System.Security.SecurityException) { startup.Enabled = false; }
            catch (UnauthorizedAccessException) { startup.Enabled = false; }
        }

        private void ToggleStartup(object sender, EventArgs args)
        {
            try
            {
                StartupEntry.SetEnabled(executable, !startup.Checked);
                UpdateStartupItem();
            }
            catch (System.Security.SecurityException) { ReportStartupError(); }
            catch (UnauthorizedAccessException) { ReportStartupError(); }
            catch (IOException) { ReportStartupError(); }
        }

        private void ReportStartupError()
        {
            tray.ShowBalloonTip(3000, AppIdentity.Name, "Windows denied the startup setting change.", ToolTipIcon.Warning);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                keyboardLed.Dispose();
                tray.Dispose();
                idleIcon.Dispose();
                activeIcon.Dispose();
                warningIcon.Dispose();
                menu.Dispose();
                automaticAgents.Dispose();
                monitor.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
