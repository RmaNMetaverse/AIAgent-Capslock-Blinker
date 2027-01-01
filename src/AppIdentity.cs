using System.IO;
using System.Reflection;

[assembly: AssemblyTitle(AIAgentCapslockBlinker.AppIdentity.Name)]
[assembly: AssemblyProduct(AIAgentCapslockBlinker.AppIdentity.Name)]
[assembly: AssemblyDescription("Activity indicator for local AI agents with optional keyboard LED control")]
[assembly: AssemblyVersion("1.0.3.0")]

namespace AIAgentCapslockBlinker
{
    internal static class AppIdentity
    {
        internal const string Name = "AIAgent-CapslockBlinker";
        internal const string PreviousName = "CodexCapsLock";
        // Share the mutex with older releases so only one tray process controls Caps Lock.
        internal const string TrayMutex = @"Local\CodexCapsLock.Tray";

        internal static string CanonicalExecutable(string executable)
        {
            string renamed = Path.Combine(Path.GetDirectoryName(executable), Name + ".exe");
            return File.Exists(renamed) ? renamed : executable;
        }
    }
}
