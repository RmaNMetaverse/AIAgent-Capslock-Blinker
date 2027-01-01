using System;
using System.Collections.Generic;

namespace AIAgentCapslockBlinker
{
    internal static class KeyboardLedTests
    {
        private static void Main()
        {
            var present = new List<string> { "laptop", "gaming" };
            var opened = new Dictionary<string, FakeDevice>();
            bool logical = false;
            var originals = new Dictionary<string, ushort> {
                { "laptop", 0x0002 }, { "gaming", 0x0006 }, { "second", 0x0002 }
            };
            using (var light = new KeyboardLed(delegate { return present; }, delegate(string path) {
                var device = new FakeDevice(originals[path]);
                opened[path] = device;
                return device;
            }, delegate { return logical; }))
            {
                Require(light.TrySet(true), "initial keyboards unavailable");
                Require(opened.Count == 2, "only one keyboard was opened");
                Require(opened["laptop"].Flags == 0x0006 && opened["gaming"].Flags == 0x0006,
                    "initial keyboards did not both light");
                Require(light.TrySet(false), "second pulse failed");
                Require(opened["laptop"].Flags == 0x0002 && opened["gaming"].Flags == 0x0002,
                    "initial keyboards did not both dim");

                present.Add("second");
                Require(light.TrySet(true) && opened["second"].Flags == 0x0006,
                    "hot-plugged keyboard did not join the pulse");
                present.Remove("gaming");
                Require(light.TrySet(false), "remaining keyboards stopped pulsing after unplug");
                Require(opened["gaming"].Disposed && opened["gaming"].Flags == 0x0006,
                    "removed keyboard was not released and restored");

                logical = true;
                light.Restore();
                Require(opened["laptop"].Disposed && opened["second"].Disposed,
                    "keyboard handles remained open");
                Require(opened["laptop"].Flags == 0x0006 && opened["second"].Flags == 0x0006,
                    "restoration ignored a Caps Lock typing state change");
                light.Restore();
            }

            var working = new FakeDevice(0);
            var broken = new FakeDevice(0) { FailWrite = true };
            using (var light = new KeyboardLed(delegate { return new[] { "broken", "working" }; },
                delegate(string path) { return path == "broken" ? broken : working; }, delegate { return false; }))
            {
                Require(light.TrySet(true), "an unsupported keyboard hid a working keyboard");
                Require(broken.Disposed && working.Flags == 0x0004,
                    "failed keyboard was not released or working keyboard was skipped");
            }
            Console.WriteLine("Keyboard LED tests passed.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private sealed class FakeDevice : IKeyboardIndicatorDevice
        {
            internal ushort Flags;
            internal bool FailWrite;
            internal bool Disposed;

            internal FakeDevice(ushort flags) { Flags = flags; }
            public bool TryRead(out ushort flags) { flags = Flags; return !Disposed; }
            public bool TryWrite(ushort flags)
            {
                if (FailWrite || Disposed) return false;
                Flags = flags;
                return true;
            }
            public void Dispose() { Disposed = true; }
        }
    }
}
