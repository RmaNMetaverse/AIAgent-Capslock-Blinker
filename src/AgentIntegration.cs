using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
#if !PORTABLE
using System.Web.Script.Serialization;
#endif

namespace AIAgentCapslockBlinker
{
    internal sealed class AgentIntegration
    {
        private const string AntigravityGroup = "codex-caps-lock";
        private readonly string provider;
        private readonly string path;
        private readonly bool grouped;
        private readonly string[,] events;

        private AgentIntegration(string provider, string label, string path, bool grouped, string[,] events)
        {
            this.provider = provider;
            this.path = path;
            this.grouped = grouped;
            this.events = events;
            Label = label;
        }

        internal string Label { get; private set; }
        internal string Provider { get { return provider; } }

        internal static AgentIntegration[] ForUser(string home)
        {
            string claudeHome = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (String.IsNullOrWhiteSpace(claudeHome)) claudeHome = Path.Combine(home, ".claude");
            string grokHome = Environment.GetEnvironmentVariable("GROK_HOME");
            if (String.IsNullOrWhiteSpace(grokHome)) grokHome = Path.Combine(home, ".grok");
            return new[] {
                new AgentIntegration("claude", "Claude Code", Path.Combine(claudeHome, "settings.json"), true, new[,] {
                    { "UserPromptSubmit", "start" }, { "PostToolUse", "refresh" },
                    { "Stop", "finish" }, { "StopFailure", "finish" }, { "Interrupt", "finish" },
                    { "Notification", "finish-session" }, { "SessionEnd", "finish-session" }
                }),
                new AgentIntegration("antigravity", "Antigravity", Path.Combine(home, ".gemini", "config", "hooks.json"), false, new[,] {
                    { "PreInvocation", "start" }, { "Stop", "finish" }
                }),
                new AgentIntegration("grok-cli", "Grok Build CLI", Path.Combine(grokHome, "hooks", "codex-caps-lock.json"), true, new[,] {
                    { "UserPromptSubmit", "start" }, { "PostToolUse", "refresh" }, { "Stop", "finish" },
                    { "StopFailure", "finish" }, { "StopCancelled", "finish" },
                    { "Notification", "finish-session" }, { "SessionEnd", "finish-session" }
                }),
                new AgentIntegration("grok-desktop", "Grok Build desktop", Path.Combine(home, ".cursor", "hooks.json"), false, new[,] {
                    { "beforeSubmitPrompt", "start" }, { "afterAgentThought", "refresh" },
                    { "stop", "finish" }, { "sessionEnd", "finish-session" }
                })
            };
        }

        internal bool IsConnected(string executable)
        {
            var json = NewSerializer();
            Dictionary<string, object> root = ReadConfiguration(json, ReadExisting());
            return IsConnected(GetGroup(root, GroupName, false), executable);
        }

        internal bool ConnectIfPresent(string executable, bool installed)
        {
            var json = NewSerializer();
            Dictionary<string, object> root = ReadConfiguration(json, ReadExisting());
            Dictionary<string, object> hooks = GetGroup(root, GroupName, false);
            if (!installed && !HasOwnHooks(hooks)) return false;
            if (!IsConnected(hooks, executable)) Configure(executable, true);
            return true;
        }

        private bool HasOwnHooks(Dictionary<string, object> hooks)
        {
            if (hooks == null) return false;
            for (int index = 0; index < events.GetLength(0); index++)
                foreach (Dictionary<string, object> handler in GetHandlers(hooks, events[index, 0]))
                    if (OwnsHandler(handler)) return true;
            return false;
        }

        private bool IsConnected(Dictionary<string, object> hooks, string executable)
        {
            if (hooks == null) return false;
            for (int index = 0; index < events.GetLength(0); index++)
            {
                string name = events[index, 0];
                object expected = MakeHandler(executable, events[index, 1], name)["command"];
                bool found = false;
                foreach (Dictionary<string, object> handler in GetHandlers(hooks, name))
                {
                    if (OwnsHandler(handler) && Object.Equals(handler["command"], expected))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) return false;
            }
            return true;
        }

        private IEnumerable<Dictionary<string, object>> GetHandlers(Dictionary<string, object> hooks, string name)
        {
            foreach (object entry in GetEntries(hooks, name))
            {
                var item = entry as Dictionary<string, object>;
                if (item == null) continue;
                if (!grouped) yield return item;
                else
                {
                    foreach (object handler in GetEntries(item, "hooks"))
                    {
                        var configured = handler as Dictionary<string, object>;
                        if (configured != null) yield return configured;
                    }
                }
            }
        }

        internal void Configure(string executable, bool enable)
        {
            var json = NewSerializer();
            string original = ReadExisting();
            Dictionary<string, object> root = ReadConfiguration(json, original);
            Dictionary<string, object> hooks = GetGroup(root, GroupName, enable);
            if (hooks == null) return;

            if (enable && provider == "grok-desktop")
            {
                object version;
                if (root.TryGetValue("version", out version) && !Object.Equals(version, 1))
                    throw new InvalidOperationException("Grok's hooks file uses an unsupported version.");
                root["version"] = 1;
            }

            for (int index = 0; index < events.GetLength(0); index++)
            {
                string name = events[index, 0];
                var entries = GetEntries(hooks, name);
                entries.RemoveAll(RemoveOwnEntry);
                if (enable)
                {
                    var handler = MakeHandler(executable, events[index, 1], name);
                    if (grouped)
                    {
                        var group = new Dictionary<string, object> { { "hooks", new[] { handler } } };
                        if (name == "Notification") group["matcher"] = "idle_prompt";
                        entries.Add(group);
                    }
                    else entries.Add(handler);
                }
                if (entries.Count != 0) hooks[name] = entries;
                else hooks.Remove(name);
            }

            if (hooks.Count == 0) root.Remove(GroupName);
            string updated = json.Serialize(root);
            if (String.Equals(updated, json.Serialize(ReadConfiguration(json, original)), StringComparison.Ordinal)) return;
            WriteConfiguration(original, FormatJson(updated));
        }

        private string GroupName { get { return provider == "antigravity" ? AntigravityGroup : "hooks"; } }

        private Dictionary<string, object> MakeHandler(string executable, string action, string name)
        {
            string arguments = AgentActivity.HookArgument + " " + provider + " " + action;
            var handler = new Dictionary<string, object> { { "type", "command" } };
#if PORTABLE
            handler["command"] = "'" + executable.Replace("'", "'\\''") + "' " + arguments;
            if (provider == "claude")
            {
                handler["shell"] = "bash";
                if (action == "refresh") handler["async"] = true;
            }
#else
            if (provider == "claude")
            {
                handler["command"] = PowerShellCommand(executable, arguments);
                handler["shell"] = "powershell";
                if (action == "refresh") handler["async"] = true;
            }
            else if (provider == "antigravity") handler["command"] = CmdCommand(executable, arguments);
            else if (provider == "grok-cli")
            {
                string shell = Environment.GetEnvironmentVariable("GROK_SHELL") ?? String.Empty;
                if (shell.IndexOf("cmd", StringComparison.OrdinalIgnoreCase) >= 0)
                    handler["command"] = CmdCommand(executable, arguments);
                else if (shell.IndexOf("bash", StringComparison.OrdinalIgnoreCase) >= 0 || shell == "sh")
                    handler["command"] = "'" + executable.Replace('\\', '/').Replace("'", "'\\''") + "' " + arguments;
                else handler["command"] = PowerShellCommand(executable, arguments);
            }
            else handler["command"] = PowerShellCommand(executable, arguments);
#endif
            handler["timeout"] = name == "SessionEnd" && provider == "grok-cli" ? 2 : 5;
            return handler;
        }

        private static string CmdCommand(string executable, string arguments)
        {
            if (executable.IndexOfAny(new[] { '%', '!' }) >= 0)
                throw new InvalidOperationException("This agent needs an executable path without % or ! characters.");
            return "\"" + executable + "\" " + arguments;
        }

        private static string PowerShellCommand(string executable, string arguments)
        {
            return "& '" + executable.Replace("'", "''") + "' " + arguments;
        }

        private bool RemoveOwnEntry(object value)
        {
            var entry = value as Dictionary<string, object>;
            if (entry == null) return false;
            if (!grouped) return OwnsHandler(entry);
            var handlers = GetEntries(entry, "hooks");
            if (handlers.RemoveAll(handler => OwnsHandler(handler as Dictionary<string, object>)) == 0) return false;
            entry["hooks"] = handlers;
            return handlers.Count == 0;
        }

        private bool OwnsHandler(Dictionary<string, object> handler)
        {
            object command;
            return handler != null && handler.TryGetValue("command", out command) && command is string &&
                ((string)command).Contains(AgentActivity.HookArgument + " " + provider + " ");
        }

        private static List<object> GetEntries(Dictionary<string, object> parent, string key)
        {
            object value;
            var entries = new List<object>();
            if (!parent.TryGetValue(key, out value)) return entries;
            var list = value as IList;
            if (list == null) throw new InvalidOperationException("The hooks file contains an invalid list.");
            foreach (object entry in list) entries.Add(entry);
            return entries;
        }

        private static Dictionary<string, object> GetGroup(Dictionary<string, object> root, string key, bool create)
        {
            object value;
            if (root.TryGetValue(key, out value))
            {
                var group = value as Dictionary<string, object>;
                if (group == null) throw new InvalidOperationException("The hooks file contains an invalid group.");
                return group;
            }
            if (!create) return null;
            var newGroup = new Dictionary<string, object>();
            root[key] = newGroup;
            return newGroup;
        }

        private string ReadExisting()
        {
            try { return File.ReadAllText(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private static JavaScriptSerializer NewSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        }

        private static Dictionary<string, object> ReadConfiguration(JavaScriptSerializer json, string original)
        {
            if (original == null) return new Dictionary<string, object>();
            var result = json.DeserializeObject(original) as Dictionary<string, object>;
            if (result == null) throw new InvalidOperationException("The hooks file must be a JSON object.");
            return result;
        }

        private void WriteConfiguration(string original, string updated)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, updated, new UTF8Encoding(false));
                if (!String.Equals(original, ReadExisting(), StringComparison.Ordinal))
                    throw new IOException("The hooks file changed. Try again.");
                if (original == null) File.Move(temporary, path);
                else File.Replace(temporary, path, path + ".capslock-backup", true);
            }
            finally { File.Delete(temporary); }
        }

        private static string FormatJson(string json)
        {
            // The serializer produces compact, valid JSON. Keep existing settings readable when merging hooks.
            var formatted = new StringBuilder();
            bool quoted = false;
            bool escaped = false;
            int indent = 0;
            for (int index = 0; index < json.Length; index++)
            {
                char character = json[index];
                if (quoted)
                {
                    formatted.Append(character);
                    if (!escaped && character == '"') quoted = false;
                    escaped = !escaped && character == '\\';
                    continue;
                }
                if (character == '"') quoted = true;
                if ((character == '[' && json[index + 1] == ']') || (character == '{' && json[index + 1] == '}'))
                {
                    formatted.Append(character).Append(json[++index]);
                    continue;
                }
                if (character == '}' || character == ']') formatted.AppendLine().Append(' ', --indent * 2);
                formatted.Append(character);
                if (character == '{' || character == '[') formatted.AppendLine().Append(' ', ++indent * 2);
                else if (character == ',') formatted.AppendLine().Append(' ', indent * 2);
                else if (character == ':') formatted.Append(' ');
            }
            return formatted.AppendLine().ToString();
        }
    }
}
