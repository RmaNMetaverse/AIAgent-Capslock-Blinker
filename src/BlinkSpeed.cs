using System;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AIAgentCapslockBlinker
{
    internal static class BlinkSpeed
    {
        private const string SettingsKey = @"Software\" + AppIdentity.Name;
        private const string SpeedKey = "BlinkCycleMilliseconds";
        internal const int Default = 1000;
        internal const int Minimum = 500;
        internal const int Maximum = 10000;

        internal static int Read()
        {
            try
            {
                return ReadStored(SettingsKey) ?? ReadStored(@"Software\" + AppIdentity.PreviousName) ?? Default;
            }
            catch (SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            return Default;
        }

        private static int? ReadStored(string path)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path))
            {
                object stored = key == null ? null : key.GetValue(SpeedKey);
                if (stored is int && (int)stored >= Minimum && (int)stored <= Maximum) return (int)stored;
                return null;
            }
        }

        internal static bool Save(int value)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsKey))
                    key.SetValue(SpeedKey, value, RegistryValueKind.DWord);
                return true;
            }
            catch (SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
        }

        internal static int? Choose(int current)
        {
            using (var form = new Form { Text = "Custom blink speed", AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, StartPosition = FormStartPosition.CenterScreen,
                AutoScaleMode = AutoScaleMode.Dpi, ShowInTaskbar = false })
            using (var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown,
                WrapContents = false, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(14) })
            using (var field = new NumericUpDown { DecimalPlaces = 1, Increment = 0.1M,
                Minimum = Minimum / 1000M, Maximum = Maximum / 1000M, Value = current / 1000M, Width = 200 })
            using (var buttons = new FlowLayoutPanel { AutoSize = true })
            using (var save = new Button { Text = "OK", DialogResult = DialogResult.OK })
            using (var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel })
            {
                layout.Controls.Add(new Label { Text = "Seconds per blink (on and off)", AutoSize = true });
                layout.Controls.Add(field);
                buttons.Controls.Add(save);
                buttons.Controls.Add(cancel);
                layout.Controls.Add(buttons);
                form.Controls.Add(layout);
                form.AcceptButton = save;
                form.CancelButton = cancel;
                return form.ShowDialog() == DialogResult.OK ? (int?)(field.Value * 1000M) : null;
            }
        }
    }
}
