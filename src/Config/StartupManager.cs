using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CleanDrop.Config
{
    public static class StartupManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "CleanDrop";
        private const string ClipboardKeyPath = @"Software\Microsoft\Clipboard";
        private const string ClipboardHistoryValue = "EnableClipboardHistory";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }
                    object val = key.GetValue(ValueName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetEnabled(bool enable)
        {
            try
            {
                if (enable)
                {
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                    {
                        if (key == null)
                        {
                            return false;
                        }
                        key.SetValue(ValueName, "\"" + Application.ExecutablePath + "\"", RegistryValueKind.String);
                        return true;
                    }
                }
                else
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                    {
                        if (key == null)
                        {
                            return true;
                        }
                        if (key.GetValue(ValueName) != null)
                        {
                            key.DeleteValue(ValueName, false);
                        }
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsWindowsClipboardHistoryEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ClipboardKeyPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }
                    object val = key.GetValue(ClipboardHistoryValue);
                    if (val is int)
                    {
                        return ((int)val) != 0;
                    }
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
