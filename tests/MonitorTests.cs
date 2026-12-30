using System;
using System.IO;
using System.Threading;

namespace AIAgentCapslockBlinker
{
    internal static class MonitorTests
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--keyboard")
            {
                try { VerifyKeyboard(); }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error.Message);
                    Environment.ExitCode = 1;
                }
                return;
            }
            if (args.Length >= 2 && args[0] == "--live")
            {
                using (var monitor = new TurnMonitor(args[1], args.Length == 3 ? args[2] : null))
                {
                    WaitFor(delegate { return monitor.Ready; }, "initial scan");
                    Console.WriteLine("Live dashboard read {0} active turn(s)", monitor.ActiveCount);
                }
                return;
            }

            string root = Path.Combine(Path.GetTempPath(), AppIdentity.Name + "-" + Guid.NewGuid().ToString("N"));
            try
            {
                string logs = Path.Combine(root, "sessions");
                string day = Path.Combine(logs, @"2026\12\30");
                string desktop = Path.Combine(day, "rollout-desktop.jsonl");
                string cli = Path.Combine(day, "rollout-cli.jsonl");
                using (var monitor = new TurnMonitor(logs))
                {
                    WaitFor(delegate { return monitor.Ready; }, "initial scan without a sessions directory");
                    Directory.CreateDirectory(day);
                    Append(desktop, Lifecycle("task_started", "desktop-1"));
                    ExpectCount(monitor, 1);
                    Append(cli, Lifecycle("task_started", "cli-1"));
                    ExpectCount(monitor, 2);
                    Append(desktop, Lifecycle("task_complete", "a different turn"));
                    Append(cli, Lifecycle("turn_aborted", "cli-1"));
                    ExpectCount(monitor, 1);
                    Append(desktop, Lifecycle("task_complete", "desktop-1").TrimEnd('\n'));
                    Thread.Sleep(600);
                    if (monitor.ActiveCount != 1) throw new Exception("A partial record changed the active count.");
                    Append(desktop, "\n");
                    ExpectCount(monitor, 0);
                    Append(cli, Lifecycle("turn_started", "cli-2"));
                    ExpectCount(monitor, 1);
                    File.Delete(cli);
                    ExpectCount(monitor, 0);
                    Append(desktop, Lifecycle("task_started", "desktop-2"));
                    ExpectCount(monitor, 1);
                }
                using (var restarted = new TurnMonitor(logs))
                {
                    ExpectCount(restarted, 1);
                    Append(desktop, Lifecycle("task_complete", "desktop-2"));
                    ExpectCount(restarted, 0);
                }
                Console.WriteLine("Monitor tests passed.");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private static void VerifyKeyboard()
        {
            bool before = KeyboardLed.LogicalCapsLock;
            using (var light = new KeyboardLed())
            {
                for (int count = 0; count < 2; count++)
                {
                    if (!light.TrySet(count == 0)) throw new Exception("Windows did not accept the Caps Lock LED request.");
                    Thread.Sleep(100);
                    if (KeyboardLed.LogicalCapsLock != before) throw new Exception("The Caps Lock typing state changed during the test.");
                }
            }
            if (KeyboardLed.LogicalCapsLock != before) throw new Exception("The Caps Lock typing state changed during cleanup.");
            Console.WriteLine("Windows accepted direct LED on/off commands without a Caps Lock typing state change.");
        }

        private static void ExpectCount(TurnMonitor monitor, int expected)
        {
            WaitFor(delegate { return monitor.ActiveCount == expected; }, "active count " + expected);
        }

        private static void WaitFor(Func<bool> condition, string expected)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(18);
            while (!condition())
            {
                if (DateTime.UtcNow >= deadline) throw new Exception("Timed out waiting for " + expected + ".");
                Thread.Sleep(25);
            }
        }

        private static void Append(string file, string content) { File.AppendAllText(file, content); }

        private static string Lifecycle(string type, string id)
        {
            return "{\"type\":\"event_msg\",\"payload\":{\"type\":\"" + type + "\",\"turn_id\":\"" + id + "\"}}\n";
        }
    }
}
