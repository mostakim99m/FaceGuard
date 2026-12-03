// Windows API helpers shared by the three apps.
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Suite.Shared
{
    public static class Win32
    {
        // ── idle time ────────────────────────────────────────────────────
        [StructLayout(LayoutKind.Sequential)]
        struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        [DllImport("kernel32.dll")] static extern uint GetTickCount();
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        /// <summary>Seconds since the last keyboard or mouse input anywhere in the session.</summary>
        public static double IdleSeconds()
        {
            try
            {
                var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
                if (!GetLastInputInfo(ref lii)) return 0;
                uint ms = unchecked(GetTickCount() - lii.dwTime);   // survives the 49.7-day wrap
                return ms / 1000.0;
            }
            catch { return 0; }
        }

        public static double UptimeSeconds()
        {
            try { return GetTickCount64() / 1000.0; } catch { return double.PositiveInfinity; }
        }

        // ── session ──────────────────────────────────────────────────────
        [DllImport("user32.dll")] static extern bool LockWorkStation();

        public static bool LockWindows()
        {
            try { return LockWorkStation(); } catch { return false; }
        }

        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

        /// <summary>True while a full-screen app, D3D game or presentation is in front.</summary>
        public static bool UserIsBusy()
        {
            try
            {
                if (SHQueryUserNotificationState(out int state) != 0) return false;
                return state == 2 || state == 3 || state == 4;   // BUSY, D3D full screen, presentation
            }
            catch { return false; }
        }

        [DllImport("kernel32.dll")] static extern bool Beep(uint freq, uint duration);

        public static void BeepAsync(params int[] freqDur)
        {
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    for (int i = 0; i + 1 < freqDur.Length; i += 2)
                    {
                        Beep((uint)freqDur[i], (uint)freqDur[i + 1]);
                        System.Threading.Thread.Sleep(50);
                    }
                }
                catch { }
            }) { IsBackground = true };
            t.Start();
        }

        // ── window appearance ────────────────────────────────────────────
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static void DarkTitleBar(IntPtr hwnd)
        {
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0)   // Windows 11 / 10 20H1+
                    DwmSetWindowAttribute(hwnd, 19, ref on, 4);        // older Windows 10
            }
            catch { }
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        /// <summary>Dark scroll bars (Windows 10 1809+ / 11) for a control that scrolls.</summary>
        public static void DarkScrollBars(IntPtr hwnd)
        {
            try { SetWindowTheme(hwnd, "DarkMode_Explorer", null); } catch { }
        }

        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll", EntryPoint = "SetForegroundWindow")] static extern bool SetForegroundWindowNative(IntPtr hWnd);

        [DllImport("user32.dll", EntryPoint = "SetWindowPos")]
        static extern bool SetWindowPosNative(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        /// <summary>
        /// Put the window above every other always-on-top window (e.g. Task Manager with
        /// "Always on top"). Setting Form.TopMost again is a no-op when it is already true,
        /// so this calls SetWindowPos(HWND_TOPMOST) directly.
        /// </summary>
        public static void ForceTopmost(IntPtr hWnd)
        {
            try { SetWindowPosNative(hWnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }   // NOSIZE|NOMOVE|NOACTIVATE
            catch { }
        }

        /// <summary>Windows 11 rounded corners + border colour (ignored on Windows 10).</summary>
        public static bool RoundCorners(IntPtr hwnd, System.Drawing.Color border)
        {
            try
            {
                int pref = 2;   // DWMWCP_ROUND
                if (DwmSetWindowAttribute(hwnd, 33, ref pref, 4) != 0) return false;
                int colorRef = border.R | (border.G << 8) | (border.B << 16);
                DwmSetWindowAttribute(hwnd, 34, ref colorRef, 4);
                return true;
            }
            catch { return false; }
        }

        public static bool IsWindows11 => Environment.OSVersion.Platform == PlatformID.Win32NT && Environment.OSVersion.Version.Build >= 22000;

        public static bool SetForegroundWindow(IntPtr hWnd)
        {
            try { return SetForegroundWindowNative(hWnd); } catch { return false; }
        }

        // ── DPAPI (same as Python's win32crypt.CryptProtectData, no entropy) ──
        [StructLayout(LayoutKind.Sequential)]
        struct DATA_BLOB { public int cbData; public IntPtr pbData; }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string szDataDescr, IntPtr pOptionalEntropy,
            IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy,
            IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr hMem);

        const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

        public static byte[] Protect(byte[] data) => Dpapi(data, true);
        public static byte[] Unprotect(byte[] data) => Dpapi(data, false);

        static byte[] Dpapi(byte[] data, bool protect)
        {
            var input = new DATA_BLOB { cbData = data.Length, pbData = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
            var output = new DATA_BLOB();
            try
            {
                Marshal.Copy(data, 0, input.pbData, data.Length);
                bool ok = protect
                    ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output);
                if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(input.pbData);
                if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
            }
        }
    }
}
