using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace AgentQuota
{
    internal static class WindowsDesktop
    {
        private const string AppId = "AgentQuota.Desktop";
        private static readonly string PositionPath = Path.Combine(
            Environment.GetEnvironmentVariable("AGENT_QUOTA_SETTINGS_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgentQuota"),
            "window-position.txt");

        public static void RegisterApplication(string executable)
        {
            try
            {
                Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(AppId));
                var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                if (string.IsNullOrEmpty(programs)) return;
                var path = Path.Combine(programs, "Agent Quota.lnk");
                SaveShortcut(path, executable);
            }
            catch (COMException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void SaveShortcut(string path, string executable)
        {
            var clsid = new Guid("00021401-0000-0000-C000-000000000046");
            var link = (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
            try
            {
                var properties = (IPropertyStore)link;
                var file = (IPersistFile)link;
                var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
                if (File.Exists(path))
                {
                    file.Load(path, 0);
                    PropertyValue existing;
                    properties.GetValue(ref key, out existing);
                    try
                    {
                        // Preserve shortcuts that are not managed by this application.
                        if (existing.Type != 31 || Marshal.PtrToStringUni(existing.Pointer) != AppId) return;
                    }
                    finally { PropVariantClear(ref existing); }
                }

                link.SetPath(executable);
                link.SetWorkingDirectory(Path.GetDirectoryName(executable));
                link.SetDescription("Agent Quota");
                link.SetIconLocation(executable, 0);
                var value = new PropertyValue { Type = 31, Pointer = Marshal.StringToCoTaskMemUni(AppId) };
                try
                {
                    properties.SetValue(ref key, ref value);
                    properties.Commit();
                    file.Save(path, true);
                }
                finally { PropVariantClear(ref value); }
            }
            finally { Marshal.ReleaseComObject(link); }
        }

        public static Rectangle? ReadBounds()
        {
            try
            {
                if (!File.Exists(PositionPath)) return null;
                var parts = File.ReadAllText(PositionPath).Split(',');
                int x, y, width, height;
                if (parts.Length < 2 || !ReadNumber(parts[0], out x) || !ReadNumber(parts[1], out y))
                    return null;
                if (parts.Length == 4 && ReadNumber(parts[2], out width) && ReadNumber(parts[3], out height)
                    && width > 0 && height > 0)
                    return new Rectangle(x, y, width, height);
                // Older versions stored only the top-left point.
                return new Rectangle(x, y, 0, 0);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        private static bool ReadNumber(string text, out int value)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        public static void SaveBounds(Rectangle bounds)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PositionPath));
                File.WriteAllText(PositionPath, string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}",
                    bounds.X, bounds.Y, bounds.Width, bounds.Height));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropertyValue value);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            public Guid Format;
            public uint Id;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyValue
        {
            public ushort Type;
            private ushort reserved1, reserved2, reserved3;
            public IntPtr Pointer;
            private IntPtr padding;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropertyValue value);
            void SetValue(ref PropertyKey key, ref PropertyValue value);
            void Commit();
        }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            // The unused slots keep the native IShellLinkW vtable order.
            void GetPath();
            void GetIDList();
            void SetIDList();
            void GetDescription();
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string description);
            void GetWorkingDirectory();
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
            void GetArguments();
            void SetArguments();
            void GetHotkey();
            void SetHotkey();
            void GetShowCmd();
            void SetShowCmd();
            void GetIconLocation();
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath();
            void Resolve();
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
    }
}
