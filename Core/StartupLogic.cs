// Pure logic for Run Manager (no Windows APIs, unit-tested):
//  - splitting a startup command into program + arguments
//  - the "StartupApproved" bytes Task Manager uses to enable/disable items
//  - reading a scheduled task's XML (logon/boot triggers, command)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Suite.Core
{
    public static class CommandLine
    {
        static readonly string[] RunnableExt = { ".exe", ".com", ".bat", ".cmd", ".lnk", ".vbs", ".js", ".ps1", ".msc", ".scr", ".cpl", ".dll" };

        /// <summary>
        /// Splits a Run-key style command into (program, arguments).
        /// Handles quoted paths, unquoted paths with spaces ("C:\Program Files\x\a.exe -min")
        /// and %VARS%. <paramref name="exists"/> lets tests fake the file system.
        /// </summary>
        public static (string Program, string Args) Split(string command, Func<string, bool> exists = null)
        {
            if (string.IsNullOrWhiteSpace(command)) return ("", "");
            exists = exists ?? File.Exists;
            string cmd = Environment.ExpandEnvironmentVariables(command.Trim());

            if (cmd.StartsWith("\""))
            {
                int end = cmd.IndexOf('"', 1);
                if (end < 0) return (cmd.Trim('"'), "");
                return (cmd.Substring(1, end - 1), cmd.Substring(end + 1).Trim());
            }

            // Unquoted: try each space as the split point, shortest path first, and take
            // the first prefix that exists or ends with a runnable extension.
            string fallback = null;
            int pos = 0;
            while (true)
            {
                int sp = cmd.IndexOf(' ', pos);
                string head = sp < 0 ? cmd : cmd.Substring(0, sp);
                string rest = sp < 0 ? "" : cmd.Substring(sp + 1).Trim();
                if (exists(head)) return (head, rest);
                if (fallback == null && HasRunnableExt(head)) fallback = head;
                if (sp < 0) break;
                pos = sp + 1;
            }
            if (fallback != null) return (fallback, cmd.Substring(fallback.Length).Trim());
            int first = cmd.IndexOf(' ');
            return first < 0 ? (cmd, "") : (cmd.Substring(0, first), cmd.Substring(first + 1).Trim());
        }

        static bool HasRunnableExt(string path)
        {
            string ext;
            try { ext = Path.GetExtension(path).ToLowerInvariant(); } catch { return false; }
            return Array.IndexOf(RunnableExt, ext) >= 0;
        }

        /// <summary>Program + arguments as one Run-key command (quotes the path when needed).</summary>
        public static string Join(string program, string args)
        {
            program = (program ?? "").Trim().Trim('"');
            string p = program.Contains(" ") ? "\"" + program + "\"" : program;
            return string.IsNullOrWhiteSpace(args) ? p : p + " " + args.Trim();
        }
    }

    /// <summary>
    /// Explorer\StartupApproved values (what Task Manager's Startup tab writes).
    /// 12 bytes: first byte even (02/06) = enabled, odd (03/07/01) = disabled;
    /// bytes 4..11 = FILETIME when it was disabled.
    /// </summary>
    public static class StartupApproved
    {
        public static bool IsEnabled(byte[] data) => data == null || data.Length == 0 || (data[0] & 1) == 0;

        public static byte[] Make(bool enabled, DateTime utcNow)
        {
            var b = new byte[12];
            b[0] = enabled ? (byte)2 : (byte)3;
            if (!enabled)
            {
                long ft = utcNow.ToFileTimeUtc();
                Array.Copy(BitConverter.GetBytes(ft), 0, b, 4, 8);
            }
            return b;
        }

        /// <summary>When an item was disabled (null if enabled or unknown).</summary>
        public static DateTime? DisabledAt(byte[] data)
        {
            if (IsEnabled(data) || data.Length < 12) return null;
            long ft = BitConverter.ToInt64(data, 4);
            if (ft <= 0) return null;
            try { return DateTime.FromFileTimeUtc(ft).ToLocalTime(); } catch { return null; }
        }
    }

    public sealed class TaskInfo
    {
        public bool OnLogon, OnBoot;
        public string Command = "", Arguments = "", Author = "", Description = "";
        public bool HasExec;
        public string Triggers => OnLogon && OnBoot ? "At log on, at startup" : OnLogon ? "At log on" : OnBoot ? "At startup" : "";
    }

    public static class TaskXml
    {
        /// <summary>Reads a task definition. Returns null when it has no enabled logon/boot trigger.</summary>
        public static TaskInfo Parse(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml)) return null;
            XDocument doc;
            try { doc = XDocument.Parse(xml); } catch { return null; }
            var info = new TaskInfo();
            foreach (var trig in doc.Descendants().Where(e => e.Name.LocalName == "LogonTrigger" || e.Name.LocalName == "BootTrigger"))
            {
                var en = trig.Elements().FirstOrDefault(e => e.Name.LocalName == "Enabled");
                if (en != null && en.Value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase)) continue;
                if (trig.Name.LocalName == "LogonTrigger") info.OnLogon = true; else info.OnBoot = true;
            }
            if (!info.OnLogon && !info.OnBoot) return null;

            string Child(XElement parent, string name) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value?.Trim() ?? "";
            var exec = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Exec");
            if (exec != null)
            {
                info.HasExec = true;
                info.Command = Child(exec, "Command").Trim('"');
                info.Arguments = Child(exec, "Arguments");
            }
            else if (doc.Descendants().Any(e => e.Name.LocalName == "ComHandler")) info.Command = "(COM handler)";
            var reg = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "RegistrationInfo");
            info.Author = Child(reg, "Author");
            info.Description = Child(reg, "Description");
            return info;
        }
    }
}
