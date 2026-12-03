// Keyboard shortcut blocker, Windows startup registry and the overlay guard
// shared between FaceGuard and EyeGuardian.
using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Suite.Core;

namespace Suite.Shared
{
    /// <summary>
    /// WH_KEYBOARD_LL hook (install from the UI thread — its message loop services the hook).
    /// Blocks only Win / Apps / Alt+Tab / Alt+Esc / Alt+F4 / Ctrl+Esc / Ctrl+Shift+Esc.
    /// Ctrl+Alt+Del and Win+L are handled by Windows and can't be blocked by any app.
    /// </summary>
    public static class KeyboardBlocker
    {
        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

        static IntPtr hook = IntPtr.Zero;
        static readonly LowLevelKeyboardProc proc = HookProc;   // kept alive for the hook's lifetime
        static bool active;

        public static bool IsActive => active;

        public static bool Start()
        {
            active = true;
            if (hook != IntPtr.Zero) return true;
            try
            {
                using (var p = Process.GetCurrentProcess())
                using (var m = p.MainModule)
                    hook = SetWindowsHookEx(13, proc, GetModuleHandle(m.ModuleName), 0);
            }
            catch { hook = IntPtr.Zero; }
            if (hook == IntPtr.Zero) { active = false; return false; }
            return true;
        }

        public static void Stop()
        {
            active = false;
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        }

        static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode == 0 && active)
                {
                    var kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    bool ctrl = (GetAsyncKeyState(ShortcutRules.VK_CONTROL) & 0x8000) != 0;
                    if (ShortcutRules.ShouldBlock((int)kb.vkCode, (int)kb.flags, ctrl)) return (IntPtr)1;
                }
            }
            catch { }
            return CallNextHookEx(hook, nCode, wParam, lParam);
        }
    }

    public static class StartupRegistry
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string Get(string name)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k?.GetValue(name) as string;
            }
            catch { return null; }
        }

        public static bool Set(string name, string command)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (command == null) k.DeleteValue(name, false);
                    else k.SetValue(name, command, RegistryValueKind.String);
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>The command Windows should run for this exe, quoted, plus optional flag.</summary>
        public static string CommandFor(string exePath, string flag = null) =>
            "\"" + exePath + "\"" + (string.IsNullOrEmpty(flag) ? "" : " " + flag);
    }

    /// <summary>
    /// Registry handshake so FaceGuard's lock screen and EyeGuardian's break screen don't
    /// fight over the foreground. FaceGuard always wins. An EyeGuardian claim only counts
    /// while its heartbeat is fresh, so a crash can never stop FaceGuard's lock screen.
    /// (Same keys as the Python versions.)
    /// </summary>
    public static class OverlayGuard
    {
        const string Path = @"Software\OverlayGuard";
        const string ValueName = "overlay_active";
        const string HeartbeatName = "overlay_heartbeat";

        static string Read(string name)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Path))
                    return k?.GetValue(name) as string ?? "";
            }
            catch { return ""; }
        }

        static void Write(string name, string value)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Path))
                    k.SetValue(name, value, RegistryValueKind.String);
            }
            catch { }
        }

        public static double UnixNow() => (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;

        public static string Owner => Read(ValueName);

        /// <summary>Claim the overlay. EyeGuardian gets false when FaceGuard already holds it.</summary>
        public static bool Acquire(string app)
        {
            if (app != "FaceGuard" && Owner == "FaceGuard") return false;
            Write(ValueName, app);
            if (app != "FaceGuard") Heartbeat();
            return true;
        }

        public static void Release(string app)
        {
            if (Owner == app) Write(ValueName, "");
        }

        public static void Heartbeat() =>
            Write(HeartbeatName, UnixNow().ToString("0.0", CultureInfo.InvariantCulture));

        public static bool FaceGuardActive => Owner == "FaceGuard";

        /// <summary>For FaceGuard: true only while EyeGuardian holds a LIVE claim (heartbeat &lt; 5 s).</summary>
        public static bool OtherLiveClaim()
        {
            string owner = Owner;
            if (string.IsNullOrEmpty(owner) || owner == "FaceGuard") return false;
            if (!double.TryParse(Read(HeartbeatName), NumberStyles.Float, CultureInfo.InvariantCulture, out double beat))
                return false;
            double age = UnixNow() - beat;
            return age >= 0 && age < 5.0;
        }
    }
}
