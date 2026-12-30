using Microsoft.Win32;

namespace AIAgentCapslockBlinker
{
    internal static class StartupEntry
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        internal static bool IsEnabled()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && (key.GetValue(AppIdentity.Name) != null || key.GetValue(AppIdentity.PreviousName) != null);
        }

        internal static void Migrate(string executable)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (key == null || key.GetValue(AppIdentity.PreviousName) == null) return;
                if (key.GetValue(AppIdentity.Name) == null) key.SetValue(AppIdentity.Name, Quote(executable));
                key.DeleteValue(AppIdentity.PreviousName, false);
            }
        }

        internal static void SetEnabled(string executable, bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) key.SetValue(AppIdentity.Name, Quote(executable));
                else key.DeleteValue(AppIdentity.Name, false);
                key.DeleteValue(AppIdentity.PreviousName, false);
            }
        }

        private static string Quote(string executable) { return "\"" + executable + "\""; }
    }
}
