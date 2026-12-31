using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security;

namespace AIAgentCapslockBlinker
{
    internal sealed class AgentDiscovery
    {
        private readonly string home;
#if !PORTABLE
        private readonly string local;
        private readonly string roaming;
        private readonly string programFiles;
        private readonly string programFilesX86;

        internal AgentDiscovery(string home, string local, string roaming, string programFiles, string programFilesX86)
        {
            this.home = home;
            this.local = local;
            this.roaming = roaming;
            this.programFiles = programFiles;
            this.programFilesX86 = programFilesX86;
        }
#else
        internal AgentDiscovery(string home) { this.home = home; }
#endif

        internal HashSet<string> FindInstalled()
        {
            var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process process in Process.GetProcesses())
            {
                using (process)
                {
                    try { running.Add(process.ProcessName); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }

            var searchPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            searchPaths.UnionWith(SearchDirectories(Environment.GetEnvironmentVariable("PATH")));
#if !PORTABLE
            searchPaths.UnionWith(SearchDirectories(ReadPath(EnvironmentVariableTarget.User)));
            searchPaths.UnionWith(SearchDirectories(ReadPath(EnvironmentVariableTarget.Machine)));
#endif
            return FindInstalled(running, searchPaths);
        }

#if PORTABLE
        internal HashSet<string> FindInstalled(ISet<string> running, IEnumerable<string> searchPaths)
        {
            var paths = new HashSet<string>(searchPaths, StringComparer.Ordinal);
            paths.UnionWith(new[] {
                "/usr/local/bin", "/usr/bin", "/opt/homebrew/bin",
                Path.Combine(home, ".local", "bin"), Path.Combine(home, ".npm-global", "bin")
            });
            string grokHome = Environment.GetEnvironmentVariable("GROK_HOME");
            paths.Add(Path.Combine(String.IsNullOrWhiteSpace(grokHome) ? Path.Combine(home, ".grok") : grokHome, "bin"));
            paths.Add(Path.Combine(home, ".gemini", "antigravity-ide", "bin"));

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (running.Contains("claude") || HasCommand(paths, "claude") || HasMacApp("Claude"))
                found.Add("claude");
            if (running.Contains("agy") || running.Contains("antigravity") || running.Contains("antigravity-ide") ||
                HasCommand(paths, "agy") || HasCommand(paths, "antigravity") ||
                HasMacApp("Antigravity") || HasMacApp("Antigravity IDE") ||
                Directory.Exists(Path.Combine(home, ".gemini", "antigravity-ide")))
                found.Add("antigravity");
            if (running.Contains("grok") || HasCommand(paths, "grok")) found.Add("grok-cli");
            if (running.Contains("Grok Build") || running.Contains("GrokBuild") ||
                HasCommand(paths, "grok-build") || HasMacApp("Grok Build"))
                found.Add("grok-desktop");
            return found;
        }

        private bool HasMacApp(string name)
        {
            return OperatingSystem.IsMacOS() &&
                (Directory.Exists(Path.Combine("/Applications", name + ".app")) ||
                 Directory.Exists(Path.Combine(home, "Applications", name + ".app")));
        }

        private static bool HasCommand(IEnumerable<string> paths, string command)
        {
            foreach (string path in paths)
                if (File.Exists(Path.Combine(path, command))) return true;
            return false;
        }
#else
        internal HashSet<string> FindInstalled(ISet<string> running, IEnumerable<string> searchPaths)
        {
            var paths = new HashSet<string>(searchPaths, StringComparer.OrdinalIgnoreCase);
            paths.Add(Path.Combine(local, "Microsoft", "WinGet", "Links"));
            paths.Add(Path.Combine(local, "Microsoft", "WindowsApps"));
            paths.Add(Path.Combine(home, ".local", "bin"));
            paths.Add(Path.Combine(roaming, "npm"));

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (running.Contains("claude") || HasCommand(paths, "claude") ||
                File.Exists(Path.Combine(local, "Programs", "Claude", "Claude.exe")) ||
                Directory.Exists(Path.Combine(local, "Claude", "logs")) || HasClaudePackage())
                found.Add("claude");

            if (running.Contains("agy") || running.Contains("antigravity") || running.Contains("antigravity-ide") ||
                HasCommand(paths, "agy") || HasCommand(paths, "antigravity") ||
                File.Exists(Path.Combine(local, "agy", "bin", "agy.exe")) ||
                HasDesktop("Antigravity", "Antigravity.exe") || HasDesktop("Antigravity IDE", "Antigravity.exe") ||
                Directory.Exists(Path.Combine(home, ".gemini", "antigravity-ide")))
                found.Add("antigravity");

            string grokRoot = Environment.GetEnvironmentVariable("GROK_HOME");
            if (String.IsNullOrWhiteSpace(grokRoot)) grokRoot = Path.Combine(home, ".grok");
            if (running.Contains("grok") || HasCommand(paths, "grok") ||
                File.Exists(Path.Combine(grokRoot, "bin", "grok.exe")) ||
                File.Exists(Path.Combine(home, ".grok", "bin", "grok.exe")))
                found.Add("grok-cli");

            // Grok Build's Agents Window retained the Cursor executable and install folder on Windows.
            if (running.Contains("Cursor") || running.Contains("Grok Build") || running.Contains("GrokBuild") ||
                HasDesktop("cursor", "Cursor.exe") || HasDesktop("Grok Build", "Grok Build.exe"))
                found.Add("grok-desktop");
            return found;
        }

        private bool HasDesktop(string folder, string executable)
        {
            return File.Exists(Path.Combine(local, "Programs", folder, executable)) ||
                (!String.IsNullOrEmpty(programFiles) && File.Exists(Path.Combine(programFiles, folder, executable))) ||
                (!String.IsNullOrEmpty(programFilesX86) && File.Exists(Path.Combine(programFilesX86, folder, executable)));
        }

        private bool HasClaudePackage()
        {
            string packages = Path.Combine(local, "Packages");
            try
            {
                if (!Directory.Exists(packages)) return false;
                using (var matches = Directory.EnumerateDirectories(packages, "Claude_*").GetEnumerator())
                    return matches.MoveNext();
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static bool HasCommand(IEnumerable<string> paths, string command)
        {
            foreach (string path in paths)
            {
                if (File.Exists(Path.Combine(path, command + ".exe")) ||
                    File.Exists(Path.Combine(path, command + ".cmd"))) return true;
            }
            return false;
        }
#endif

        private static IEnumerable<string> SearchDirectories(string searchPath)
        {
            if (String.IsNullOrEmpty(searchPath)) yield break;
            foreach (string entry in searchPath.Split(Path.PathSeparator))
            {
                string path = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
                if (path.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathRooted(path)) yield return path;
            }
        }

        private static string ReadPath(EnvironmentVariableTarget target)
        {
            try { return Environment.GetEnvironmentVariable("PATH", target); }
            catch (SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
