using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CleanDrop.Config
{
    public static class ContextMenuManager
    {
        private static readonly string[] SupportedExtensions = new string[]
        {
            ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".pdf"
        };

        private const string AssocPrefix = @"Software\Classes\SystemFileAssociations\";
        private const string MenuKeyName = "CleanDrop";

        public static bool IsInstalled()
        {
            try
            {
                for (int i = 0; i < SupportedExtensions.Length; i++)
                {
                    string path = AssocPrefix + SupportedExtensions[i] + @"\shell\" + MenuKeyName;
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path, false))
                    {
                        if (key == null)
                        {
                            return false;
                        }
                    }
                }
                return SupportedExtensions.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        public static bool Install()
        {
            try
            {
                string exe = Application.ExecutablePath;
                for (int i = 0; i < SupportedExtensions.Length; i++)
                {
                    string shellPath = AssocPrefix + SupportedExtensions[i] + @"\shell";
                    using (RegistryKey shellKey = Registry.CurrentUser.CreateSubKey(shellPath))
                    {
                        if (shellKey != null)
                        {
                            shellKey.DeleteSubKeyTree(MenuKeyName, false);
                        }
                    }

                    string basePath = shellPath + @"\" + MenuKeyName;
                    using (RegistryKey root = Registry.CurrentUser.CreateSubKey(basePath))
                    {
                        if (root == null)
                        {
                            return false;
                        }
                        root.SetValue("MUIVerb", "CleanDrop", RegistryValueKind.String);
                        root.SetValue("SubCommands", string.Empty, RegistryValueKind.String);
                        root.SetValue("Icon", "\"" + exe + "\",0", RegistryValueKind.String);
                    }

                    CreateSubCommand(basePath, "01_MetaReplace", "Clean Metadata Only (Replace File)",
                        string.Format("\"{0}\" --clean-meta \"%1\" --replace-in-place", exe), exe);
                    CreateSubCommand(basePath, "02_MetaSubfolder", "Clean Metadata Only (Save to cleaned\\)",
                        string.Format("\"{0}\" --clean-meta \"%1\" --use-subfolder", exe), exe);
                    CreateSubCommand(basePath, "03_Stealth", "Clean Stealth (Anti-Fingerprint)",
                        string.Format("\"{0}\" --clean-stealth \"%1\"", exe), exe);
                    CreateSubCommand(basePath, "04_Choose", "Open in CleanDrop (Choose & Inspect)...",
                        string.Format("\"{0}\" --open \"%1\"", exe), exe);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool Uninstall()
        {
            bool allOk = true;
            for (int i = 0; i < SupportedExtensions.Length; i++)
            {
                try
                {
                    string parentPath = AssocPrefix + SupportedExtensions[i] + @"\shell";
                    using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(parentPath, true))
                    {
                        if (parent != null)
                        {
                            parent.DeleteSubKeyTree(MenuKeyName, false);
                        }
                    }
                }
                catch
                {
                    allOk = false;
                }
            }
            return allOk;
        }

        private static void CreateSubCommand(string basePath, string subKeyName, string label, string commandLine, string exe)
        {
            string subPath = basePath + @"\shell\" + subKeyName;
            using (RegistryKey sub = Registry.CurrentUser.CreateSubKey(subPath))
            {
                if (sub != null)
                {
                    sub.SetValue("MUIVerb", label, RegistryValueKind.String);
                    sub.SetValue("Icon", "\"" + exe + "\",0", RegistryValueKind.String);
                }
            }
            using (RegistryKey cmd = Registry.CurrentUser.CreateSubKey(subPath + @"\command"))
            {
                if (cmd != null)
                {
                    cmd.SetValue(string.Empty, commandLine, RegistryValueKind.String);
                }
            }
        }
    }
}
