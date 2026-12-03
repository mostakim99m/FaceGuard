// Full-screen lock overlay with two looks: "smart" (12-hour clock inside a
// status ring) and "classic" (card). Other monitors get a plain cover.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Suite.Core;
using Suite.Shared;

namespace FaceGuard
{
    sealed class CoverForm : Form
    {
        public CoverForm(Color bg, Rectangle bounds)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = bg;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            var l = new Label
            {
                Text = "L O C K E D",
                ForeColor = ColorTranslator.FromHtml("#6e7681"),
                Font = Fonts.Ui(14f),
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
            };
            Controls.Add(l);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= Win32.WS_EX_TOOLWINDOW; return cp; }
        }
    }

    sealed class LockScreen : Form
    {
        // kind → accent, chip border, text
        static readonly Dictionary<string, (string accent, string border, string text)> Kinds =
            new Dictionary<string, (string, string, string)>
            {
                ["stranger"] = ("#f0883e", "#5a3a1f", "Someone else was at the screen"),
                ["absent"] = ("#58a6ff", "#1f3a5f", "You stepped away — look at the camera to unlock"),
                ["manual"] = ("#58a6ff", "#1f3a5f", "Locked — look at the camera to unlock"),
                ["dark"] = ("#d29922", "#4d3a12", "Too dark to see you — use your password"),
                ["verifying"] = ("#3fb950", "#1f4d2b", "Recognising you…"),
                ["camera_error"] = ("#d29922", "#4d3a12", "Camera unavailable — use your password"),
                ["nomonitor"] = ("#8b949e", "#30363d", "Face unlock is off — use your password"),
            };

        public static string Classify(string reason)
        {
            string r = (reason ?? "").ToLowerInvariant();
            if (r.Contains("stranger")) return "stranger";
            if (r.Contains("dark")) return "dark";
            if (r.Contains("manual")) return "manual";
            return "absent";
        }

        readonly Palette P = Palette.Dark;
        readonly Func<FgSettings> settings;
        readonly TextBox pw;
        readonly Button unlockBtn;
        readonly Timer focusTimer = new Timer { Interval = 300 };
        readonly Timer clockTimer = new Timer { Interval = 1000 };
        readonly Timer ringTimer = new Timer { Interval = 50 };
        readonly Timer retryTimer = new Timer();
        readonly List<CoverForm> covers = new List<CoverForm>();
        readonly Image icon64 = AppIcons.Shield(64);

        string style;
        string kind = "absent";
        string statusText = "", camText = "", baseCamText = "", errText = "";
        double? deadline;
        float angle;
        int fails;
        Rectangle pillRect, ringRect, cardRect;

        public bool Active { get; private set; }
        public event Action PasswordAccepted;
        public Action<string> Log;

        public LockScreen(Func<FgSettings> settings)
        {
            this.settings = settings;
            style = settings().LockStyle;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Bg;

            pw = new TextBox
            {
                BorderStyle = BorderStyle.None,
                UseSystemPasswordChar = true,
                BackColor = P.Surface,
                ForeColor = P.Text,
                Font = Fonts.Ui(12f),
            };
            pw.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TryPassword(); }
            };
            unlockBtn = new Button
            {
                FlatStyle = FlatStyle.Flat,
                BackColor = P.AccentStrong,
                ForeColor = Color.White,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
                TabStop = false,
            };
            unlockBtn.FlatAppearance.BorderSize = 0;
            unlockBtn.FlatAppearance.MouseOverBackColor = Ui.Lighten(P.AccentStrong, 0.12f);
            unlockBtn.Click += (s, e) => TryPassword();
            Controls.Add(pw);
            Controls.Add(unlockBtn);

            focusTimer.Tick += (s, e) => ForceFocus();
            clockTimer.Tick += (s, e) => Invalidate();
            ringTimer.Tick += (s, e) => { angle = (angle - 1.2f) % 360; Invalidate(ringRect); };
            retryTimer.Tick += (s, e) => { retryTimer.Stop(); EnableInput(); };
        }

        Color Bg => style == "classic" ? ColorTranslator.FromHtml("#0a0a0f") : ColorTranslator.FromHtml("#0b0f14");

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= Win32.WS_EX_TOOLWINDOW; return cp; }
        }

        float S { get { try { using (var g = CreateGraphics()) return g.DpiX / 96f; } catch { return 1f; } } }

        // ── public API ───────────────────────────────────────────────────
        public void ApplyStyle(string name)
        {
            if (Active || (name != "smart" && name != "classic")) return;
            style = name;
            BackColor = Bg;
        }

        public void Prepare(string lockKind, string cameraText, double? osLockDeadline)
        {
            kind = Kinds.ContainsKey(lockKind) ? lockKind : "absent";
            colorKind = kind;
            baseCamText = cameraText ?? "";
            deadline = osLockDeadline;
            ApplyKind(kind, null);
        }

        public void SetDeadline(double? d) { deadline = d; Invalidate(); }

        void ApplyKind(string k, string cam)
        {
            statusText = Kinds[k].text;
            camText = cam ?? baseCamText;
            Invalidate();
        }

        public void UpdateStatus(string status, string reason)
        {
            if (style == "classic")
            {
                statusText = string.IsNullOrEmpty(reason) ? status : status + " · " + reason;
                Invalidate();
                return;
            }
            string txt = (status + " " + reason).ToLowerInvariant();
            if (status.StartsWith("Verifying")) ApplyKindColor("verifying");
            else if (txt.Contains("dark") || txt.Contains("bright") || txt.Contains("covered") || txt.Contains("can't see"))
                ApplyKindColor("dark", "Camera can't see");
            else if (txt.Contains("unknown person")) ApplyKindColor("stranger");
            else if (status == "Camera error") ApplyKindColor("camera_error", "Camera unavailable");
            else ApplyKindColor(kind);
        }

        string colorKind = "absent";

        void ApplyKindColor(string k, string cam = null)
        {
            colorKind = k;
            ApplyKind(k, cam);
        }

        public void ShowLock()
        {
            Active = true;
            colorKind = kind;
            BackColor = Bg;
            var primary = Screen.PrimaryScreen;
            Bounds = primary.Bounds;
            if (!retryTimer.Enabled) { pw.Clear(); errText = ""; }
            ApplyKind(kind, null);
            LayoutControls();
            Show();
            foreach (var scr in Screen.AllScreens)
            {
                if (scr.Primary) continue;
                var c = new CoverForm(Bg, scr.Bounds);
                c.Show();
                covers.Add(c);
            }
            ForceFocus();
            focusTimer.Start();
            clockTimer.Start();
            if (style == "smart") ringTimer.Start();
        }

        public void HideLock()
        {
            Active = false;
            focusTimer.Stop();
            clockTimer.Stop();
            ringTimer.Stop();
            foreach (var c in covers) { c.Close(); c.Dispose(); }
            covers.Clear();
            Hide();
        }

        void ForceFocus()
        {
            if (!Active || OverlayGuard.OtherLiveClaim()) return;
            foreach (var c in covers) Win32.ForceTopmost(c.Handle);
            Win32.ForceTopmost(Handle);
            if (ContainsFocus || Control.MouseButtons != MouseButtons.None) return;   // don't break a click on our button
            Activate();
            Win32.SetForegroundWindow(Handle);
            if (pw.Enabled) pw.Focus();
        }

        // ── password with back-off ───────────────────────────────────────
        void EnableInput()
        {
            pw.Enabled = true;
            unlockBtn.Enabled = true;
            errText = "";
            Invalidate();
            pw.Focus();
        }

        void TryPassword()
        {
            if (retryTimer.Enabled) return;
            if (PasswordHash.Verify(pw.Text, settings().FallbackPassword))
            {
                fails = 0;
                pw.Clear();
                Log?.Invoke("Password accepted — unlocking.");
                PasswordAccepted?.Invoke();
                return;
            }
            fails++;
            pw.Clear();
            Log?.Invoke($"⚠  Wrong unlock password (attempt {fails}).");
            if (fails >= 3)
            {
                int delay = (int)Math.Min(300, 5 * Math.Pow(2, fails - 3));
                pw.Enabled = false;
                unlockBtn.Enabled = false;
                errText = $"Too many wrong attempts. Try again in {delay} s.";
                retryTimer.Interval = delay * 1000;
                retryTimer.Start();
            }
            else errText = "Incorrect password. Try again.";
            Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape || keyData == (Keys.Alt | Keys.F4)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (Active && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            base.OnFormClosing(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutControls();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        // ── layout ───────────────────────────────────────────────────────
        void LayoutControls()
        {
            if (pw == null) return;
            float s = S;
            int W = ClientSize.Width, H = ClientSize.Height;
            if (W <= 0 || H <= 0) return;
            if (style == "smart")
            {
                int ring = (int)(380 * s);
                int cy = (int)(H * 0.43f);
                ringRect = new Rectangle(W / 2 - ring / 2 - 6, cy - ring / 2 - 6, ring + 12, ring + 12);
                int pillW = (int)(300 * s), pillH = (int)(48 * s), gap = (int)(8 * s);
                int footer = (int)(28 * s + 16 * s);
                int py = H - footer - (int)(26 * s) - pillH;
                int px = W / 2 - (pillW + gap + pillH) / 2;
                pillRect = new Rectangle(px, py, pillW, pillH);
                pw.Font = Fonts.Ui(12f);
                pw.BackColor = P.Surface;
                pw.SetBounds(px + (int)(22 * s), py + (pillH - pw.PreferredHeight) / 2, pillW - (int)(44 * s), pw.PreferredHeight);
                unlockBtn.SetBounds(px + pillW + gap, py, pillH, pillH);
                unlockBtn.Text = "→";
                unlockBtn.Font = Fonts.Ui(15f, FontStyle.Bold);
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(0, 0, pillH, pillH);
                    unlockBtn.Region = new Region(path);
                }
            }
            else
            {
                int cw = (int)(460 * s), ch = (int)(470 * s);
                cardRect = new Rectangle(W / 2 - cw / 2, H / 2 - ch / 2, cw, ch);
                int inner = cw - (int)(100 * s);
                int x = cardRect.X + (int)(50 * s);
                int y = cardRect.Y + (int)(268 * s);
                pillRect = new Rectangle(x, y, inner, (int)(42 * s));
                pw.Font = Fonts.Ui(11f);
                pw.BackColor = P.Surface;
                pw.SetBounds(x + (int)(14 * s), y + (pillRect.Height - pw.PreferredHeight) / 2, inner - (int)(28 * s), pw.PreferredHeight);
                unlockBtn.Region = null;
                unlockBtn.SetBounds(x, y + pillRect.Height + (int)(14 * s), inner, (int)(42 * s));
                unlockBtn.Text = "Unlock with Password";
                unlockBtn.Font = Fonts.Ui(10.5f, FontStyle.Bold);
            }
            if (pw.IsHandleCreated)
                SendMessage(pw.Handle, 0x1501, (IntPtr)1, style == "smart" ? "Password" : "Enter password to unlock");
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            LayoutControls();
        }

        // ── painting ─────────────────────────────────────────────────────
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            if (style == "smart") PaintSmart(g); else PaintClassic(g);
        }

        static void Centered(Graphics g, string text, Font f, Color c, float cx, float y)
        {
            var size = g.MeasureString(text, f);
            using (var b = new SolidBrush(c)) g.DrawString(text, f, b, cx - size.Width / 2, y);
        }

        void PaintSmart(Graphics g)
        {
            float s = S;
            int W = ClientSize.Width, H = ClientSize.Height;
            var accent = ColorTranslator.FromHtml(Kinds[colorKind].accent);
            var chipBorder = ColorTranslator.FromHtml(Kinds[colorKind].border);

            // top bar
            g.DrawImage(icon64, 44 * s, 32 * s, 22 * s, 22 * s);
            using (var f = Fonts.Ui(11.5f, FontStyle.Bold)) using (var b = new SolidBrush(ColorTranslator.FromHtml("#c9d1d9")))
                g.DrawString("FaceGuard", f, b, 72 * s, 32 * s);
            if (!string.IsNullOrEmpty(camText))
            {
                using (var f = Fonts.Ui(10f))
                {
                    var sz = g.MeasureString(camText, f);
                    var r = new RectangleF(W - 44 * s - sz.Width - 28 * s, 28 * s, sz.Width + 28 * s, 30 * s);
                    using (var path = Ui.RoundRect(r, r.Height / 2)) using (var pen = new Pen(P.Border)) g.DrawPath(pen, path);
                    using (var b = new SolidBrush(P.Muted)) g.DrawString(camText, f, b, r.X + 14 * s, r.Y + (r.Height - sz.Height) / 2);
                }
            }

            // ring
            float cx = W / 2f, cy = ringRect.Y + ringRect.Height / 2f, rad = (ringRect.Width - 12) / 2f - 4;
            var circle = new RectangleF(cx - rad, cy - rad, rad * 2, rad * 2);
            using (var pen = new Pen(P.Surface, 3)) g.DrawEllipse(pen, circle);
            using (var pen = new Pen(accent, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawArc(pen, circle, -90 - angle, 128);
                g.DrawArc(pen, circle, 90 - angle, 128);
            }

            // clock
            var clock = FaceMath.Clock12h(DateTime.Now);
            using (var big = Fonts.Light(66f))
            using (var ampm = Fonts.Ui(17f))
            using (var date = Fonts.Ui(13f))
            {
                var t = g.MeasureString(clock[0], big);
                var a = g.MeasureString(clock[1], ampm);
                float total = t.Width + a.Width;
                float tx = cx - total / 2, ty = cy - t.Height / 2 - 18 * s;
                using (var b = new SolidBrush(P.Text)) g.DrawString(clock[0], big, b, tx, ty);
                using (var b = new SolidBrush(P.Muted)) g.DrawString(clock[1], ampm, b, tx + t.Width, ty + t.Height - a.Height - 14 * s);
                Centered(g, clock[2], date, P.Muted, cx, ty + t.Height - 4 * s);
            }

            // status chip
            using (var f = Fonts.Ui(11f))
            {
                var sz = g.MeasureString(statusText, f);
                float chipW = sz.Width + 44 * s, chipH = 36 * s;
                var r = new RectangleF(cx - chipW / 2, ringRect.Bottom + 16 * s, chipW, chipH);
                using (var path = Ui.RoundRect(r, chipH / 2))
                {
                    using (var b = new SolidBrush(P.Surface)) g.FillPath(b, path);
                    using (var pen = new Pen(chipBorder)) g.DrawPath(pen, path);
                }
                using (var b = new SolidBrush(accent)) g.FillEllipse(b, r.X + 16 * s, r.Y + chipH / 2 - 4.5f * s, 9 * s, 9 * s);
                using (var b = new SolidBrush(P.Text)) g.DrawString(statusText, f, b, r.X + 32 * s, r.Y + (chipH - sz.Height) / 2);
            }

            // password pill
            using (var path = Ui.RoundRect(pillRect, pillRect.Height / 2f))
            {
                using (var b = new SolidBrush(P.Surface)) g.FillPath(b, path);
                using (var pen = new Pen(pw.Focused ? P.Accent : P.Border)) g.DrawPath(pen, path);
            }
            if (!string.IsNullOrEmpty(errText))
                using (var f = Fonts.Ui(9.5f)) Centered(g, errText, f, P.Red, cx, pillRect.Bottom + 6 * s);

            // footer
            using (var f = Fonts.Mono(9f))
            {
                string foot = CountdownText();
                foot = (string.IsNullOrEmpty(foot) ? "" : foot + "     ") + "FaceGuard Pro 4.0 · by Mostakim Alam";
                Centered(g, foot, f, ColorTranslator.FromHtml("#7d8590"), cx, H - 28 * s - 14 * s);
            }
        }

        string CountdownText()
        {
            if (deadline == null) return "";
            int left = (int)Math.Max(0, deadline.Value - Clock.Now);
            return left > 0 ? $"Windows lock in {left / 60}:{left % 60:00}" : "Windows locked";
        }

        void PaintClassic(Graphics g)
        {
            float s = S;
            var r = cardRect;
            using (var path = Ui.RoundRect(r, 16 * s))
            {
                using (var b = new SolidBrush(P.Bg)) g.FillPath(b, path);
                using (var pen = new Pen(ColorTranslator.FromHtml("#21262d"))) g.DrawPath(pen, path);
            }
            float cx = r.X + r.Width / 2f;
            g.DrawImage(icon64, cx - 32 * s, r.Y + 50 * s, 64 * s, 64 * s);
            using (var f = Fonts.Ui(19f, FontStyle.Bold)) Centered(g, "Screen Locked", f, P.Text, cx, r.Y + 126 * s);
            using (var f = Fonts.Ui(10f))
            {
                var box = new RectangleF(r.X + 40 * s, r.Y + 172 * s, r.Width - 80 * s, 40 * s);
                using (var b = new SolidBrush(P.Muted))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center })
                    g.DrawString(statusText, f, b, box, fmt);
            }
            using (var pen = new Pen(ColorTranslator.FromHtml("#21262d")))
                g.DrawLine(pen, r.X + 50 * s, r.Y + 222 * s, r.Right - 50 * s, r.Y + 222 * s);
            using (var f = Fonts.Ui(7.5f, FontStyle.Bold)) using (var b = new SolidBrush(P.Faint))
                g.DrawString("UNLOCK PASSWORD", f, b, r.X + 50 * s, r.Y + 242 * s);
            using (var path = Ui.RoundRect(pillRect, 8 * s))
            {
                using (var b = new SolidBrush(P.Surface)) g.FillPath(b, path);
                using (var pen = new Pen(pw.Focused ? P.Accent : P.Border)) g.DrawPath(pen, path);
            }
            if (!string.IsNullOrEmpty(errText))
                using (var f = Fonts.Ui(9.5f)) Centered(g, errText, f, P.Red, cx, unlockBtn.Bottom + 10 * s);
            using (var f = Fonts.Ui(8.5f))
                Centered(g, "FaceGuard Pro 4.0  ·  by Mostakim Alam", f, P.Faint, cx, r.Bottom - 34 * s);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                focusTimer.Dispose(); clockTimer.Dispose(); ringTimer.Dispose(); retryTimer.Dispose();
                icon64.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
