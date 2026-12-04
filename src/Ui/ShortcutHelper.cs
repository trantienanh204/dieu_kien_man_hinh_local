using System;
using System.IO;
using System.Reflection;

namespace NexLink.Ui
{
    public static class ShortcutHelper
    {
        public static bool CreateDesktopShortcut(out string shortcutPath, out string error)
        {
            shortcutPath = "";
            error = "";
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                shortcutPath = Path.Combine(desktop, "NexLink Studio.lnk");
                string exePath = System.Windows.Forms.Application.ExecutablePath;
                string workDir = Path.GetDirectoryName(exePath);

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null)
                {
                    error = "WScript.Shell is unavailable.";
                    return false;
                }
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workDir });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exePath + ",0" });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "NexLink Studio - Phone <-> Laptop Hub" });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                return File.Exists(shortcutPath);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
