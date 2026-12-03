// Console test runner for the shared Core logic (runs on any OS: `dotnet run`).
using System;
using System.Collections.Generic;
using System.IO;
using Suite.Core;

static class CoreTests
{
    static int fails, passes;

    static void Check(string name, bool ok)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    }

    static int Main()
    {
        Json();
        Passwords();
        Presence();
        Scheduler();
        Faces();
        Rules();
        Startup();
        Sounds();
        Console.WriteLine($"\n{passes} passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    // ── JSON ────────────────────────────────────────────────────────────
    static void Json()
    {
        string py = "{\n  \"missing_timeout\": 20.0,\n  \"name\": \"A \\\"q\\\" \\u00e9\",\n  \"on\": true,\n  \"n\": null, \"list\": [1, 2.5, -3e2, {\"x\": []}]\n}";
        var d = MiniJson.Obj(MiniJson.Parse(py));
        Check("json: float", MiniJson.GetDouble(d, "missing_timeout", 0) == 20.0);
        Check("json: escapes", MiniJson.GetString(d, "name", "") == "A \"q\" é");
        Check("json: bool/null", MiniJson.GetBool(d, "on", false) && d["n"] == null);
        var list = MiniJson.Arr(d["list"]);
        Check("json: array", list.Count == 4 && (double)list[2] == -300.0 && MiniJson.Obj(list[3]) != null);
        var round = MiniJson.Obj(MiniJson.Parse(MiniJson.Serialize(d)));
        Check("json: round trip", MiniJson.GetString(round, "name", "") == "A \"q\" é" && MiniJson.Arr(round["list"]).Count == 4);
        Check("json: ints written without .0", MiniJson.Serialize(new Dictionary<string, object> { ["a"] = 5.0 }, false) == "{\"a\":5}");
        bool threw = false;
        try { MiniJson.Parse("{ not json"); } catch (FormatException) { threw = true; }
        Check("json: corrupt input throws", threw);
    }

    // ── Passwords (must match Python's hashlib) ─────────────────────────
    static void Passwords()
    {
        string pyHash = "pbkdf2$000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f$5e7b81d3e380c9389a1100c3331c68aa83e7feec4e25744cfc7b3d0b359d9ed5";
        Check("pbkdf2: verifies Python hash", PasswordHash.Verify("secret pw", pyHash));
        Check("pbkdf2: rejects wrong password", !PasswordHash.Verify("secret pX", pyHash));
        var manual = PasswordHash.Pbkdf2Manual(System.Text.Encoding.UTF8.GetBytes("abc"),
            System.Text.Encoding.UTF8.GetBytes("salt"), 1000, 32);
        Check("pbkdf2: manual == Python", PasswordHash.ToHex(manual) ==
            "c2a785f4b0c67f0eab2464e0833789a27d4628f9db8972f672d42d36b969297b");
        string h = PasswordHash.Hash("1234");
        Check("pbkdf2: new hash round trip", PasswordHash.Verify("1234", h) && !PasswordHash.Verify("1235", h));
        Check("pbkdf2: legacy plaintext", PasswordHash.Verify("admin", "admin"));
        Check("rdp: verifies Python RDP Locker hash", PasswordHash.VerifySplit("my unlock pw", "00112233445566778899aabbccddeeff",
            "ae83c689df63ae608842c4704db9dd49c1bbfb3a9df7a9e01effc1257fe9a6e9"));
        Check("rdp: rejects wrong password", !PasswordHash.VerifySplit("my unlock pX", "00112233445566778899aabbccddeeff",
            "ae83c689df63ae608842c4704db9dd49c1bbfb3a9df7a9e01effc1257fe9a6e9"));
        PasswordHash.HashSplit("panic-123", out var rs, out var rh);
        Check("rdp: new split hash round trip", rs.Length == 32 && PasswordHash.VerifySplit("panic-123", rs, rh) && !PasswordHash.VerifySplit("panic-124", rs, rh));
        Check("rdp: empty config never verifies", !PasswordHash.VerifySplit("", "", ""));
    }

    // ── FaceGuard presence logic ────────────────────────────────────────
    static readonly FaceBox Box = new FaceBox(100, 100, 80, 80);
    static FaceObs Own => new FaceObs(Box, 0.25);
    static FaceObs OwnTurned => new FaceObs(new FaceBox(105, 102, 80, 80), 0.52);
    static FaceObs Str => new FaceObs(Box, 0.85);
    static FaceObs StrSide => new FaceObs(new FaceBox(300, 100, 80, 80), 0.85);
    static List<FaceObs> F(params FaceObs[] f) => new List<FaceObs>(f);

    static void Presence()
    {
        var cfg = new PresenceConfig();
        PresenceLogic L;

        L = new PresenceLogic(0);
        Check("presence: owner → no action", L.OnFrame(1, F(Own), true, "OK", cfg).Action == PresenceAction.None);
        var r = L.OnFrame(2, F(OwnTurned), true, "OK", cfg);
        Check("presence: turned head tracked", r.Labels[0] == "tracked" && r.Action == PresenceAction.None);
        bool locked = false;
        for (int t = 3; t < 60; t++)
            if (L.OnFrame(t, t % 15 != 0 ? F(OwnTurned) : F(Own), true, "OK", cfg).Action != PresenceAction.None) locked = true;
        Check("presence: no false lock while tracked", !locked);

        L = new PresenceLogic(0);
        L.OnFrame(1, F(Own), true, "OK", cfg); L.OnFrame(2, F(), true, "OK", cfg);
        var acts = new List<PresenceAction>();
        for (int k = 1; k <= 3; k++) acts.Add(L.OnFrame(2 + 0.35 * k, F(Str), true, "OK", cfg).Action);
        Check("presence: stranger locks on 3rd frame",
            acts[0] == PresenceAction.None && acts[1] == PresenceAction.None && acts[2] == PresenceAction.Lock && L.Locked);

        L = new PresenceLogic(0); L.OnFrame(1, F(Own), true, "OK", cfg);
        int lockAt = -1;
        for (int t = 2; t < 100 && lockAt < 0; t++)
            if (L.OnFrame(t, F(), true, "OK", cfg).Action == PresenceAction.Lock) lockAt = t;
        Check($"presence: absent lock at ~20s ({lockAt - 1})", lockAt - 1 >= 20 && lockAt - 1 <= 22);

        L = new PresenceLogic(0); L.OnLocked();
        Check("presence: stranger never unlocks", L.OnFrame(1, F(Str), true, "OK", cfg).Action == PresenceAction.None);
        Check("presence: tracked face can't unlock", L.OnFrame(2, F(OwnTurned), true, "OK", cfg).Action == PresenceAction.None);
        var u1 = L.OnFrame(3, F(Own), true, "OK", cfg).Action;
        var u2 = L.OnFrame(4, F(Own), true, "OK", cfg).Action;
        Check("presence: unlock after 2 matches", u1 == PresenceAction.None && u2 == PresenceAction.Unlock && !L.Locked);

        L = new PresenceLogic(0); bool any = false;
        for (int t = 1; t < 6; t++) any |= L.OnFrame(t, F(Own, StrSide), true, "OK", cfg).Action != PresenceAction.None;
        Check("presence: owner + stranger → no lock by default", !any);
        cfg.LockOnExtraFace = true; L = new PresenceLogic(0); any = false;
        for (int t = 1; t < 6; t++) any |= L.OnFrame(t, F(Own, StrSide), true, "OK", cfg).Action == PresenceAction.Lock;
        Check("presence: owner + stranger → lock when enabled", any);
        cfg.LockOnExtraFace = false;

        L = new PresenceLogic(0); L.OnLocked(); L.OnUnlocked(10, true); any = false;
        for (int t = 11; t < 16; t++) any |= L.OnFrame(t, F(Str), true, "OK", cfg).Action != PresenceAction.None;
        Check("presence: guest (password unlock) not relocked", !any);
        for (int t = 16; t < 21; t++) L.OnFrame(t, F(), true, "OK", cfg);
        Check("presence: guest mode ends when nobody is there", !L.GuestMode);

        // darkness
        L = new PresenceLogic(0); L.OnFrame(1, F(Own), true, "OK", cfg); any = false;
        for (int t = 2; t < 600; t += 10) any |= L.OnFrame(t, F(), false, "Too dark", cfg, false, 1).Action != PresenceAction.None;
        Check("presence: dark + typing never locks", !any);
        L = new PresenceLogic(0); L.OnFrame(1, F(Own), true, "OK", cfg);
        var d1 = L.OnFrame(10, F(), false, "Too dark", cfg, false, 30).Action;
        var d2 = L.OnFrame(20, F(), false, "Too dark", cfg, false, 59).Action;
        var d3 = L.OnFrame(30, F(), false, "Too dark", cfg, false, 61).Action;
        Check("presence: dark + no input locks after 60s", d1 == PresenceAction.None && d2 == PresenceAction.None && d3 == PresenceAction.Lock);
        cfg.DarkTimeoutMin = 2; L = new PresenceLogic(0); L.OnFrame(1, F(Own), true, "OK", cfg);
        var e1 = L.OnFrame(100, F(), false, "Too dark", cfg, false, 1).Action;
        var e2 = L.OnFrame(200, F(), false, "Too dark", cfg, false, 1).Action;
        var e3 = L.OnFrame(221, F(), false, "Too dark", cfg, false, 1).Action;
        Check("presence: dark hard limit", e1 == PresenceAction.None && e2 == PresenceAction.None && e3 == PresenceAction.Lock);
        cfg.DarkTimeoutMin = 0;
        L = new PresenceLogic(0); L.OnLocked(); any = false;
        for (int t = 1; t < 50; t++) any |= L.OnFrame(t, F(), false, "Too dark", cfg).Action != PresenceAction.None;
        Check("presence: locked stays locked in the dark", !any && L.Locked);

        L = new PresenceLogic(0); L.OnFrame(1, F(Own), true, "OK", cfg); L.OnFrame(2, F(), true, "OK", cfg); any = false;
        for (int k = 1; k < 6; k++) any |= L.OnFrame(2 + 0.35 * k, F(Str), true, "OK", cfg, true).Action != PresenceAction.None;
        Check("presence: low light → no fast stranger lock", !any);

        // camera scheduling
        L = new PresenceLogic(0);
        Check("camera: needed before first verification", L.NeedCamera(1, 0, false, cfg));
        L.OnFrame(1, F(Own), true, "OK", cfg); L.CameraOpened(1);
        Check("camera: minimum on-time", L.NeedCamera(5, 0, false, cfg));
        Check("camera: off while verified owner types", !L.NeedCamera(10, 0.5, false, cfg));
        Check("camera: on when idle", L.NeedCamera(10, 5, false, cfg));
        Check("camera: on for spot check", L.NeedCamera(62, 0.5, false, cfg));
        Check("camera: on for preview", L.NeedCamera(10, 0.5, true, cfg));
    }

    // ── EyeGuardian scheduler ───────────────────────────────────────────
    static void Scheduler()
    {
        var c = new EyeConfig { ShortBreakInterval = 1, LongBreakInterval = 60 };
        var s = new BreakScheduler(c);
        string due = null; double now = 1000;
        for (int k = 0; k < 59; k++) due = s.Advance(1, now += 1, 0, false).Due ?? due;
        Check("eye: no break before 60s", due == null);
        due = s.Advance(1, now += 1, 0, false).Due;
        Check("eye: short break at 60s", due == "short" && s.ShortElapsed == 0);

        s = new BreakScheduler(new EyeConfig()); s.ShortElapsed = 900; s.LongElapsed = 2000;
        Check("eye: long sleep resets", s.Advance(600, 0, 0, false).TimersReset && s.ShortElapsed == 0 && s.LongElapsed == 0);
        s = new BreakScheduler(new EyeConfig()); s.ShortElapsed = 900; s.Advance(60, 0, 0, false);
        Check("eye: short freeze doesn't reset", s.ShortElapsed == 900);

        c = new EyeConfig { ShortBreakInterval = 1, LongBreakInterval = 60 }; s = new BreakScheduler(c); due = null;
        bool busyStarted = false;
        for (int k = 0; k < 70; k++) { var r = s.Advance(1, k, 0, true); due = r.Due ?? due; busyStarted |= r.BusyStarted; }
        Check("eye: waits during full-screen", due == null && s.WaitingBusy && busyStarted);
        var rr = s.Advance(1, 71, 0, false);
        Check("eye: fires after full-screen ends", rr.Due == "short" && rr.BusyEnded);

        s = new BreakScheduler(new EyeConfig()); s.ShortElapsed = 300;
        var i1 = s.Advance(1, 5000, 200, false);
        Check("eye: idle stops counting", i1.IdleStarted && s.ShortElapsed == 300);
        var i2 = s.Advance(1, 5000 + 6 * 60, 0, false);
        Check("eye: long idle resets on return", i2.IdleEnded && i2.TimersReset && s.ShortElapsed <= 1);

        s = new BreakScheduler(new EyeConfig { StrictMode = true });
        Check("eye: strict mode refuses pause", !s.TogglePause(out _) && !s.Paused);
        s = new BreakScheduler(new EyeConfig());
        Check("eye: normal mode pauses", s.TogglePause(out _) && s.Paused);

        s = new BreakScheduler(new EyeConfig());
        s.TryBeginBreak(true); s.OnPostpone("short", 2); s.Paused = true;
        Check("eye: postpone while paused → pending", s.OnPostponeElapsed("short", 0) == "pending" && s.PendingBreak == "short");
        s.TogglePause(out var fire);
        Check("eye: resume fires pending break", fire == "short" && s.PendingBreak == null);
        s = new BreakScheduler(new EyeConfig()); s.TryBeginBreak(true); s.OnPostpone("short", 2);
        Check("eye: postpone while away → dropped", s.OnPostponeElapsed("short", 999) == "drop" && s.PostponesUsed == 0);

        s = new BreakScheduler(new EyeConfig { StrictMode = true, StrictMaxPostpones = 1 });
        s.TryBeginBreak(true);
        Check("eye: strict allows 1 postpone", s.CanPostpone(false));
        s.OnPostpone("short", 2); s.TryBeginBreak(false);
        Check("eye: strict: none left", !s.CanPostpone(false) && s.CanPostpone(true));
        Check("eye: no new break while one runs", !s.TryBeginBreak(true));

        var bad = new EyeConfig { ShortBreakInterval = 30, LongBreakInterval = 20 };
        Check("eye: validate long ≤ short", bad.Validate().Contains("less frequent"));
        bad = new EyeConfig { ShortBreakInterval = 500 };
        Check("eye: validate range", bad.Validate().Contains("between 5 and 60"));
        Check("eye: default valid", new EyeConfig().Validate() == null);
        var j = EyeConfig.FromJson(MiniJson.Obj(MiniJson.Parse(MiniJson.Serialize(new EyeConfig { PostponeMinutes = 7 }.ToJson()))));
        Check("eye: config json round trip", j.PostponeMinutes == 7 && j.LongBreakDuration == 300);
        Check("eye: countdown format", BreakScheduler.FormatCountdown(125.7) == "02:05");
    }

    // ── Face maths ──────────────────────────────────────────────────────
    static void Faces()
    {
        int padW = FaceMath.PadTo32(640), padH = FaceMath.PadTo32(360);
        Check("face: pad to 32", padW == 640 && padH == 384);

        var cls = new float[3][]; var obj = new float[3][]; var bbox = new float[3][]; var kps = new float[3][];
        for (int s = 0; s < 3; s++)
        {
            int n = (padW / FaceMath.Strides[s]) * (padH / FaceMath.Strides[s]);
            cls[s] = new float[n]; obj[s] = new float[n]; bbox[s] = new float[n * 4]; kps[s] = new float[n * 10];
        }
        // one face at stride 16, cell (r=10, c=20): centre (20.5*16, 10.5*16) = (328, 168), size 16·e^2
        int cols16 = padW / 16, idx = 10 * cols16 + 20;
        cls[1][idx] = 0.9f; obj[1][idx] = 0.9f;
        bbox[1][idx * 4 + 0] = 0.5f; bbox[1][idx * 4 + 1] = 0.5f;
        bbox[1][idx * 4 + 2] = 2f; bbox[1][idx * 4 + 3] = 2f;
        kps[1][idx * 10 + 0] = 0.25f; kps[1][idx * 10 + 1] = -0.25f;
        // a weaker duplicate next to it (should be removed by NMS) and a low-score cell
        int idx2 = 10 * cols16 + 21;
        cls[1][idx2] = 0.7f; obj[1][idx2] = 0.7f; bbox[1][idx2 * 4 + 0] = -0.5f; bbox[1][idx2 * 4 + 1] = 0.5f;
        bbox[1][idx2 * 4 + 2] = 2f; bbox[1][idx2 * 4 + 3] = 2f;
        cls[0][5] = 0.3f; obj[0][5] = 0.3f;

        var faces = FaceMath.DecodeYuNet(cls, obj, bbox, kps, padW, padH, 0.6f, 0.3f, 5);
        float w = (float)(Math.Exp(2) * 16);
        Check("face: one face after NMS", faces.Count == 1);
        Check("face: score", Math.Abs(faces[0].Score - 0.9f) < 1e-5);
        Check("face: box", Math.Abs(faces[0].X - (328 - w / 2)) < 0.01 && Math.Abs(faces[0].W - w) < 0.01 &&
                           Math.Abs(faces[0].Y - (168 - w / 2)) < 0.01);
        Check("face: landmark", Math.Abs(faces[0].Landmarks[0] - 20.25f * 16) < 0.01 && Math.Abs(faces[0].Landmarks[1] - 9.75f * 16) < 0.01);

        // similarity: dst = 0.5·R(30°)·src + (10, -4)  → recover exactly
        double ang = Math.PI / 6, sc = 0.5;
        float[] src = { 100, 120, 160, 118, 130, 150, 108, 180, 152, 178 };
        float[] dst = new float[10];
        for (int k = 0; k < 5; k++)
        {
            double x = src[2 * k], y = src[2 * k + 1];
            dst[2 * k] = (float)(sc * (Math.Cos(ang) * x - Math.Sin(ang) * y) + 10);
            dst[2 * k + 1] = (float)(sc * (Math.Sin(ang) * x + Math.Cos(ang) * y) - 4);
        }
        var m = FaceMath.SimilarityTransform(src, dst);
        Check("face: similarity transform recovered",
            Math.Abs(m[0] - sc * Math.Cos(ang)) < 1e-4 && Math.Abs(m[3] - sc * Math.Sin(ang)) < 1e-4 &&
            Math.Abs(m[2] - 10) < 1e-3 && Math.Abs(m[5] + 4) < 1e-3);

        var e = FaceMath.Normalize(new float[] { 3, 4 });
        Check("face: normalize", Math.Abs(e[0] - 0.6) < 1e-6 && Math.Abs(e[1] - 0.8) < 1e-6);
        Check("face: cosine distance", Math.Abs(FaceMath.MinCosineDistance(e, new List<float[]> { new float[] { 0, 1 }, e })) < 1e-6);

        string reason;
        Check("face: dark frame unusable", !FaceMath.AssessQuality(12, 20, out reason) && reason.StartsWith("Too dark"));
        Check("face: covered frame unusable", !FaceMath.AssessQuality(100, 3, out reason) && reason.Contains("covered"));
        Check("face: normal frame ok", FaceMath.AssessQuality(110, 40, out reason));
        var lut = FaceMath.GammaLut(0.6);
        Check("face: gamma brightens", lut[0] == 0 && lut[255] == 255 && lut[64] > 64);

        var c1 = FaceMath.Clock12h(new DateTime(2026, 10, 14, 15, 2, 0));
        var c2 = FaceMath.Clock12h(new DateTime(2026, 10, 14, 0, 5, 0));
        var c3 = FaceMath.Clock12h(new DateTime(2026, 10, 14, 12, 0, 0));
        Check("clock: 12h format", c1[0] == "3:02" && c1[1] == "PM" && c1[2] == "Wednesday, 14 October"
                                   && c2[0] == "12:05" && c2[1] == "AM" && c3[0] == "12:00" && c3[1] == "PM");
    }

    // ── Shortcut + launch rules ─────────────────────────────────────────
    static void Rules()
    {
        int ALT = ShortcutRules.LLKHF_ALTDOWN;
        Check("keys: Win blocked", ShortcutRules.ShouldBlock(0x5B, 0, false) && ShortcutRules.ShouldBlock(0x5C, 0, false));
        Check("keys: Alt+Tab/F4/Esc blocked", ShortcutRules.ShouldBlock(0x09, ALT, false) &&
              ShortcutRules.ShouldBlock(0x73, ALT, false) && ShortcutRules.ShouldBlock(0x1B, ALT, false));
        Check("keys: Ctrl+Esc blocked", ShortcutRules.ShouldBlock(0x1B, 0, true));
        bool normal = false;
        foreach (int vk in new[] { 0x41, 0x09, 0x1B, 0x73, 0x0D }) normal |= ShortcutRules.ShouldBlock(vk, 0, false);
        Check("keys: normal typing passes", !normal);

        string dir = Path.Combine(Path.GetTempPath(), "dsm test");
        string exe = Path.Combine(dir, "app.exe");
        var p = LaunchPlan.For("\"" + exe + "\"", "--min", null);
        Check("launch: exe via shell in own folder", p.UseShellExecute && p.FileName == exe && p.Arguments == "--min"
                                                     && p.WorkingDirectory == Path.GetDirectoryName(Path.GetFullPath(exe)));
        p = LaunchPlan.For(Path.Combine(dir, "s.ps1"), "", null);
        Check("launch: ps1 via powershell", p.FileName == "powershell.exe" && p.Arguments.Contains("-File \"") && !p.UseShellExecute);
        p = LaunchPlan.For(Path.Combine(dir, "x.py"), "a b", @"C:\Py\pythonw.exe");
        Check("launch: py via pythonw", p.FileName == @"C:\Py\pythonw.exe" && p.Arguments.EndsWith("\" a b"));
        p = LaunchPlan.For(Path.Combine(dir, "Spotify.lnk"), "", null);
        Check("launch: shortcut via shell", p.UseShellExecute);
    }

    // ── Run Manager: commands, StartupApproved, task XML ─────────────────
    static void Startup()
    {
        Func<string, bool> none = _ => false;
        var a = CommandLine.Split("\"C:\\Program Files\\App\\app.exe\" --tray", none);
        Check("cmd: quoted path", a.Program == @"C:\Program Files\App\app.exe" && a.Args == "--tray");
        a = CommandLine.Split(@"C:\Program Files\App\app.exe -min", none);
        Check("cmd: unquoted path with spaces", a.Program == @"C:\Program Files\App\app.exe" && a.Args == "-min");
        a = CommandLine.Split(@"C:\Tools\My App\run.bat", p => p == @"C:\Tools\My App\run.bat");
        Check("cmd: existing file wins", a.Program == @"C:\Tools\My App\run.bat" && a.Args == "");
        a = CommandLine.Split("rundll32.exe shell32.dll,Control_RunDLL", none);
        Check("cmd: rundll32 + args", a.Program == "rundll32.exe" && a.Args == "shell32.dll,Control_RunDLL");
        a = CommandLine.Split("  ", none);
        Check("cmd: empty", a.Program == "" && a.Args == "");
        Check("cmd: join quotes spaces", CommandLine.Join(@"C:\A B\x.exe", "-q") == "\"C:\\A B\\x.exe\" -q"
                                         && CommandLine.Join(@"C:\x.exe", "") == @"C:\x.exe");

        Check("approved: missing = enabled", StartupApproved.IsEnabled(null));
        Check("approved: 02/06 enabled, 03/07 disabled",
              StartupApproved.IsEnabled(new byte[] { 2, 0, 0, 0 }) && StartupApproved.IsEnabled(new byte[] { 6 }) &&
              !StartupApproved.IsEnabled(new byte[] { 3 }) && !StartupApproved.IsEnabled(new byte[] { 7 }));
        var when = new DateTime(2026, 11, 27, 5, 0, 0, DateTimeKind.Utc);
        var off = StartupApproved.Make(false, when);
        Check("approved: make disabled", off.Length == 12 && off[0] == 3 && !StartupApproved.IsEnabled(off)
                                         && StartupApproved.DisabledAt(off).Value.ToUniversalTime() == when);
        var on = StartupApproved.Make(true, when);
        Check("approved: make enabled", on[0] == 2 && StartupApproved.IsEnabled(on) && StartupApproved.DisabledAt(on) == null);

        string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                     "<RegistrationInfo><Author>me</Author><Description>Updater</Description></RegistrationInfo>" +
                     "<Triggers><LogonTrigger><Enabled>true</Enabled></LogonTrigger><TimeTrigger><StartBoundary>2026-01-01T00:00:00</StartBoundary></TimeTrigger></Triggers>" +
                     "<Actions Context=\"Author\"><Exec><Command>\"C:\\App\\up.exe\"</Command><Arguments>/silent</Arguments></Exec></Actions></Task>";
        var t = TaskXml.Parse(xml);
        Check("task: logon trigger + exec", t != null && t.OnLogon && !t.OnBoot && t.Command == @"C:\App\up.exe"
                                            && t.Arguments == "/silent" && t.Author == "me" && t.Triggers == "At log on");
        Check("task: disabled logon trigger ignored", TaskXml.Parse(xml.Replace("<Enabled>true</Enabled>", "<Enabled>false</Enabled>")) == null);
        Check("task: time-only task ignored", TaskXml.Parse(xml.Replace("<LogonTrigger><Enabled>true</Enabled></LogonTrigger>", "")) == null);
        var b = TaskXml.Parse(xml.Replace("LogonTrigger", "BootTrigger").Replace("<Exec><Command>\"C:\\App\\up.exe\"</Command><Arguments>/silent</Arguments></Exec>",
                                          "<ComHandler><ClassId>{1}</ClassId></ComHandler>"));
        Check("task: boot trigger + COM handler", b != null && b.OnBoot && !b.HasExec && b.Command == "(COM handler)");
        Check("task: bad xml", TaskXml.Parse("<oops") == null);
    }

    // ── EyeGuardian sound sets ───────────────────────────────────────────
    static void Sounds()
    {
        var wav = ToneSynth.RenderWav(Timbre.Chime, SoundSets.Find("chime").Unlock);
        string riff = System.Text.Encoding.ASCII.GetString(wav, 0, 4), wave = System.Text.Encoding.ASCII.GetString(wav, 8, 4);
        int dataLen = BitConverter.ToInt32(wav, 40);
        Check("wav: header + size", riff == "RIFF" && wave == "WAVE" && BitConverter.ToInt32(wav, 24) == ToneSynth.Rate
                                    && dataLen == wav.Length - 44 && BitConverter.ToInt32(wav, 4) == wav.Length - 8);
        int peak = 0;
        for (int i = 44; i + 1 < wav.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(wav, i)));
        Check("wav: normalised to a quiet level", peak > 7000 && peak < 9500);
        Check("wav: starts silent (no click)", Math.Abs((int)BitConverter.ToInt16(wav, 44)) < 50);
        bool allOk = true;
        foreach (var set in SoundSets.All)
            foreach (SoundKind k in Enum.GetValues(typeof(SoundKind)))
                if (set.Get(k) == null || set.Get(k).Length == 0 || (!set.UsesBeep && ToneSynth.RenderWav(set.Timbre, set.Get(k)).Length <= 44)) allOk = false;
        Check("sets: every set has alert/lock/unlock", allOk && SoundSets.All.Length >= 5);
        Check("sets: unknown id falls back", SoundSets.Find("nope").Id == SoundSets.Default && SoundSets.Find("MARIMBA").Id == "marimba");
        var c = EyeConfig.FromJson(new EyeConfig { SoundSet = "glass" }.ToJson());
        Check("config: sound set round-trip", c.SoundSet == "glass" && EyeConfig.FromJson(new System.Collections.Generic.Dictionary<string, object>()).SoundSet == "chime");
    }
}
