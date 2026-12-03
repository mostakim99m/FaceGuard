// EyeGuardian break timing — pure logic, driven once a second by the UI timer.
using System;
using System.Collections.Generic;

namespace Suite.Core
{
    public sealed class EyeConfig
    {
        public int ShortBreakInterval = 20;   // minutes
        public int ShortBreakDuration = 20;   // seconds
        public int LongBreakInterval = 60;    // minutes
        public int LongBreakDuration = 300;   // seconds
        public int CountdownSeconds = 20;
        public int PostponeMinutes = 2;
        public bool StrictMode = false;
        public int StrictMaxPostpones = 1;
        public bool EnableShortBreak = true;
        public bool EnableLongBreak = true;
        public bool StartMinimized = false;
        public bool RunAtStartup = false;
        public bool EnableSound = true;
        public string SoundSet = SoundSets.Default;   // see ToneSynth.cs
        public bool IdleDetection = true;
        public int IdleThresholdMin = 3;
        public int IdleResetMin = 5;
        public bool RespectFullscreen = true;
        public bool BlockShortcuts = true;

        /// <summary>Spin-box settings: key, label, min, max.</summary>
        public static readonly (string Key, string Label, int Min, int Max)[] Ranges =
        {
            ("short_break_interval",    "Short break every (min)",       5,  60),
            ("short_break_duration",    "Short break duration (sec)",   10, 120),
            ("long_break_interval",     "Long break every (min)",       20, 180),
            ("long_break_duration_min", "Long break duration (min)",     1,  30),
            ("countdown_seconds",       "Pre-break countdown (sec)",     5,  60),
            ("postpone_minutes",        "Postpone duration (min)",       1,  30),
            ("strict_max_postpones",    "Max postpones (strict mode)",   1,  10),
            ("idle_threshold_min",      "Idle threshold (min)",          1,  30),
            ("idle_reset_min",          "Idle resets timer after (min)", 1,  60),
        };

        public EyeConfig Clone() => (EyeConfig)MemberwiseClone();

        public static EyeConfig FromJson(Dictionary<string, object> d)
        {
            var c = new EyeConfig();
            if (d == null) return c;
            c.ShortBreakInterval = MiniJson.GetInt(d, "short_break_interval", c.ShortBreakInterval);
            c.ShortBreakDuration = MiniJson.GetInt(d, "short_break_duration", c.ShortBreakDuration);
            c.LongBreakInterval = MiniJson.GetInt(d, "long_break_interval", c.LongBreakInterval);
            c.LongBreakDuration = MiniJson.GetInt(d, "long_break_duration", c.LongBreakDuration);
            c.CountdownSeconds = MiniJson.GetInt(d, "countdown_seconds", c.CountdownSeconds);
            c.PostponeMinutes = MiniJson.GetInt(d, "postpone_minutes", c.PostponeMinutes);
            c.StrictMode = MiniJson.GetBool(d, "strict_mode", c.StrictMode);
            c.StrictMaxPostpones = MiniJson.GetInt(d, "strict_max_postpones", c.StrictMaxPostpones);
            c.EnableShortBreak = MiniJson.GetBool(d, "enable_short_break", c.EnableShortBreak);
            c.EnableLongBreak = MiniJson.GetBool(d, "enable_long_break", c.EnableLongBreak);
            c.StartMinimized = MiniJson.GetBool(d, "start_minimized", c.StartMinimized);
            c.RunAtStartup = MiniJson.GetBool(d, "run_at_startup", c.RunAtStartup);
            c.EnableSound = MiniJson.GetBool(d, "enable_sound", c.EnableSound);
            c.SoundSet = SoundSets.Find(MiniJson.GetString(d, "sound_set", c.SoundSet)).Id;
            c.IdleDetection = MiniJson.GetBool(d, "idle_detection", c.IdleDetection);
            c.IdleThresholdMin = MiniJson.GetInt(d, "idle_threshold_min", c.IdleThresholdMin);
            c.IdleResetMin = MiniJson.GetInt(d, "idle_reset_min", c.IdleResetMin);
            c.RespectFullscreen = MiniJson.GetBool(d, "respect_fullscreen", c.RespectFullscreen);
            c.BlockShortcuts = MiniJson.GetBool(d, "block_shortcuts", c.BlockShortcuts);
            return c;
        }

        public Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["short_break_interval"] = (double)ShortBreakInterval,
            ["short_break_duration"] = (double)ShortBreakDuration,
            ["long_break_interval"] = (double)LongBreakInterval,
            ["long_break_duration"] = (double)LongBreakDuration,
            ["countdown_seconds"] = (double)CountdownSeconds,
            ["postpone_minutes"] = (double)PostponeMinutes,
            ["strict_mode"] = StrictMode,
            ["strict_max_postpones"] = (double)StrictMaxPostpones,
            ["enable_short_break"] = EnableShortBreak,
            ["enable_long_break"] = EnableLongBreak,
            ["start_minimized"] = StartMinimized,
            ["run_at_startup"] = RunAtStartup,
            ["enable_sound"] = EnableSound,
            ["sound_set"] = SoundSet,
            ["idle_detection"] = IdleDetection,
            ["idle_threshold_min"] = (double)IdleThresholdMin,
            ["idle_reset_min"] = (double)IdleResetMin,
            ["respect_fullscreen"] = RespectFullscreen,
            ["block_shortcuts"] = BlockShortcuts,
        };

        public int GetSpin(string key)
        {
            switch (key)
            {
                case "short_break_interval": return ShortBreakInterval;
                case "short_break_duration": return ShortBreakDuration;
                case "long_break_interval": return LongBreakInterval;
                case "long_break_duration_min": return LongBreakDuration / 60;
                case "countdown_seconds": return CountdownSeconds;
                case "postpone_minutes": return PostponeMinutes;
                case "strict_max_postpones": return StrictMaxPostpones;
                case "idle_threshold_min": return IdleThresholdMin;
                case "idle_reset_min": return IdleResetMin;
            }
            throw new ArgumentException(key);
        }

        public void SetSpin(string key, int v)
        {
            switch (key)
            {
                case "short_break_interval": ShortBreakInterval = v; break;
                case "short_break_duration": ShortBreakDuration = v; break;
                case "long_break_interval": LongBreakInterval = v; break;
                case "long_break_duration_min": LongBreakDuration = v * 60; break;
                case "countdown_seconds": CountdownSeconds = v; break;
                case "postpone_minutes": PostponeMinutes = v; break;
                case "strict_max_postpones": StrictMaxPostpones = v; break;
                case "idle_threshold_min": IdleThresholdMin = v; break;
                case "idle_reset_min": IdleResetMin = v; break;
                default: throw new ArgumentException(key);
            }
        }

        /// <summary>Null when valid, otherwise the message to show.</summary>
        public string Validate()
        {
            foreach (var r in Ranges)
            {
                int v = GetSpin(r.Key);
                if (v < r.Min || v > r.Max) return $"'{r.Label}' must be between {r.Min} and {r.Max}.";
            }
            if (EnableShortBreak && EnableLongBreak && LongBreakInterval <= ShortBreakInterval)
                return "Long breaks must be less frequent than short breaks (long interval > short interval).";
            return null;
        }
    }

    public struct AdvanceResult
    {
        public string Due;          // "short", "long" or null
        public bool IdleStarted;
        public bool IdleEnded;
        public bool TimersReset;    // returned after a long idle or sleep → "Welcome back"
        public bool BusyStarted;
        public bool BusyEnded;
    }

    public sealed class BreakScheduler
    {
        public const double SleepGapSec = 30;

        public EyeConfig Config;
        public bool Paused;
        public bool InBreak;
        public double ShortElapsed;
        public double LongElapsed;
        public bool IsIdle;
        public double IdleStartedAt;
        public bool WaitingBusy;
        public string PendingBreak;
        public int PostponesUsed;

        public BreakScheduler(EyeConfig cfg) { Config = cfg; }

        /// <summary>Advance by <paramref name="gap"/> seconds of wall-clock time.</summary>
        public AdvanceResult Advance(double gap, double now, double idleSec, bool busy)
        {
            var res = new AdvanceResult();
            if (gap < 0) return res;                       // clock moved backwards
            if (gap > SleepGapSec)                         // PC slept / hibernated
            {
                if (gap >= Config.IdleResetMin * 60.0)
                {
                    ShortElapsed = 0;
                    LongElapsed = 0;
                    res.TimersReset = true;
                }
                return res;
            }
            if (Paused || InBreak) return res;

            if (Config.IdleDetection)
            {
                double threshold = Config.IdleThresholdMin * 60.0;
                if (idleSec >= threshold)
                {
                    if (!IsIdle)
                    {
                        IsIdle = true;
                        IdleStartedAt = now - idleSec;
                        res.IdleStarted = true;
                    }
                    return res;                            // timers don't advance while idle
                }
                if (IsIdle)
                {
                    IsIdle = false;
                    res.IdleEnded = true;
                    if (now - IdleStartedAt >= Config.IdleResetMin * 60.0)
                    {
                        ShortElapsed = 0;
                        LongElapsed = 0;
                        res.TimersReset = true;
                    }
                }
            }

            if (Config.EnableShortBreak) ShortElapsed += gap;
            if (Config.EnableLongBreak) LongElapsed += gap;

            string due = null;
            if (Config.EnableLongBreak && LongElapsed >= Config.LongBreakInterval * 60.0) due = "long";
            else if (Config.EnableShortBreak && ShortElapsed >= Config.ShortBreakInterval * 60.0) due = "short";
            if (due == null) return res;

            if (Config.RespectFullscreen && busy)
            {
                if (!WaitingBusy) { WaitingBusy = true; res.BusyStarted = true; }
                return res;
            }
            if (WaitingBusy) { WaitingBusy = false; res.BusyEnded = true; }

            if (due == "long") { LongElapsed = 0; ShortElapsed = 0; }
            else ShortElapsed = 0;
            res.Due = due;
            return res;
        }

        /// <summary>Start the pre-break countdown. False when a break is already running or paused.</summary>
        public bool TryBeginBreak(bool resetPostpones)
        {
            if (InBreak || Paused) return false;
            InBreak = true;
            if (resetPostpones) PostponesUsed = 0;
            return true;
        }

        public bool IsStrict(bool forceNormal) => Config.StrictMode && !forceNormal;

        public int MaxPostpones(bool forceNormal) => IsStrict(forceNormal) ? Config.StrictMaxPostpones : 0;

        public bool CanPostpone(bool forceNormal)
        {
            int max = MaxPostpones(forceNormal);
            return max == 0 || PostponesUsed < max;
        }

        public void OnPostpone(string breakType, int minutes)
        {
            PostponesUsed++;
            InBreak = false;
            double delay = minutes * 60.0;
            ShortElapsed = Math.Max(0, ShortElapsed - delay);
            if (breakType == "long") LongElapsed = Math.Max(0, LongElapsed - delay);
        }

        /// <summary>The postpone timer ran out: "fire", "pending" (paused) or "drop" (user away).</summary>
        public string OnPostponeElapsed(string breakType, double idleSec)
        {
            if (Paused) { PendingBreak = breakType; return "pending"; }
            if (Config.IdleDetection && idleSec >= Config.IdleThresholdMin * 60.0)
            {
                PostponesUsed = 0;
                return "drop";
            }
            return "fire";
        }

        public void OnBreakFinished()
        {
            InBreak = false;
            PostponesUsed = 0;
        }

        /// <summary>Returns false when pausing is refused (strict mode). On resume, a postponed break may be returned.</summary>
        public bool TogglePause(out string fireNow)
        {
            fireNow = null;
            if (!Paused && Config.StrictMode) return false;
            Paused = !Paused;
            if (!Paused && PendingBreak != null)
            {
                fireNow = PendingBreak;
                PendingBreak = null;
            }
            return true;
        }

        public double SecondsLeft(string type)
        {
            return type == "long"
                ? Math.Max(0, Config.LongBreakInterval * 60.0 - LongElapsed)
                : Math.Max(0, Config.ShortBreakInterval * 60.0 - ShortElapsed);
        }

        public static string FormatCountdown(double seconds)
        {
            int s = (int)Math.Max(0, seconds);
            return $"{s / 60:00}:{s % 60:00}";
        }
    }
}
