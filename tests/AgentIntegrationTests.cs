using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace AIAgentCapslockBlinker
{
    internal static class AgentIntegrationTests
    {
        private static void Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--detect")
            {
                var machine = new AgentDiscovery(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
                Console.WriteLine("Detected clients: {0}", String.Join(", ", machine.FindInstalled()));
                return;
            }
            string root = args[0];
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", Path.Combine(root, ".claude"));
            Environment.SetEnvironmentVariable("GROK_HOME", Path.Combine(root, ".grok"));
            var integrations = AgentIntegration.ForUser(root);
            string executable = Path.GetFullPath(args[1]);
            string settings = Path.Combine(root, ".claude", "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            string existing = "{\"theme\":\"dark\",\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"unrelated-command\"}]}]}}";
            File.WriteAllText(settings, existing);

            string local = Path.Combine(root, "local");
            var discovery = new AgentDiscovery(root, local, Path.Combine(root, "roaming"), String.Empty, String.Empty);
            var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Require(discovery.FindInstalled(empty, empty).Count == 0, "false positive agent detection");
            foreach (ConnectionState state in AutomaticAgents.Connect(integrations, empty, executable))
                Require(state == ConnectionState.NotDetected, "unexpected hook setup for absent agent");
            Require(File.ReadAllText(settings) == existing, "absent Claude settings were changed");
            Require(!Directory.Exists(Path.Combine(root, ".cursor")), "settings were created for absent Grok desktop");

            CreateBinary(Path.Combine(local, "Microsoft", "WinGet", "Links", "claude.exe"));
            CreateBinary(Path.Combine(local, "agy", "bin", "agy.exe"));
            CreateBinary(Path.Combine(root, ".grok", "bin", "grok.exe"));
            CreateBinary(Path.Combine(local, "Programs", "cursor", "Cursor.exe"));
            var detected = discovery.FindInstalled(empty, empty);
            Require(detected.Count == integrations.Length, "an installed agent was missed");

            string antigravitySettings = Path.Combine(root, ".gemini", "config", "hooks.json");
            Directory.CreateDirectory(Path.GetDirectoryName(antigravitySettings));
            File.WriteAllText(antigravitySettings, "invalid fixture json");
            ConnectionState[] initial = AutomaticAgents.Connect(integrations, detected, executable);
            Require(initial[0] == ConnectionState.Connected && initial[1] == ConnectionState.SetupUnavailable &&
                initial[2] == ConnectionState.Connected && initial[3] == ConnectionState.Connected,
                "invalid configuration blocked other installed agents");
            Require(File.ReadAllText(antigravitySettings) == "invalid fixture json", "invalid configuration was overwritten");
            File.Delete(antigravitySettings);
            foreach (ConnectionState state in AutomaticAgents.Connect(integrations, detected, executable))
                Require(state == ConnectionState.Connected, "a detected agent was not connected");
            Require(File.ReadAllText(settings + ".capslock-backup") == existing, "missing original settings backup");
            foreach (AgentIntegration integration in integrations)
                Require(integration.IsConnected(executable), "missing hook for " + integration.Label);

            string merged = File.ReadAllText(settings);
            Require(merged.Contains("unrelated-command") && merged.Contains("\"theme\": \"dark\""), "settings lost on merge");
            Require(merged.Split(new[] { "\"UserPromptSubmit\"" }, StringSplitOptions.None).Length == 2, "duplicate hook on reinstall");

            foreach (AgentIntegration integration in integrations)
            {
                integration.Configure(executable, false);
                Require(!integration.IsConnected(executable), "hook still installed for " + integration.Label);
            }
            string legacyExe = Path.Combine(Path.GetDirectoryName(executable), AppIdentity.PreviousName + ".exe");
            integrations[0].Configure(legacyExe, true);
            Require(!integrations[0].IsConnected(executable), "legacy hook fixture already pointed at the new executable");
            ConnectionState[] migrated = AutomaticAgents.Connect(integrations, empty, executable);
            Require(migrated[0] == ConnectionState.Connected && integrations[0].IsConnected(executable),
                "preinstalled legacy hook was not migrated");
            using (var service = new AutomaticAgents(integrations, discovery, executable))
            {
                DateTime deadline = DateTime.UtcNow.AddSeconds(4);
                while (Array.IndexOf(service.States, ConnectionState.Checking) >= 0 && DateTime.UtcNow < deadline)
                    Thread.Sleep(25);
                foreach (ConnectionState state in service.States)
                    Require(state == ConnectionState.Connected, "startup service did not configure each discovered agent");
            }
            Require(File.ReadAllText(settings).Contains("unrelated-command"), "user hook lost when disconnecting");
            Console.WriteLine("Automatic installation, hook migration, and configuration preservation passed.");
        }

        private static void CreateBinary(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "fixture");
        }

        private static void Require(bool condition, string error)
        {
            if (!condition) throw new Exception(error);
        }
    }
}
