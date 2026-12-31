using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace AIAgentCapslockBlinker
{
    internal static class PortableProgram
    {
        private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        internal static string StateDirectory => Path.Combine(
            OperatingSystem.IsMacOS() ? Path.Combine(Home, "Library", "Application Support") :
            AbsoluteSetting("XDG_STATE_HOME", Path.Combine(Home, ".local", "state")), AppIdentity.Name);

        private static string SettingsFile => Path.Combine(StateDirectory, "blink-cycle");
        private const int DefaultCycle = 1000;

        private static int Main(string[] args)
        {
            if (args is [AgentActivity.HookArgument, string provider, string action])
            {
                AgentActivity.RunHook(provider, action, Console.In, Console.Out, AgentActivity.DirectoryPath);
                return 0;
            }

            string executable = Environment.ProcessPath;
            string instanceId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(StateDirectory)));
            using var instance = new Mutex(false, "Capslock.Monitor." + instanceId);
            try
            {
                try
                {
                    if (!instance.WaitOne(0))
                    {
                        Console.WriteLine("""{"error":"CapsLock is already running. Quit it before removing hooks."}""");
                        return 1;
                    }
                }
                catch (AbandonedMutexException) { }
                try
                {
                    var integrations = AgentIntegration.ForUser(Home);
                    if (args is ["--remove-hooks"]) return RemoveHooks(integrations, executable);
                    if (args.Length != 0) return 2;
                    string sessions = Path.Combine(AbsoluteSetting("CODEX_HOME", Path.Combine(Home, ".codex")), "sessions");
                    using var monitor = new TurnMonitor(sessions, AgentActivity.DirectoryPath);
                    using var agents = new AutomaticAgents(integrations, new AgentDiscovery(Home), executable);
                    RunMonitor(monitor, agents, integrations);
                    return 0;
                }
                finally { instance.ReleaseMutex(); }
            }
            catch (IOException) { return 1; }
        }

        private static int RemoveHooks(AgentIntegration[] integrations, string executable)
        {
            int failures = 0;
            foreach (var integration in integrations)
            {
                try { integration.Configure(executable, false); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                    or ArgumentException or InvalidOperationException or System.Security.SecurityException)
                {
                    Console.Error.WriteLine(integration.Label + ": " + exception.Message);
                    failures++;
                }
            }
            return failures == 0 ? 0 : 1;
        }

        private static void RunMonitor(TurnMonitor monitor, AutomaticAgents agents, AgentIntegration[] integrations)
        {
            var commands = new BlockingCollection<string>();
            var reader = new Thread(() =>
            {
                try
                {
                    while (Console.ReadLine() is string line)
                    {
                        commands.Add(line);
                        if (line == "quit") return;
                    }
                }
                catch (IOException) { }
                finally { commands.CompleteAdding(); }
            }) { IsBackground = true };
            reader.Start();

            var clock = Stopwatch.StartNew();
            int cycle = ReadCycle();
            long testUntil = 0;
            long nextToggle = 0;
            bool paused = false;
            bool pulse = false;
            bool wasBlinking = false;
            string previous = null;
            while (!commands.IsCompleted)
            {
                if (commands.TryTake(out string command, 50))
                {
                    if (command == "quit")
                    {
                        reader.Join();
                        return;
                    }
                    if (command == "pause")
                    {
                        paused = !paused;
                        testUntil = 0;
                    }
                    else if (command == "test") testUntil = clock.ElapsedMilliseconds + Math.Max(5000, 2 * cycle);
                    else if (command.StartsWith("speed ", StringComparison.Ordinal) &&
                        int.TryParse(command.AsSpan(6), out int requested) && requested is >= 500 and <= 10000)
                    {
                        cycle = requested;
                        nextToggle = clock.ElapsedMilliseconds + cycle / 2;
                        WriteCycle(cycle);
                    }
                }

                long now = clock.ElapsedMilliseconds;
                int active = monitor.ActiveCount;
                bool testing = now < testUntil;
                bool blinking = testing || (!paused && active > 0);
                if (!blinking) pulse = false;
                else if (!wasBlinking || now >= nextToggle)
                {
                    pulse = !pulse;
                    nextToggle = now + cycle / 2;
                }
                wasBlinking = blinking;
                var states = agents.States;
                string snapshot = JsonSerializer.Serialize(new
                {
                    active, paused, testing, cycle, pulse,
                    ready = monitor.Ready, unavailable = monitor.Unavailable,
                    agents = integrations.Select((integration, index) => integration.Label + " · " + Label(states[index]))
                });
                if (snapshot != previous)
                {
                    Console.WriteLine(snapshot);
                    previous = snapshot;
                }
            }
        }

        private static string Label(ConnectionState state) => state switch
        {
            ConnectionState.Connected => "Configured",
            ConnectionState.SetupUnavailable => "Hook setup unavailable",
            ConnectionState.NotDetected => "Undetected",
            _ => "Checking"
        };

        private static string AbsoluteSetting(string name, string fallback)
        {
            string value = Environment.GetEnvironmentVariable(name);
            return !String.IsNullOrEmpty(value) && Path.IsPathFullyQualified(value) ? value : fallback;
        }

        private static int ReadCycle()
        {
            try
            {
                if (int.TryParse(File.ReadAllText(SettingsFile), out int value) && value is >= 500 and <= 10000)
                    return value;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return DefaultCycle;
        }

        private static void WriteCycle(int value)
        {
            try
            {
                Directory.CreateDirectory(StateDirectory);
                File.WriteAllText(SettingsFile, value.ToString());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
