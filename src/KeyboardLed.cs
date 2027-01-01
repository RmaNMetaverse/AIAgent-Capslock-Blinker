using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AIAgentCapslockBlinker
{
    internal interface IKeyboardIndicatorDevice : IDisposable
    {
        bool TryRead(out ushort flags);
        bool TryWrite(ushort flags);
    }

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
        private readonly Func<IEnumerable<string>> presentKeyboards;
        private readonly Func<string, IKeyboardIndicatorDevice> openDevice;
        private readonly Func<bool> logicalCapsLock;
        private readonly Dictionary<string, TrackedDevice> devices =
            new Dictionary<string, TrackedDevice>(StringComparer.OrdinalIgnoreCase);

        internal KeyboardLed() : this(PresentKeyboards, OpenDevice, delegate { return LogicalCapsLock; }) { }

        internal KeyboardLed(Func<IEnumerable<string>> presentKeyboards,
            Func<string, IKeyboardIndicatorDevice> openDevice, Func<bool> logicalCapsLock)
        {
            this.presentKeyboards = presentKeyboards;
            this.openDevice = openDevice;
            this.logicalCapsLock = logicalCapsLock;
        }

        internal bool TrySet(bool on)
        {
            var present = new HashSet<string>(presentKeyboards(), StringComparer.OrdinalIgnoreCase);
            var removed = new List<string>();
            foreach (var pair in devices)
                if (!present.Contains(pair.Key)) removed.Add(pair.Key);
            foreach (string path in removed) Remove(path);

            bool anySet = false;
            foreach (string path in present)
            {
                TrackedDevice tracked;
                if (devices.TryGetValue(path, out tracked))
                {
                    if (WriteCapsIndicator(tracked.Device, on)) anySet = true;
                    else Remove(path);
                    continue;
                }

                IKeyboardIndicatorDevice candidate = openDevice(path);
                if (candidate == null) continue;
                ushort before;
                if (candidate.TryRead(out before) && WriteCapsIndicator(candidate, on))
                {
                    devices.Add(path, new TrackedDevice(candidate, logicalCapsLock(),
                        (before & CapsIndicator) != 0));
                    anySet = true;
                }
                else candidate.Dispose();
            }
            return anySet;
        }

        internal void Restore()
        {
            foreach (string path in new List<string>(devices.Keys)) Remove(path);
        }

        private void Remove(string path)
        {
            TrackedDevice tracked = devices[path];
            try
            {
                bool logical = logicalCapsLock();
                WriteCapsIndicator(tracked.Device,
                    logical != tracked.OriginalLogicalState ? logical : tracked.OriginalLedState);
            }
            finally
            {
                tracked.Device.Dispose();
                devices.Remove(path);
            }
        }

        private static bool WriteCapsIndicator(IKeyboardIndicatorDevice device, bool on)
        {
            ushort current;
            if (!device.TryRead(out current)) return false;
            ushort desired = (ushort)((current & ~CapsIndicator) | (on ? CapsIndicator : 0));
            return current == desired || device.TryWrite(desired);
        }

        internal static bool LogicalCapsLock { get { return (GetKeyState(CapsVirtualKey) & 1) != 0; } }

        private static IKeyboardIndicatorDevice OpenDevice(string path)
        {
            SafeFileHandle handle = CreateFile(path, 0, ShareReadWriteDelete, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                return null;
            }
            return new NativeDevice(handle);
        }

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

                var keyboards = new List<string>();
                foreach (string path in new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                    if (path.IndexOf("ConvertedDevice", StringComparison.OrdinalIgnoreCase) < 0)
                        keyboards.Add(path);
                return keyboards;
            }
            return new string[0];
        }

        public void Dispose() { Restore(); }

        private sealed class TrackedDevice
        {
            internal readonly IKeyboardIndicatorDevice Device;
            internal readonly bool OriginalLogicalState;
            internal readonly bool OriginalLedState;

            internal TrackedDevice(IKeyboardIndicatorDevice device, bool logical, bool led)
            {
                Device = device;
                OriginalLogicalState = logical;
                OriginalLedState = led;
            }
        }

        private sealed class NativeDevice : IKeyboardIndicatorDevice
        {
            private readonly SafeFileHandle handle;
            private ushort unit;

            internal NativeDevice(SafeFileHandle handle) { this.handle = handle; }

            public bool TryRead(out ushort flags)
            {
                Indicators indicators;
                int returned;
                bool read = QueryDevice(handle, QueryIndicators, IntPtr.Zero, 0, out indicators,
                    IndicatorSize, out returned, IntPtr.Zero) && returned >= IndicatorSize;
                flags = read ? indicators.Flags : (ushort)0;
                if (read) unit = indicators.Unit;
                return read;
            }

            public bool TryWrite(ushort flags)
            {
                var indicators = new Indicators { Unit = unit, Flags = flags };
                int returned;
                return SetDevice(handle, SetIndicators, ref indicators, IndicatorSize, IntPtr.Zero, 0,
                    out returned, IntPtr.Zero);
            }

            public void Dispose() { handle.Dispose(); }
        }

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
