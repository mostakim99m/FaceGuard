// FaceGuard settings — same file, keys and password-hash format as the Python
// version (%APPDATA%\FaceGuard\data\settings.json), so nothing has to be redone.
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;
using Suite.Core;

namespace FaceGuard
{
    static class Paths
    {
        public static readonly string AppDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FaceGuard");
        public static readonly string DataDir = Path.Combine(AppDir, "data");
        public static readonly string ModelsDir = Path.Combine(AppDir, "models");
        public static readonly string SettingsFile = Path.Combine(DataDir, "settings.json");
        public static readonly string EmbeddingFile = Path.Combine(DataDir, "owner_embeddings.npy");
        public static readonly string OwnerImageFile = Path.Combine(DataDir, "owner_face.jpg");
        /// <summary>Extra owner references for uneven light (DPAPI): shadowed copies and lighting-flattened faces.</summary>
        public static readonly string LightFile = Path.Combine(DataDir, "owner_light.bin");

        public const string YuNetName = "face_detection_yunet_2023mar.onnx";
        public const string SFaceName = "face_recognition_sface_2021dec.onnx";
        public static readonly string YuNetPath = Path.Combine(ModelsDir, YuNetName);
        public static readonly string SFacePath = Path.Combine(ModelsDir, SFaceName);
        public const string YuNetUrl = "https://github.com/opencv/opencv_zoo/raw/main/models/face_detection_yunet/" + YuNetName;
        public const string SFaceUrl = "https://github.com/opencv/opencv_zoo/raw/main/models/face_recognition_sface/" + SFaceName;

        public static bool ModelsPresent => File.Exists(YuNetPath) && File.Exists(SFacePath);

        public static void EnsureDirs()
        {
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(ModelsDir);
        }

        public static void WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }

    /// <summary>The "locked" flag the watchdog reads (HKCU\Software\FaceGuard, as before).</summary>
    static class LockFlag
    {
        const string Key = @"Software\FaceGuard";

        public static void Set(bool locked)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    k.SetValue("locked", locked ? "1" : "0", RegistryValueKind.String);
            }
            catch { }
        }

        public static bool Get()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Key))
                    return (k?.GetValue("locked") as string) == "1";
            }
            catch { return false; }
        }
    }

    sealed class FgSettings
    {
        public const string DefaultUnlockPw = "1234";
        public const string DefaultAdminPw = "admin";
        public const int EmbedVersion = 3;   // 3: references for uneven light

        public string CameraMode = "snapshot";   // snapshot | continuous
        public double CheckInterval = 10;
        public double LockCheckInterval = 3;
        public int CameraIndex = 0;
        public double MissingTimeout = 20;
        public double DistanceThreshold = 0.40;
        public double StrangerThreshold = 0.65;
        public double IdleTrigger = 4;
        public double SpotCheckInterval = 60;
        public double OsLockAfterMin = 2;
        public bool LockOnExtraFace = false;
        public double DarkIdleTimeout = 60;
        public double DarkTimeoutMin = 0;
        public string FallbackPassword;
        public string AdminPassword;
        public bool AutoStartMonitor = false;
        public bool RunOnStartup = false;
        public bool MinimizeToTray = true;
        public bool StartMinimized = false;
        public bool BlockInputOnLock = true;
        public string LockStyle = "smart";       // smart | classic
        public int EmbedVersionSaved = 0;

        Dictionary<string, object> raw = new Dictionary<string, object>();   // keeps unknown keys

        public FgSettings Clone()
        {
            var c = (FgSettings)MemberwiseClone();
            c.raw = new Dictionary<string, object>(raw);
            return c;
        }

        public PresenceConfig ToPresence() => new PresenceConfig
        {
            DistanceThreshold = DistanceThreshold,
            StrangerThreshold = StrangerThreshold,
            MissingTimeout = MissingTimeout,
            IdleTrigger = IdleTrigger,
            SpotCheckInterval = SpotCheckInterval,
            LockOnExtraFace = LockOnExtraFace,
            DarkIdleTimeout = DarkIdleTimeout,
            DarkTimeoutMin = DarkTimeoutMin,
        };

        public static FgSettings Load()
        {
            Paths.EnsureDirs();
            var s = new FgSettings();
            bool needSave = false;
            Dictionary<string, object> d = null;
            if (File.Exists(Paths.SettingsFile))
            {
                try { d = MiniJson.Obj(MiniJson.Parse(File.ReadAllText(Paths.SettingsFile))); }
                catch
                {
                    try { File.Copy(Paths.SettingsFile, Paths.SettingsFile + ".broken", true); } catch { }
                    d = null;
                }
            }
            if (d != null)
            {
                s.raw = d;
                s.CameraMode = MiniJson.GetString(d, "camera_mode", s.CameraMode);
                s.CheckInterval = MiniJson.GetDouble(d, "check_interval", s.CheckInterval);
                s.LockCheckInterval = MiniJson.GetDouble(d, "lock_check_interval", s.LockCheckInterval);
                s.CameraIndex = MiniJson.GetInt(d, "camera_index", s.CameraIndex);
                s.MissingTimeout = MiniJson.GetDouble(d, "missing_timeout", s.MissingTimeout);
                s.DistanceThreshold = MiniJson.GetDouble(d, "distance_threshold", s.DistanceThreshold);
                s.StrangerThreshold = MiniJson.GetDouble(d, "stranger_threshold", s.StrangerThreshold);
                s.IdleTrigger = MiniJson.GetDouble(d, "idle_trigger", s.IdleTrigger);
                s.SpotCheckInterval = MiniJson.GetDouble(d, "spot_check_interval", s.SpotCheckInterval);
                s.OsLockAfterMin = MiniJson.GetDouble(d, "os_lock_after_min", s.OsLockAfterMin);
                s.LockOnExtraFace = MiniJson.GetBool(d, "lock_on_extra_face", s.LockOnExtraFace);
                s.DarkIdleTimeout = MiniJson.GetDouble(d, "dark_idle_timeout", s.DarkIdleTimeout);
                s.DarkTimeoutMin = MiniJson.GetDouble(d, "dark_timeout_min", s.DarkTimeoutMin);
                s.FallbackPassword = MiniJson.GetString(d, "fallback_password", null);
                s.AdminPassword = MiniJson.GetString(d, "admin_password", null);
                s.AutoStartMonitor = MiniJson.GetBool(d, "auto_start_monitor", s.AutoStartMonitor);
                s.RunOnStartup = MiniJson.GetBool(d, "run_on_startup", s.RunOnStartup);
                s.MinimizeToTray = MiniJson.GetBool(d, "minimize_to_tray", s.MinimizeToTray);
                s.StartMinimized = MiniJson.GetBool(d, "start_minimized", s.StartMinimized);
                s.BlockInputOnLock = MiniJson.GetBool(d, "block_input_on_lock", s.BlockInputOnLock);
                s.LockStyle = MiniJson.GetString(d, "lock_style", s.LockStyle);
                s.EmbedVersionSaved = MiniJson.GetInt(d, "embed_version", 0);
            }
            else needSave = true;

            if (string.IsNullOrEmpty(s.FallbackPassword)) { s.FallbackPassword = DefaultUnlockPw; needSave = true; }
            if (string.IsNullOrEmpty(s.AdminPassword)) { s.AdminPassword = DefaultAdminPw; needSave = true; }
            if (!PasswordHash.IsHashed(s.FallbackPassword)) { s.FallbackPassword = PasswordHash.Hash(s.FallbackPassword); needSave = true; }
            if (!PasswordHash.IsHashed(s.AdminPassword)) { s.AdminPassword = PasswordHash.Hash(s.AdminPassword); needSave = true; }
            if (s.CameraMode != "snapshot" && s.CameraMode != "continuous") s.CameraMode = "snapshot";
            if (s.LockStyle != "smart" && s.LockStyle != "classic") s.LockStyle = "smart";
            if (needSave) s.Save();
            return s;
        }

        public void Save()
        {
            var d = new Dictionary<string, object>(raw)
            {
                ["camera_mode"] = CameraMode,
                ["check_interval"] = CheckInterval,
                ["lock_check_interval"] = LockCheckInterval,
                ["camera_index"] = (double)CameraIndex,
                ["missing_timeout"] = MissingTimeout,
                ["distance_threshold"] = DistanceThreshold,
                ["stranger_threshold"] = StrangerThreshold,
                ["idle_trigger"] = IdleTrigger,
                ["spot_check_interval"] = SpotCheckInterval,
                ["os_lock_after_min"] = OsLockAfterMin,
                ["lock_on_extra_face"] = LockOnExtraFace,
                ["dark_idle_timeout"] = DarkIdleTimeout,
                ["dark_timeout_min"] = DarkTimeoutMin,
                ["fallback_password"] = FallbackPassword,
                ["admin_password"] = AdminPassword,
                ["auto_start_monitor"] = AutoStartMonitor,
                ["run_on_startup"] = RunOnStartup,
                ["minimize_to_tray"] = MinimizeToTray,
                ["start_minimized"] = StartMinimized,
                ["block_input_on_lock"] = BlockInputOnLock,
                ["lock_style"] = LockStyle,
                ["embed_version"] = (double)EmbedVersionSaved,
            };
            raw = d;
            Paths.EnsureDirs();
            Paths.WriteAtomic(Paths.SettingsFile, MiniJson.Serialize(d));
        }
    }
}
