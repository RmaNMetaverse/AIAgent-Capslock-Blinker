using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
#if !PORTABLE
using System.Web.Script.Serialization;
#endif

namespace AIAgentCapslockBlinker
{
    internal static class AgentActivity
    {
        internal const string HookArgument = "--agent-hook";
        private const string Pattern = "*.active";
        private const int MaxInput = 4 * 1024 * 1024;
        private static readonly TimeSpan Freshness = TimeSpan.FromMinutes(30);

        internal static string DirectoryPath
        {
            get
            {
#if PORTABLE
                return Path.Combine(PortableProgram.StateDirectory, "Activity");
#else
                string local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (String.IsNullOrWhiteSpace(local)) local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                // Legacy hook processes and the renamed tray can still share markers during the upgrade.
                return Path.Combine(local, AppIdentity.PreviousName, "Activity");
#endif
            }
        }

        internal static void RunHook(string provider, string action, TextReader input, TextWriter output, string directory)
        {
            string reply = provider == "grok-desktop" && action == "start" ? "{\"continue\":true}" : "{}";
            try
            {
                string data = ReadPayload(input);
                if (data != null) Record(provider, action, data, directory);
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            try { output.WriteLine(reply); }
            catch (IOException) { }
        }

        private static string ReadPayload(TextReader reader)
        {
            var input = new StringBuilder();
            var buffer = new char[4096];
            int count;
            while ((count = reader.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (input.Length + count > MaxInput) return null;
                input.Append(buffer, 0, count);
            }
            return input.ToString();
        }

        private static void Record(string provider, string action, string data, string directory)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = MaxInput };
            var payload = json.Deserialize<Dictionary<string, object>>(data.TrimStart('\uFEFF'));
            if (payload == null) return;

            string session;
            string turn = null;
            bool fromGrokCli = !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("GROK_HOOK_EVENT"));
            switch (provider)
            {
                case "claude":
                    if (fromGrokCli || payload.ContainsKey("cursor_version")) return;
                    session = GetString(payload, "session_id");
                    turn = GetString(payload, "prompt_id");
                    break;
                case "antigravity":
                    object idle;
                    if (action == "finish" && payload.TryGetValue("fullyIdle", out idle) && Object.Equals(idle, false))
                        return;
                    session = GetString(payload, "conversationId");
                    break;
                case "grok-cli":
                    if (GetString(payload, "subagentType") != null) return;
                    session = GetString(payload, "sessionId") ?? GetString(payload, "session_id");
                    turn = GetString(payload, "promptId") ?? GetString(payload, "prompt_id");
                    break;
                case "grok-desktop":
                    if (fromGrokCli) return;
                    session = GetString(payload, "conversation_id") ?? GetString(payload, "session_id");
                    turn = GetString(payload, "generation_id");
                    break;
                default:
                    return;
            }
            if (String.IsNullOrWhiteSpace(session)) return;

            string key = provider + "-" + Digest(session);
            string path = Path.Combine(directory, key + ".active");
            string turnToken = String.IsNullOrEmpty(turn) ? String.Empty : Digest(turn);
#if PORTABLE
            string mutexName = "Capslock.Activity." + Digest(path);
#else
            string mutexName = @"Local\CodexCapsLock.Activity." + key;
#endif
            using (var gate = new Mutex(false, mutexName))
            {
                try { if (!gate.WaitOne(250)) return; }
                catch (AbandonedMutexException) { }
                try { Apply(path, action, turnToken); }
                finally { gate.ReleaseMutex(); }
            }
        }

        private static void Apply(string path, string action, string turnToken)
        {
            if (action == "start")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, turnToken);
                return;
            }
            if (!File.Exists(path)) return;

            string current = File.ReadAllText(path);
            if (action != "finish-session" && turnToken.Length != 0 && current.Length != 0 && current != turnToken)
                return;
            if (action == "finish" || action == "finish-session") File.Delete(path);
            else if (action == "refresh") File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }

        internal static int Count(string directory, DateTime now)
        {
            if (!Directory.Exists(directory)) return 0;
            try
            {
                int count = 0;
                DateTime cutoff = now - Freshness;
                foreach (string path in Directory.EnumerateFiles(directory, Pattern))
                    if (File.GetLastWriteTimeUtc(path) >= cutoff) count++;
                return count;
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }

        private static string GetString(Dictionary<string, object> payload, string key)
        {
            object value;
            return payload.TryGetValue(key, out value) ? value as string : null;
        }

        private static string Digest(string value)
        {
            using (SHA256 hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }
    }
}
