// FaceGuard Settings tab (same options as the Python v4).
using System;
using System.Drawing;
using System.Windows.Forms;
using Suite.Core;
using Suite.Shared;

namespace FaceGuard
{
    sealed class SettingsPage : Panel
    {
        readonly Palette P;
        readonly Func<FgSettings, bool> save;
        FgSettings s;
        bool dirty, loading;

        ComboBox mode, lockStyle;
        NumericUpDown chk, lockChk, cam, tout, thresh, stranger, idleTrig, spot, osLock, darkIdle, darkT;
        TextBox fpw, apw;
        CheckBox extra, blockInp, autoMon, startup, tray, startMin;
        Button saveBtn;

        public SettingsPage(Palette p, FgSettings settings, Func<FgSettings, bool> save)
        {
            P = p;
            this.save = save;
            AutoScroll = true;
            BackColor = P.Bg;
            Build();
            Reset(settings);
        }

        NumericUpDown Num(decimal min, decimal max, decimal step, int decimals)
        {
            var n = new NumericUpDown { Minimum = min, Maximum = max, Increment = step, DecimalPlaces = decimals, Width = 110 };
            Ui.StyleInput(n, P);
            n.ValueChanged += (a, b) => MarkDirty();
            return n;
        }

        CheckBox Check(string text)
        {
            var c = new CheckBox { Text = text, ForeColor = ColorTranslator.FromHtml("#c9d1d9"), AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
            c.CheckedChanged += (a, b) => MarkDirty();
            return c;
        }

        static Label Lbl(string text, Color color) => new Label { Text = text, ForeColor = color, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) };

        Panel Group(string title, Control body)
        {
            var g = new Panel { Width = 760, BackColor = P.Bg, Margin = new Padding(0, 0, 0, 14), Padding = new Padding(16, 30, 16, 12) };
            var t = Ui.Label(title.ToUpperInvariant(), P.Muted, 8f, FontStyle.Bold);
            t.Location = new Point(14, 8);
            g.Controls.Add(t);
            body.Location = new Point(16, 30);
            g.Controls.Add(body);
            g.Height = body.PreferredSize.Height + 58;
            g.Paint += (a, e) => { using (var pen = new Pen(ColorTranslator.FromHtml("#21262d"))) e.Graphics.DrawRectangle(pen, 0, 0, g.Width - 1, g.Height - 1); };
            return g;
        }

        void Build()
        {
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Location = new Point(0, 0), BackColor = P.Bg };

            // ── Detection ──
            mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
            mode.Items.Add("Snapshot — camera mostly off (like v3)");
            mode.Items.Add("Continuous — fastest stranger lock");
            Ui.StyleInput(mode, P);
            mode.SelectedIndexChanged += (a, b) => { SyncMode(); MarkDirty(); };
            chk = Num(2, 60, 1, 0); lockChk = Num(1, 30, 0.5m, 1); cam = Num(0, 10, 1, 0); tout = Num(5, 300, 5, 0);
            thresh = Num(0.20m, 0.60m, 0.01m, 3); stranger = Num(0.40m, 0.95m, 0.01m, 3);
            idleTrig = Num(2, 60, 1, 0); spot = Num(15, 600, 15, 0); osLock = Num(0, 60, 0.5m, 1);
            darkIdle = Num(10, 600, 10, 0); darkT = Num(0, 120, 1, 0);

            var grid = new TableLayoutPanel { ColumnCount = 5, AutoSize = true, BackColor = P.Bg };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.Controls.Add(Lbl("Camera mode:", P.Text), 0, 0);
            grid.Controls.Add(mode, 1, 0);
            grid.SetColumnSpan(mode, 4);
            void Row(int r, string l1, Control c1, string l2, Control c2)
            {
                grid.Controls.Add(Lbl(l1, P.Text), 0, r);
                grid.Controls.Add(c1, 1, r);
                if (c2 != null) { grid.Controls.Add(Lbl(l2, P.Text), 3, r); grid.Controls.Add(c2, 4, r); }
            }
            Row(1, "Check every (snapshot), s:", chk, "Check while locked, s:", lockChk);
            Row(2, "Camera index:", cam, "Lock after absent, s:", tout);
            Row(3, "Owner match ≤ distance:", thresh, "Stranger ≥ distance:", stranger);
            Row(4, "Camera on after idle, s:", idleTrig, "Identity re-check every, s:", spot);
            Row(5, "Windows lock after, min (0 = off):", osLock, null, null);
            Row(6, "Dark: lock after no input, s:", darkIdle, "Dark: lock anyway after, min (0 = off):", darkT);
            var hint = new Label
            {
                AutoSize = true, MaximumSize = new Size(720, 0), ForeColor = P.Faint, Font = Fonts.Ui(8.5f), Margin = new Padding(0, 8, 0, 0),
                Text = "• Snapshot: every few seconds the camera opens, takes up to 3 quick frames and closes. Continuous: camera stays on while you are idle — a stranger is caught in about 1 s.\n" +
                       "• Both modes skip the camera while you are actively typing / using the mouse.\n" +
                       "• Distance: lower = more similar. Your own face usually scores 0.15–0.40, other people 0.65+. Watch 'Best Distance' on the Dashboard to tune.\n" +
                       "• Darkness: if the camera can't see anything, keyboard/mouse use counts as you being here (a covered camera looks the same as darkness).",
            };
            grid.Controls.Add(hint, 0, 7);
            grid.SetColumnSpan(hint, 5);
            flow.Controls.Add(Group("Detection", grid));

            // ── Security ──
            fpw = new TextBox { UseSystemPasswordChar = true, Width = 260 };
            apw = new TextBox { UseSystemPasswordChar = true, Width = 260 };
            Ui.StyleInput(fpw, P); Ui.StyleInput(apw, P);
            fpw.TextChanged += (a, b) => MarkDirty();
            apw.TextChanged += (a, b) => MarkDirty();
            var sec = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, BackColor = P.Bg };
            sec.Controls.Add(Lbl("New unlock password:", P.Text), 0, 0); sec.Controls.Add(fpw, 1, 0);
            sec.Controls.Add(Lbl("(leave blank to keep)", P.Faint), 2, 0);
            sec.Controls.Add(Lbl("New admin password:", P.Text), 0, 1); sec.Controls.Add(apw, 1, 1);
            sec.Controls.Add(Lbl("(leave blank to keep)", P.Faint), 2, 1);
            flow.Controls.Add(Group("Security", sec));

            // ── Behaviour ──
            var beh = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = P.Bg };
            extra = Check("Lock if a stranger appears even while I'm present");
            blockInp = Check("Block system shortcuts during lock (Win, Alt+Tab, Alt+F4, Ctrl+Esc)");
            autoMon = Check("Auto-start monitoring on launch");
            startup = Check("Run FaceGuard on Windows startup");
            tray = Check("Minimize to system tray on close");
            startMin = Check("Start minimized to tray");
            beh.Controls.AddRange(new Control[] { extra, blockInp, autoMon, startup, tray, startMin });
            lockStyle = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
            lockStyle.Items.Add("Smart — clock + status ring");
            lockStyle.Items.Add("Classic — card");
            Ui.StyleInput(lockStyle, P);
            lockStyle.SelectedIndexChanged += (a, b) => MarkDirty();
            var styleRow = new FlowLayoutPanel { AutoSize = true, BackColor = P.Bg, Margin = new Padding(0, 6, 0, 0) };
            styleRow.Controls.Add(Lbl("Lock screen style:", P.Text));
            styleRow.Controls.Add(lockStyle);
            beh.Controls.Add(styleRow);
            flow.Controls.Add(Group("Behavior", beh));

            // ── Buttons ──
            var buttons = new Panel { Width = 760, Height = 44, BackColor = P.Bg };
            var restore = Ui.Button(P, "↺  Restore Defaults", P.Text, P.Surface2);
            restore.Location = new Point(0, 4);
            restore.Click += (a, b) => RestoreDefaults();
            saveBtn = Ui.Button(P, "💾  Save Settings", Color.White, P.AccentStrong);
            saveBtn.Location = new Point(600, 4);
            saveBtn.Click += (a, b) => DoSave();
            buttons.Controls.Add(restore);
            buttons.Controls.Add(saveBtn);
            flow.Controls.Add(buttons);
            Controls.Add(flow);
        }

        void SyncMode()
        {
            bool snap = mode.SelectedIndex == 0;
            chk.Enabled = snap;
            lockChk.Enabled = snap;
        }

        static decimal Clamp(NumericUpDown n, double v) => Math.Max(n.Minimum, Math.Min(n.Maximum, (decimal)v));

        public void Reset(FgSettings settings)
        {
            s = settings;
            loading = true;
            mode.SelectedIndex = s.CameraMode == "continuous" ? 1 : 0;
            chk.Value = Clamp(chk, s.CheckInterval);
            lockChk.Value = Clamp(lockChk, s.LockCheckInterval);
            cam.Value = Clamp(cam, s.CameraIndex);
            tout.Value = Clamp(tout, s.MissingTimeout);
            thresh.Value = Clamp(thresh, s.DistanceThreshold);
            stranger.Value = Clamp(stranger, s.StrangerThreshold);
            idleTrig.Value = Clamp(idleTrig, s.IdleTrigger);
            spot.Value = Clamp(spot, s.SpotCheckInterval);
            osLock.Value = Clamp(osLock, s.OsLockAfterMin);
            darkIdle.Value = Clamp(darkIdle, s.DarkIdleTimeout);
            darkT.Value = Clamp(darkT, s.DarkTimeoutMin);
            extra.Checked = s.LockOnExtraFace;
            blockInp.Checked = s.BlockInputOnLock;
            autoMon.Checked = s.AutoStartMonitor;
            startup.Checked = s.RunOnStartup;
            tray.Checked = s.MinimizeToTray;
            startMin.Checked = s.StartMinimized;
            lockStyle.SelectedIndex = s.LockStyle == "classic" ? 1 : 0;
            fpw.Clear();
            apw.Clear();
            SyncMode();
            loading = false;
            SetDirty(false);
        }

        void MarkDirty() { if (!loading) SetDirty(true); }

        void SetDirty(bool d)
        {
            dirty = d;
            saveBtn.Text = d ? "💾  Save Settings  ●" : "💾  Save Settings";
            Ui.Restyle(saveBtn, Color.White, d ? ColorTranslator.FromHtml("#9e6a03") : P.AccentStrong);
        }

        void RestoreDefaults()
        {
            if (!DarkMessage.Ask(FindForm(), P, "Restore Defaults", "Reset all settings to their default values?\n\nPasswords will not be changed.", "Reset")) return;
            var d = new FgSettings { FallbackPassword = s.FallbackPassword, AdminPassword = s.AdminPassword, EmbedVersionSaved = s.EmbedVersionSaved };
            var keep = s;
            Reset(d);
            s = keep;
            SetDirty(true);
        }

        void DoSave()
        {
            if (stranger.Value <= thresh.Value + 0.05m)
            {
                DarkMessage.Show(FindForm(), P, "Check thresholds", "'Stranger' distance must be clearly higher than the owner-match distance (at least 0.05 more).");
                return;
            }
            foreach (var t in new[] { fpw, apw })
                if (t.Text.Length > 0 && t.Text.Length < PasswordSetupDialog.MinLen)
                {
                    DarkMessage.Show(FindForm(), P, "Password too short", $"Passwords must be at least {PasswordSetupDialog.MinLen} characters.");
                    return;
                }
            var n = s.Clone();
            n.CameraMode = mode.SelectedIndex == 1 ? "continuous" : "snapshot";
            n.CheckInterval = (double)chk.Value;
            n.LockCheckInterval = (double)lockChk.Value;
            n.CameraIndex = (int)cam.Value;
            n.MissingTimeout = (double)tout.Value;
            n.DistanceThreshold = (double)thresh.Value;
            n.StrangerThreshold = (double)stranger.Value;
            n.IdleTrigger = (double)idleTrig.Value;
            n.SpotCheckInterval = (double)spot.Value;
            n.OsLockAfterMin = (double)osLock.Value;
            n.DarkIdleTimeout = (double)darkIdle.Value;
            n.DarkTimeoutMin = (double)darkT.Value;
            n.LockOnExtraFace = extra.Checked;
            n.BlockInputOnLock = blockInp.Checked;
            n.AutoStartMonitor = autoMon.Checked;
            n.RunOnStartup = startup.Checked;
            n.MinimizeToTray = tray.Checked;
            n.StartMinimized = startMin.Checked;
            n.LockStyle = lockStyle.SelectedIndex == 1 ? "classic" : "smart";
            if (fpw.Text.Length > 0) n.FallbackPassword = PasswordHash.Hash(fpw.Text);
            if (apw.Text.Length > 0) n.AdminPassword = PasswordHash.Hash(apw.Text);
            if (save(n)) Reset(n);
        }
    }
}
