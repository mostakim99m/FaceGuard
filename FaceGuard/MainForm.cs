// FaceGuard main window: top bar, sidebar, Dashboard / Settings / Event Log pages,
// tray icon, and the lock / unlock flow.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Suite.Core;
using Suite.Shared;

namespace FaceGuard
{
    sealed class MainForm : DarkForm
    {
        public const string Version = "4.0";
        const string StartupName = "FaceGuard";

        FgSettings settings;
        readonly FaceEngine engine;
        MonitorWorker monitor;
        PreviewWorker preview;
        readonly LockScreen lockScreen;
        readonly Timer osLockTimer = new Timer();
        readonly NotifyIcon tray;
        readonly Icon appIcon;
        Process watchdog;
        bool locked, previewPaused, registering, quitting;
        volatile bool previewWanted;
        int currentTab;

        // UI
        Label badgeMon, badgeLock, detStatus, detReason;
        PictureBox ownerImg, camView;
        Button monBtn, feedBtn;
        readonly Panel[] pages = new Panel[3];
        readonly Button[] tabButtons = new Button[3];
        RichTextBox log;
        readonly Dictionary<string, Label> cards = new Dictionary<string, Label>();
        ToolStripMenuItem trayMon;
        TrayMenu trayMenu;
        SettingsPage settingsPage;

        public MainForm(bool startHidden) : base(Palette.Dark)
        {
            settings = FgSettings.Load();
            engine = new FaceEngine();
            appIcon = AppIcons.ToIcon(AppIcons.Shield(64));

            Text = "FaceGuard Pro " + Version;
            Icon = appIcon;
            MinimumSize = new Size(900, 560);
            ClientSize = new Size(1080, 640);

            BuildUi();

            lockScreen = new LockScreen(() => settings);
            lockScreen.PasswordAccepted += () => DoUnlock(true);
            lockScreen.Log = Log;

            osLockTimer.Tick += (s, e) =>
            {
                osLockTimer.Stop();
                if (!locked) return;
                Log("Overlay timeout — triggering Windows lock.");
                lockScreen.SetDeadline(Clock.Now);
                Win32.LockWindows();
            };

            tray = new NotifyIcon { Icon = appIcon, Text = "FaceGuard Pro", Visible = true };
            tray.ContextMenuStrip = BuildTrayMenu();
            tray.DoubleClick += (s, e) => ShowFromTray();

            FinishLayout();

            Log($"FaceGuard Pro {Version} started  ·  data: {Paths.AppDir}");
            if (engine.LoadError != null) Log("⚠  Could not load models: " + engine.LoadError);
            else if (!engine.Ready) Log("⚠  Models not found — restart FaceGuard to download them.");
            if (engine.HasOwner) Log($"Owner profile loaded — {engine.ShotCount} reference shot(s).");
            else Log("No registered face. Click '📸 Register Face' to begin.");
            RefreshOwnerImage();

            if (startHidden)
            {
                WindowState = FormWindowState.Minimized;
                ShowInTaskbar = false;
            }
        }

        // ── layout ───────────────────────────────────────────────────────
        void BuildUi()
        {
            // top bar
            var top = new Panel { Dock = DockStyle.Top, Height = 60, BackColor = P.Surface, Padding = new Padding(24, 0, 24, 0) };
            var logo = Ui.Label("🛡  FaceGuard Pro", P.Accent, 13.5f, FontStyle.Bold);
            logo.Location = new Point(24, 17);
            var ver = Ui.Label($"v{Version}  ·  YuNet + SFace  ·  DPAPI encrypted", P.Faint, 8.5f);
            ver.Location = new Point(210, 23);
            badgeLock = Ui.Label("🔓 UNLOCKED", P.Green, 8.5f, FontStyle.Bold);
            badgeMon = Ui.Label("● STOPPED", P.Faint, 8.5f, FontStyle.Bold);
            var badges = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Color.Transparent,
                                               Padding = new Padding(0, 22, 0, 0) };
            badgeMon.Margin = new Padding(0, 0, 16, 0);
            badges.Controls.Add(badgeMon);
            badges.Controls.Add(badgeLock);
            top.Controls.Add(badges);
            top.Controls.Add(logo);
            top.Controls.Add(ver);

            // sidebar
            var side = new FlowLayoutPanel
            {
                Dock = DockStyle.Left, Width = 222, BackColor = P.Surface, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Padding = new Padding(16, 20, 16, 16), AutoScroll = true,
            };
            side.Controls.Add(Section("REGISTERED OWNER"));
            ownerImg = new PictureBox { Size = new Size(190, 152), BackColor = P.Bg, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 4, 0, 14) };
            side.Controls.Add(ownerImg);
            side.Controls.Add(Section("QUICK ACTIONS"));
            var reg = SideButton("📸  Register Face", Color.White, P.AccentStrong);
            reg.Click += (s, e) => RegisterFace();
            monBtn = SideButton("▶  Start Monitoring", Color.White, P.GreenStrong);
            monBtn.Click += (s, e) => ToggleMonitoring();
            var lockBtn = SideButton("🔒  Lock Now", Color.White, P.RedStrong);
            lockBtn.Click += (s, e) => DoLock("Manual lock");
            feedBtn = SideButton("⏸  Pause Feed", P.Text, P.Surface2);
            feedBtn.Click += (s, e) => TogglePreviewFeed();
            side.Controls.AddRange(new Control[] { reg, monBtn, lockBtn, feedBtn });
            var sec = Section("DETECTION STATUS");
            sec.Margin = new Padding(0, 12, 0, 4);
            side.Controls.Add(sec);
            detStatus = Ui.Label("—", ColorTranslator.FromHtml("#c9d1d9"), 9.5f);
            detStatus.MaximumSize = new Size(190, 0);
            detReason = Ui.Label("—", P.Accent, 8.5f);
            detReason.MaximumSize = new Size(190, 0);
            side.Controls.Add(detStatus);
            side.Controls.Add(detReason);

            // content
            var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 16) };
            var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false };
            string[] names = { "Dashboard", "Settings", "Event Log" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var b = Ui.Button(P, names[i], P.Muted, P.Bg);
                b.Font = Fonts.Ui(10f);
                b.Margin = new Padding(0, 0, 6, 0);
                b.Click += (s, e) => SelectTab(idx);
                tabButtons[i] = b;
                tabs.Controls.Add(b);
            }
            var pageHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0) };
            pages[0] = BuildDashboard();
            settingsPage = new SettingsPage(P, settings, SaveSettings);
            pages[1] = settingsPage;
            pages[2] = BuildLogPage();
            foreach (var p in pages) { p.Dock = DockStyle.Fill; pageHost.Controls.Add(p); }
            content.Controls.Add(pageHost);
            content.Controls.Add(tabs);
            pageHost.BringToFront();

            Controls.Add(content);
            Controls.Add(side);
            Controls.Add(top);
            content.BringToFront();
            SelectTab(0);
        }

        Label Section(string text)
        {
            var l = Ui.Label(text, P.Faint, 7.5f, FontStyle.Bold);
            l.Margin = new Padding(0, 0, 0, 4);
            return l;
        }

        Button SideButton(string text, Color fg, Color bg)
        {
            var b = Ui.Button(P, text, fg, bg);
            b.AutoSize = false;
            b.Size = new Size(190, 36);
            b.TextAlign = ContentAlignment.MiddleLeft;
            b.Margin = new Padding(0, 0, 0, 8);
            return b;
        }

        Panel BuildDashboard()
        {
            var page = new Panel();
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var feedPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 16, 0) };
            var feedTitle = Ui.Label("LIVE CAMERA FEED", P.Muted, 8f, FontStyle.Bold);
            feedTitle.Dock = DockStyle.Top;
            camView = new PictureBox { Dock = DockStyle.Fill, BackColor = Color.FromArgb(10, 10, 15), SizeMode = PictureBoxSizeMode.Zoom };
            camView.Paint += (s, e) =>
            {
                if (camView.Image != null || string.IsNullOrEmpty(camView.Tag as string)) return;
                using (var f = Fonts.Ui(11f)) using (var b = new SolidBrush(P.Faint))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    e.Graphics.DrawString((string)camView.Tag, f, b, camView.ClientRectangle, fmt);
            };
            var legend = new Label
            {
                Dock = DockStyle.Bottom, Height = 22, ForeColor = P.Muted, Font = Fonts.Ui(8.5f),
                Text = "■ green = you     ■ red = stranger     ■ amber = unsure",
            };
            feedPanel.Controls.Add(camView);
            feedPanel.Controls.Add(legend);
            feedPanel.Controls.Add(feedTitle);
            camView.BringToFront();

            var stats = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            foreach (var (key, title, value, color) in new[]
            {
                ("monitor", "MONITOR", "Stopped", P.Faint), ("lock", "LOCK STATE", "Unlocked 🔓", P.Green),
                ("camera", "CAMERA", "Off", P.Faint), ("faces", "FACES IN FRAME", "0", P.Accent),
                ("dist", "BEST DISTANCE", "—", P.Yellow), ("bright", "BRIGHTNESS", "—", P.Muted),
            })
            {
                var card = new Panel { Size = new Size(200, 62), BackColor = P.Surface, Margin = new Padding(0, 0, 0, 10), Padding = new Padding(14, 8, 8, 8) };
                var t = Ui.Label(title, P.Faint, 7.5f, FontStyle.Bold);
                t.Location = new Point(14, 9);
                var v = Ui.Label(value, color, 12.5f, FontStyle.Bold);
                v.Location = new Point(14, 28);
                card.Controls.Add(t);
                card.Controls.Add(v);
                cards[key] = v;
                stats.Controls.Add(card);
            }
            grid.Controls.Add(feedPanel, 0, 0);
            grid.Controls.Add(stats, 1, 0);
            page.Controls.Add(grid);
            return page;
        }

        void SetCard(string key, string text, Color color)
        {
            cards[key].Text = text;
            cards[key].ForeColor = color;
        }

        Panel BuildLogPage()
        {
            var page = new Panel();
            log = new RichTextBox
            {
                Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.FromArgb(10, 10, 15), ForeColor = P.Muted,
                BorderStyle = BorderStyle.None, Font = Fonts.Mono(9f),
            };
            var clear = Ui.Button(P, "Clear Log", P.Text, P.Surface2);
            clear.Dock = DockStyle.Bottom;
            clear.AutoSize = false;
            clear.Height = 32;
            clear.Click += (s, e) => log.Clear();
            page.Controls.Add(log);
            page.Controls.Add(clear);
            log.BringToFront();
            return page;
        }

        void SelectTab(int idx)
        {
            currentTab = idx;
            for (int i = 0; i < 3; i++)
            {
                pages[i].Visible = i == idx;
                tabButtons[i].ForeColor = i == idx ? P.Accent : P.Muted;
                tabButtons[i].Font = Fonts.Ui(10f, i == idx ? FontStyle.Bold : FontStyle.Regular);
            }
            UpdatePreviewState();
        }

        ContextMenuStrip BuildTrayMenu()
        {
            trayMenu = new TrayMenu(P);
            trayMenu.Add("Show Window", "window", P.Accent, ShowFromTray);
            trayMenu.Add("Lock Now", "lock", P.Yellow, () => DoLock("Manual lock"));
            trayMenu.Separator();
            trayMon = trayMenu.Add("Start Monitoring", "play", P.Green, ToggleMonitoring);
            trayMenu.Separator();
            trayMenu.Add("About", "info", P.Accent, () => DarkMessage.Show(Visible ? this : null, P, "About FaceGuard Pro",
                $"FaceGuard Pro {Version}\nYuNet + SFace · native Windows build\n\nDeveloped by Mostakim Alam", AppIcons.Shield(96)));
            trayMenu.Add("Quit", "close", P.Red, Quit);
            return trayMenu.Strip;
        }

        // ── window events ────────────────────────────────────────────────
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var t = new Timer { Interval = 400 };
            t.Tick += (s, a) => { t.Stop(); t.Dispose(); StartupChecks(); };
            t.Start();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && ShowInTaskbar == false) Hide();
            UpdatePreviewState();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            UpdatePreviewState();
        }

        void ShowFromTray()
        {
            ShowInTaskbar = true;
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            UpdatePreviewState();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (quitting) { base.OnFormClosing(e); return; }
            e.Cancel = true;
            if (settings.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
            {
                Hide();
                UpdatePreviewState();
                tray.ShowBalloonTip(2000, "FaceGuard Pro", "Running in the tray. Double-click to restore.", ToolTipIcon.Info);
            }
            else if (e.CloseReason == CloseReason.UserClosing) Quit();
            else { quitting = true; Shutdown(); Application.Exit(); }   // Windows shutdown / logoff
        }

        void Quit()
        {
            if (locked) return;
            if (!AdminDialog.Confirm(Visible ? this : null, settings.AdminPassword, "Admin Auth — Exit FaceGuard")) return;
            quitting = true;
            Shutdown();
            Application.Exit();
        }

        void Shutdown()
        {
            KeyboardBlocker.Stop();
            LockFlag.Set(false);
            StopWatchdog();
            OverlayGuard.Release("FaceGuard");
            StopMonitoring();
            StopPreview();
            tray.Visible = false;
        }

        // ── startup ──────────────────────────────────────────────────────
        void StartupChecks()
        {
            bool weakU = PasswordHash.Verify(FgSettings.DefaultUnlockPw, settings.FallbackPassword);
            bool weakA = PasswordHash.Verify(FgSettings.DefaultAdminPw, settings.AdminPassword);
            if (weakU || weakA)
            {
                using (var d = new PasswordSetupDialog(weakU, weakA))
                {
                    if (d.ShowDialog() == DialogResult.OK)
                    {
                        var s2 = settings.Clone();
                        if (d.Values.TryGetValue("fallback_password", out var u)) s2.FallbackPassword = u;
                        if (d.Values.TryGetValue("admin_password", out var a)) s2.AdminPassword = a;
                        s2.Save();
                        settings = s2;
                        settingsPage.Reset(settings);
                        Log("Passwords updated.");
                    }
                    else Log("⚠  Default passwords are still in use — change them in Settings.");
                }
            }

            // keep the startup entry pointing at this exe (also replaces the Python one)
            if (settings.RunOnStartup)
            {
                string cmd = StartupRegistry.CommandFor(Application.ExecutablePath);
                if (StartupRegistry.Get(StartupName) != cmd) StartupRegistry.Set(StartupName, cmd);
            }

            if (engine.HasOwner && settings.EmbedVersionSaved != FgSettings.EmbedVersion)
            {
                Log("⚠  Face profile is from an older version — please re-register.");
                DarkMessage.Show(Visible ? this : null, P, "Please re-register",
                    "Your saved face profile was made with an older version, so recognition may be less reliable.\n\nPlease click '📸 Register Face' once to re-register.");
            }

            if (settings.AutoStartMonitor) StartMonitoring();
        }

        // ── preview ──────────────────────────────────────────────────────
        void SetPlaceholder(string text)
        {
            var old = camView.Image;
            camView.Image = null;
            old?.Dispose();
            camView.Tag = text;
            camView.Invalidate();
        }

        void UpdatePreviewState()
        {
            if (camView == null) return;
            bool dashboardVisible = Visible && WindowState != FormWindowState.Minimized && currentTab == 0;
            bool want = dashboardVisible && !previewPaused && !registering;
            previewWanted = want;
            bool monitorRunning = monitor != null && monitor.IsRunning;
            bool own = want && !monitorRunning && engine.Ready;

            if (own && preview == null) StartPreview();
            else if (!own && preview != null) StopPreview();

            if (registering) SetPlaceholder("📷  Camera in use\nRegistration wizard is open");
            else if (previewPaused) SetPlaceholder("⏸  Feed paused\nClick 'Resume Feed' to see the live view");
            else if (!dashboardVisible) SetPlaceholder("📷  Feed hidden");
            else if (!engine.Ready) SetPlaceholder("⚠  Models not loaded");
            else if (camView.Image == null) SetPlaceholder("Starting camera…");
        }

        void StartPreview()
        {
            preview = new PreviewWorker(engine, settings.CameraIndex);
            preview.Frame = OnFrame;
            preview.FaceCount = n => SafeInvoke(() => SetCard("faces", n.ToString(), P.Accent));
            preview.CameraState = on => SafeInvoke(() => SetCard("camera", on ? "On (preview)" : "Off", on ? P.Green : P.Faint));
            var mine = preview;
            preview.Failed = () => SafeInvoke(() =>
            {
                if (preview == mine) preview = null;
                SetPlaceholder("⚠  Camera not available\nCheck the camera index in Settings");
            });
            preview.Start();
        }

        void StopPreview()
        {
            var p = preview;
            preview = null;
            p?.Stop();
        }

        void OnFrame(FrameItems items)
        {
            if (!previewWanted) { items.Image?.Dispose(); return; }
            FaceDraw.Draw(items);
            SafeInvoke(() =>
            {
                if (!previewWanted) { items.Image.Dispose(); return; }
                var old = camView.Image;
                camView.Image = items.Image;
                old?.Dispose();
            });
        }

        void TogglePreviewFeed()
        {
            previewPaused = !previewPaused;
            feedBtn.Text = previewPaused ? "▶  Resume Feed" : "⏸  Pause Feed";
            Ui.Restyle(feedBtn, previewPaused ? Color.White : P.Text, previewPaused ? P.GreenStrong : P.Surface2);
            UpdatePreviewState();
        }

        void SafeInvoke(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        // ── registration ─────────────────────────────────────────────────
        void RegisterFace()
        {
            if (registering) return;
            if (!engine.Ready)
            {
                DarkMessage.Show(this, P, "Models Not Found", "YuNet / SFace models are not available.\n\nRestart FaceGuard — it will download them (~38 MB).");
                return;
            }
            if (engine.HasOwner && !AdminDialog.Confirm(this, settings.AdminPassword, "Admin Auth — Re-register Face")) return;
            if (!DarkMessage.Ask(this, P, "Register Face",
                "FaceGuard will capture 5 shots of your face.\n\n• Only you should be in front of the camera\n• Slightly vary your angle between shots\n• Use your normal working light\n\nReady?"))
                return;

            bool wasRunning = monitor != null && monitor.IsRunning;
            if (wasRunning) StopMonitoring();
            registering = true;
            UpdatePreviewState();
            StopPreview();
            SetCard("camera", "On (register)", P.Green);
            try
            {
                using (var d = new RegisterDialog(engine, settings.CameraIndex))
                {
                    if (d.ShowDialog(this) == DialogResult.OK && d.Embeddings.Count >= 5)
                    {
                        engine.SaveEmbeddings(d.Embeddings, d.Cover, d.Light);
                        var s2 = settings.Clone();
                        s2.EmbedVersionSaved = FgSettings.EmbedVersion;
                        s2.Save();
                        settings = s2;
                        Log("Face registered with 5 shots ✓");
                        RefreshOwnerImage();
                        DarkMessage.Show(this, P, "Registered", "Face registered successfully ✓");
                    }
                    else Log("Registration cancelled.");
                    d.Cover?.Dispose();
                }
            }
            finally
            {
                registering = false;
                SetCard("camera", "Off", P.Faint);
                UpdatePreviewState();
                if (wasRunning) StartMonitoring();
            }
        }

        void RefreshOwnerImage()
        {
            var old = ownerImg.Image;
            ownerImg.Image = null;
            old?.Dispose();
            try
            {
                if (File.Exists(Paths.OwnerImageFile))
                    using (var ms = new MemoryStream(File.ReadAllBytes(Paths.OwnerImageFile)))
                        ownerImg.Image = new Bitmap(ms);
            }
            catch { }
        }

        // ── settings ─────────────────────────────────────────────────────
        bool SaveSettings(FgSettings updated)
        {
            if (!AdminDialog.Confirm(this, settings.AdminPassword)) return false;
            var old = settings;
            updated.Save();
            settings = updated;
            if (updated.RunOnStartup != old.RunOnStartup || updated.RunOnStartup)
            {
                bool ok = StartupRegistry.Set(StartupName, updated.RunOnStartup ? StartupRegistry.CommandFor(Application.ExecutablePath) : null);
                if (updated.RunOnStartup != old.RunOnStartup)
                    Log(ok ? $"Windows startup {(updated.RunOnStartup ? "enabled" : "disabled")}." : "⚠  Could not modify the startup registry.");
            }
            lockScreen.ApplyStyle(updated.LockStyle);
            if (updated.CameraIndex != old.CameraIndex && preview != null) { StopPreview(); UpdatePreviewState(); }
            Log("Settings saved.");
            DarkMessage.Show(this, P, "Saved", "Settings saved successfully.");
            return true;
        }

        // ── monitoring ───────────────────────────────────────────────────
        void ToggleMonitoring()
        {
            if (monitor != null && monitor.IsRunning) StopMonitoring(); else StartMonitoring();
        }

        void StartMonitoring()
        {
            if (!engine.Ready)
            {
                DarkMessage.Show(Visible ? this : null, P, "Models Not Found", "YuNet / SFace models are not available.\n\nRestart FaceGuard to download them.");
                return;
            }
            if (!engine.HasOwner)
            {
                DarkMessage.Show(Visible ? this : null, P, "No Face", "Register the owner's face first.");
                return;
            }
            if (monitor != null && monitor.IsRunning) return;

            StopPreview();   // free the camera first
            monitor = new MonitorWorker(engine, () => settings, () => previewWanted);
            monitor.Status = (st, rs) => SafeInvoke(() => OnStatus(st, rs));
            monitor.Stats = (n, d, b) => SafeInvoke(() => OnStats(n, d, b));
            monitor.CameraState = on => SafeInvoke(() => SetCard("camera", on ? "On" : "Off", on ? P.Green : P.Faint));
            monitor.Frame = OnFrame;
            monitor.LockRequested = r => SafeInvoke(() => DoLock(r));
            monitor.UnlockRequested = () => SafeInvoke(() => DoUnlock(false));
            monitor.Log = m => SafeInvoke(() => Log(m));
            if (locked) monitor.SetLocked(true);
            monitor.Start();
            UpdatePreviewState();

            badgeMon.Text = "● RUNNING";
            badgeMon.ForeColor = P.Green;
            SetCard("monitor", "Running ✓", P.Green);
            trayMon.Text = "Stop Monitoring";
            trayMenu.SetIcon(trayMon, "stop", P.Red);
            monBtn.Text = "⏹  Stop Monitoring";
            Ui.Restyle(monBtn, Color.White, P.RedStrong);
        }

        void StopMonitoring()
        {
            var m = monitor;
            monitor = null;
            m?.Stop();
            if (badgeMon == null) return;
            badgeMon.Text = "● STOPPED";
            badgeMon.ForeColor = P.Faint;
            SetCard("monitor", "Stopped", P.Faint);
            SetCard("camera", "Off", P.Faint);
            trayMon.Text = "Start Monitoring";
            trayMenu.SetIcon(trayMon, "play", P.Green);
            monBtn.Text = "▶  Start Monitoring";
            Ui.Restyle(monBtn, Color.White, P.GreenStrong);
            SetPlaceholder("");
            UpdatePreviewState();
        }

        void OnStatus(string status, string reason)
        {
            detStatus.Text = status;
            detReason.Text = reason;
            if (locked) lockScreen.UpdateStatus(status, reason);
        }

        void OnStats(int faces, double dist, double brightness)
        {
            SetCard("faces", faces.ToString(), P.Accent);
            SetCard("dist", double.IsNaN(dist) ? "—" : dist.ToString("0.000"), P.Yellow);
            string txt; Color col;
            if (brightness < 30) { txt = "dark"; col = P.Red; }
            else if (brightness < 70) { txt = "dim"; col = P.Yellow; }
            else if (brightness > 230) { txt = "too bright"; col = P.Red; }
            else { txt = "good"; col = P.Green; }
            SetCard("bright", $"{brightness:0} · {txt}", col);
        }

        // ── lock / unlock ────────────────────────────────────────────────
        void DoLock(string reason)
        {
            if (locked) return;
            locked = true;
            OverlayGuard.Acquire("FaceGuard");
            monitor?.SetLocked(true);
            if (settings.BlockInputOnLock) KeyboardBlocker.Start();
            LockFlag.Set(true);
            StartWatchdog();
            double? deadline = null;
            if (settings.OsLockAfterMin > 0)
            {
                osLockTimer.Interval = Math.Max(1000, (int)(settings.OsLockAfterMin * 60000));
                osLockTimer.Start();
                deadline = Clock.Now + settings.OsLockAfterMin * 60;
            }
            bool running = monitor != null && monitor.IsRunning;
            string kind = running ? LockScreen.Classify(reason) : "nomonitor";
            string cam = !running ? "" : settings.CameraMode == "continuous" ? "Camera on" : $"Checks every {settings.LockCheckInterval:0.#} s";
            lockScreen.ApplyStyle(settings.LockStyle);
            lockScreen.Prepare(kind, cam, deadline);
            badgeLock.Text = "🔒 LOCKED";
            badgeLock.ForeColor = P.Red;
            SetCard("lock", "Locked 🔒", P.Red);
            lockScreen.ShowLock();
            Log($"Screen locked — {reason}.");
        }

        void DoUnlock(bool manual)
        {
            if (!locked) return;
            locked = false;
            osLockTimer.Stop();
            LockFlag.Set(false);
            StopWatchdog();
            OverlayGuard.Release("FaceGuard");
            monitor?.SetLocked(false, manual);
            KeyboardBlocker.Stop();
            lockScreen.HideLock();
            badgeLock.Text = "🔓 UNLOCKED";
            badgeLock.ForeColor = P.Green;
            SetCard("lock", "Unlocked 🔓", P.Green);
            Log($"Unlocked {(manual ? "with password" : "by face match")}.");
        }

        /// <summary>Second copy of this exe that locks Windows if FaceGuard is killed while locked.</summary>
        void StartWatchdog()
        {
            StopWatchdog();
            try
            {
                int pid;
                using (var me = Process.GetCurrentProcess()) pid = me.Id;
                watchdog = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--watchdog " + pid)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
            }
            catch (Exception ex)
            {
                watchdog = null;
                Log("⚠  Watchdog could not start: " + ex.Message);
            }
        }

        void StopWatchdog()
        {
            var p = watchdog;
            watchdog = null;
            try { if (p != null && !p.HasExited) p.Kill(); } catch { }
            p?.Dispose();
        }

        // ── log ──────────────────────────────────────────────────────────
        void Log(string msg)
        {
            if (log == null || log.IsDisposed) return;
            log.SelectionStart = log.TextLength;
            log.SelectionColor = P.Faint;
            log.AppendText($"[{DateTime.Now:HH:mm:ss}] ");
            log.SelectionColor = msg.StartsWith("⚠") ? P.Yellow : P.Muted;
            log.AppendText(msg + "\n");
            log.ScrollToCaret();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                osLockTimer.Dispose();
                tray.Dispose();
                lockScreen.Dispose();
                engine.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
