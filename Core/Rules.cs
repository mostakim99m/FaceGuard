// Small pure rules shared by the apps: which shortcuts to block during a lock or
// break, and how Delay Start should start a given file.
using System;
using System.IO;

namespace Suite.Core
{
    public static class ShortcutRules
    {
        public const int VK_TAB = 0x09, VK_ESCAPE = 0x1B, VK_F4 = 0x73, VK_CONTROL = 0x11;
        public const int VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_APPS = 0x5D;
        public const int LLKHF_ALTDOWN = 0x20;

        /// <summary>
        /// Win keys, Apps key, Alt+Tab, Alt+Esc, Alt+F4, Ctrl+Esc, Ctrl+Shift+Esc.
        /// Normal typing (including plain Tab / Esc / F4) always passes.
        /// </summary>
        public static bool ShouldBlock(int vk, int flags, bool ctrlDown)
        {
            if (vk == VK_LWIN || vk == VK_RWIN || vk == VK_APPS) return true;
            if ((flags & LLKHF_ALTDOWN) != 0 && (vk == VK_TAB || vk == VK_ESCAPE || vk == VK_F4)) return true;
            if (vk == VK_ESCAPE && ctrlDown) return true;
            return false;
        }
    }

    public sealed class LaunchPlan
    {
        public string FileName;
        public string Arguments;
        public string WorkingDirectory;
        public bool UseShellExecute;
        public bool Hidden;

        /// <summary>
        /// How to start <paramref name="path"/>: in its own folder, the way Explorer would.
        /// ShellExecute handles .exe/.bat/.lnk/documents (and shows the UAC prompt when an
        /// app needs administrator rights); PowerShell and Python scripts get an interpreter.
        /// </summary>
        public static LaunchPlan For(string path, string args, string pythonw)
        {
            path = (path ?? "").Trim().Trim('"');
            path = Environment.ExpandEnvironmentVariables(path);
            args = (args ?? "").Trim();
            string folder = Path.GetDirectoryName(Path.GetFullPath(path));
            string ext = Path.GetExtension(path).ToLowerInvariant();

            if (ext == ".ps1")
            {
                return new LaunchPlan
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{path}\"" + (args.Length > 0 ? " " + args : ""),
                    WorkingDirectory = folder,
                    UseShellExecute = false,
                    Hidden = true,
                };
            }
            if (ext == ".py" || ext == ".pyw")
            {
                return new LaunchPlan
                {
                    FileName = string.IsNullOrEmpty(pythonw) ? "pythonw.exe" : pythonw,
                    Arguments = $"\"{path}\"" + (args.Length > 0 ? " " + args : ""),
                    WorkingDirectory = folder,
                    UseShellExecute = false,
                    Hidden = true,
                };
            }
            return new LaunchPlan
            {
                FileName = path,
                Arguments = args,
                WorkingDirectory = folder,
                UseShellExecute = true,
                Hidden = false,
            };
        }
    }
}
