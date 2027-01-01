using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AIAgentCapslockBlinker
{
    internal sealed class KeyboardLed : IDisposable
    {
        private static readonly Guid KeyboardInterface = new Guid("884b96c3-56ef-11d1-bc8c-00a0c91405dd");
        private const uint QueryIndicators = 0x000B0040;
        private const uint SetIndicators = 0x000B0008;
        private const ushort CapsIndicator = 0x0004;
        private const int CapsVirtualKey = 0x14;
        private const uint ShareReadWriteDelete = 7;
        private const uint OpenExisting = 3;
        private const uint BufferTooSmall = 0x1A;
        private static readonly int IndicatorSize = Marshal.SizeOf(typeof(Indicators));
        private SafeFileHandle keyboard;
        private bool originalLogicalState;
        private bool originalLedState;

        internal bool TrySet(bool on)
        {
            if (keyboard == null) return OpenAndSet(on);
            if (WriteCapsIndicator(keyboard, on)) return true;
            Restore();
            return false;
        }

        private bool OpenAndSet(bool on)
        {
            foreach (string path in PresentKeyboards())
            {
                SafeFileHandle candidate = CreateFile(path, 0, ShareReadWriteDelete, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (!candidate.IsInvalid)
                {
                    Indicators before;
                    if (TryRead(candidate, out before))
                    {
                        bool logical = LogicalCapsLock;
                        if (TryWrite(candidate, WithCapsIndicator(before, on)))
                        {
                            keyboard = candidate;
                            originalLogicalState = logical;
                            originalLedState = (before.Flags & CapsIndicator) != 0;
                            return true;
                        }
                    }
                }
                candidate.Dispose();
            }
            return false;
        }

        internal void Restore()
        {
            if (keyboard == null) return;
            try
            {
                bool logical = LogicalCapsLock;
                WriteCapsIndicator(keyboard, logical != originalLogicalState ? logical : originalLedState);
            }
            finally
            {
                keyboard.Dispose();
                keyboard = null;
            }
        }

        private static bool WriteCapsIndicator(SafeFileHandle device, bool on)
        {
            Indicators current;
            if (!TryRead(device, out current)) return false;
            Indicators desired = WithCapsIndicator(current, on);
            return current.Flags == desired.Flags || TryWrite(device, desired);
        }

        private static Indicators WithCapsIndicator(Indicators indicators, bool on)
        {
            indicators.Flags = (ushort)((indicators.Flags & ~CapsIndicator) | (on ? CapsIndicator : 0));
            return indicators;
        }

        private static bool TryRead(SafeFileHandle device, out Indicators indicators)
        {
            int returned;
            return QueryDevice(device, QueryIndicators, IntPtr.Zero, 0, out indicators, IndicatorSize,
                out returned, IntPtr.Zero) && returned >= IndicatorSize;
        }

        private static bool TryWrite(SafeFileHandle device, Indicators indicators)
        {
            int returned;
            return SetDevice(device, SetIndicators, ref indicators, IndicatorSize, IntPtr.Zero, 0,
                out returned, IntPtr.Zero);
        }

        internal static bool LogicalCapsLock { get { return (GetKeyState(CapsVirtualKey) & 1) != 0; } }

        private static IEnumerable<string> PresentKeyboards()
        {
            Guid interfaceId = KeyboardInterface;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int length;
                if (GetInterfaceListSize(out length, ref interfaceId, null, 0) != 0 || length < 2) return new string[0];
                var buffer = new char[length];
                uint result = GetInterfaceList(ref interfaceId, null, buffer, length, 0);
                if (result == BufferTooSmall) continue;
                if (result != 0) return new string[0];

                var builtIn = new List<string>();
                var others = new List<string>();
                foreach (string path in new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (path.StartsWith(@"\\?\ACPI#", StringComparison.OrdinalIgnoreCase)) builtIn.Add(path);
                    else if (path.IndexOf("ConvertedDevice", StringComparison.OrdinalIgnoreCase) < 0) others.Add(path);
                }
                // Prefer the laptop's internal keyboard when Windows lists an ACPI keyboard interface.
                builtIn.AddRange(others);
                return builtIn;
            }
            return new string[0];
        }

        public void Dispose() { Restore(); }

        [StructLayout(LayoutKind.Sequential)]
        private struct Indicators
        {
            internal ushort Unit;
            internal ushort Flags;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
        private static extern uint GetInterfaceListSize(out int length, ref Guid interfaceClass, string device, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
        private static extern uint GetInterfaceList(ref Guid interfaceClass, string device, [Out] char[] list, int length, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
        private static extern bool QueryDevice(SafeFileHandle device, uint code, IntPtr input, int inputSize,
            out Indicators output, int outputSize, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
        private static extern bool SetDevice(SafeFileHandle device, uint code, ref Indicators input, int inputSize,
            IntPtr output, int outputSize, out int returned, IntPtr overlapped);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int key);
    }
}
