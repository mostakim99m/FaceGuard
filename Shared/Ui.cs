// Dark-theme UI helpers shared by the apps: palette, base form, flat buttons,
// dark menus, a dark message box and the app icons (drawn in code, no files).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Suite.Shared
{
    public sealed class Palette
    {
        public Color Bg, Surface, Surface2, Border, Accent, AccentStrong, AccentDim, Green, GreenStrong,
                     Red, RedStrong, Yellow, Orange, Text, Muted, Faint;

        static Color H(string hex) => ColorTranslator.FromHtml(hex);

        /// <summary>FaceGuard / Delay Start / Run Manager (GitHub-dark).</summary>
        public static readonly Palette Dark = new Palette
        {
            Bg = H("#0d1117"), Surface = H("#161b22"), Surface2 = H("#1c2333"), Border = H("#30363d"),
            Accent = H("#58a6ff"), AccentStrong = H("#1f6feb"), AccentDim = H("#1f4068"),
            Green = H("#3fb950"), GreenStrong = H("#238636"), Red = H("#f85149"), RedStrong = H("#da3633"),
            Yellow = H("#d29922"), Orange = H("#f0883e"), Text = H("#e6edf3"), Muted = H("#8b949e"), Faint = H("#6e7681"),
        };

        /// <summary>EyeGuardian (navy).</summary>
        public static readonly Palette Navy = new Palette
        {
            Bg = H("#0D1B2A"), Surface = H("#1A2744"), Surface2 = H("#0F2035"), Border = H("#1E3050"),
            Accent = H("#4FC3F7"), AccentStrong = H("#4FC3F7"), AccentDim = H("#1E3050"),
            Green = H("#69F0AE"), GreenStrong = H("#69F0AE"), Red = H("#EF5350"), RedStrong = H("#EF5350"),
            Yellow = H("#FFA726"), Orange = H("#FFA726"), Text = H("#FFFFFF"), Muted = H("#90A4AE"), Faint = H("#546E7A"),
        };
    }

    public static class Fonts
    {
        public static Font Ui(float size = 9.75f, FontStyle style = FontStyle.Regular) => new Font("Segoe UI", size, style);
        public static Font Light(float size) => new Font("Segoe UI Light", size, FontStyle.Regular);
        public static Font Mono(float size = 9f, FontStyle style = FontStyle.Regular) => new Font("Consolas", size, style);
    }

    /// <summary>Base window: dark colours, dark title bar, double buffering, DPI scaling.</summary>
    public class DarkForm : Form
    {
        protected readonly Palette P;

        public DarkForm(Palette palette)
        {
            P = palette;
            SuspendLayout();
            BackColor = P.Bg;
            ForeColor = P.Text;
            Font = Fonts.Ui();
            DoubleBuffered = true;
            StartPosition = FormStartPosition.CenterScreen;
        }

        /// <summary>Call at the end of a derived constructor, after adding controls (96-DPI sizes).</summary>
        protected void FinishLayout()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Win32.DarkTitleBar(Handle);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            DarkenScrollBars(this);
        }

        /// <summary>Gives every scrolling panel / text box dark scroll bars (they are white by default).</summary>
        public static void DarkenScrollBars(Control root)
        {
            foreach (Control c in root.Controls)
            {
                if ((c is ScrollableControl sc && sc.AutoScroll) || c is TextBoxBase)
                {
                    if (c.IsHandleCreated) Win32.DarkScrollBars(c.Handle);
                    // Also on every NEW handle: e.g. setting ShowInTaskbar (Delay Start, coming back
                    // from the tray) recreates all window handles and the theme would be lost.
                    c.HandleCreated += (s, e) => Win32.DarkScrollBars(((Control)s).Handle);
                }
                DarkenScrollBars(c);
            }
        }

        /// <summary>Scale factor of this window's screen (1.0 at 100 %).</summary>
        protected float Dpi
        {
            get
            {
                try { using (var g = CreateGraphics()) return g.DpiX / 96f; }
                catch { return 1f; }
            }
        }
    }

    public static class Ui
    {
        public static Button Button(Palette p, string text, Color fg, Color bg, bool small = false)
        {
            var b = new Button
            {
                Text = text,
                ForeColor = fg,
                BackColor = bg,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Font = Fonts.Ui(small ? 9f : 9.75f, FontStyle.Bold),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = small ? new Padding(4, 1, 4, 1) : new Padding(10, 4, 10, 4),
                UseVisualStyleBackColor = false,
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Lighten(bg, 0.12f);
            b.FlatAppearance.MouseDownBackColor = Lighten(bg, -0.08f);
            return b;
        }

        public static void Restyle(Button b, Color fg, Color bg)
        {
            b.ForeColor = fg;
            b.BackColor = bg;
            b.FlatAppearance.MouseOverBackColor = Lighten(bg, 0.12f);
            b.FlatAppearance.MouseDownBackColor = Lighten(bg, -0.08f);
        }

        public static Label Label(string text, Color color, float size = 9.75f, FontStyle style = FontStyle.Regular)
        {
            return new Label
            {
                Text = text,
                ForeColor = color,
                BackColor = Color.Transparent,
                Font = Fonts.Ui(size, style),
                AutoSize = true,
            };
        }

        public static Color Lighten(Color c, float amount)
        {
            int f(int v) => Math.Max(0, Math.Min(255, (int)(amount >= 0 ? v + (255 - v) * amount : v * (1 + amount))));
            return Color.FromArgb(c.A, f(c.R), f(c.G), f(c.B));
        }

        public static void StyleInput(Control c, Palette p)
        {
            c.BackColor = p.Surface;
            c.ForeColor = p.Text;
            if (c is TextBox t) t.BorderStyle = BorderStyle.FixedSingle;
            if (c is NumericUpDown n) n.BorderStyle = BorderStyle.FixedSingle;
            if (c is ComboBox cb) cb.FlatStyle = FlatStyle.Flat;
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void ApplyDarkMenu(ToolStrip menu, Palette p)
        {
            menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors(p));
            menu.BackColor = p.Surface;
            menu.ForeColor = p.Text;
            menu.Font = Fonts.Ui(9.75f);
            foreach (ToolStripItem item in menu.Items) item.ForeColor = p.Text;
        }

        sealed class MenuColors : ProfessionalColorTable
        {
            readonly Palette p;
            public MenuColors(Palette palette) { p = palette; UseSystemColors = false; }
            public override Color ToolStripDropDownBackground => p.Surface;
            public override Color MenuBorder => p.Border;
            public override Color MenuItemBorder => p.AccentDim;
            public override Color MenuItemSelected => p.AccentDim;
            public override Color MenuItemSelectedGradientBegin => p.AccentDim;
            public override Color MenuItemSelectedGradientEnd => p.AccentDim;
            public override Color MenuItemPressedGradientBegin => p.AccentDim;
            public override Color MenuItemPressedGradientEnd => p.AccentDim;
            public override Color ImageMarginGradientBegin => p.Surface;
            public override Color ImageMarginGradientMiddle => p.Surface;
            public override Color ImageMarginGradientEnd => p.Surface;
            public override Color SeparatorDark => p.Border;
            public override Color SeparatorLight => p.Surface;
        }
    }

    /// <summary>Small dark replacement for MessageBox.</summary>
    public sealed class DarkMessage : DarkForm
    {
        DarkMessage(Palette p, string title, string text, bool yesNo, string yesText, Image icon = null) : base(p)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(400, 10);

            var msg = new Label
            {
                Text = text,
                ForeColor = P.Text,
                Font = Fonts.Ui(10f),
                AutoSize = true,
                MaximumSize = new Size(352, 0),
                Location = new Point(24, 22),
            };
            Controls.Add(msg);
            PictureBox pic = null;
            if (icon != null)
            {
                pic = new PictureBox { Image = icon, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(48, 48),
                                       Location = new Point(24, 22), BackColor = Color.Transparent };
                Controls.Add(pic);
                msg.Location = new Point(24 + 48 + 18, 24);
                msg.MaximumSize = new Size(400 - msg.Left - 24, 0);
            }

            var ok = Ui.Button(P, yesNo ? (yesText ?? "Yes") : "OK", Color.White, P.AccentStrong);
            ok.DialogResult = yesNo ? DialogResult.Yes : DialogResult.OK;
            AcceptButton = ok;
            Controls.Add(ok);
            Button no = null;
            if (yesNo)
            {
                no = Ui.Button(P, "Cancel", P.Text, P.Surface2);
                no.DialogResult = DialogResult.No;
                CancelButton = no;
                Controls.Add(no);
            }
            else CancelButton = ok;

            Load += (s, e) =>
            {
                int y = Math.Max(msg.Bottom, pic?.Bottom ?? 0) + 22;
                ok.Location = new Point(ClientSize.Width - 24 - ok.Width, y);
                if (no != null) no.Location = new Point(ok.Left - 8 - no.Width, y);
                ClientSize = new Size(ClientSize.Width, y + ok.Height + 18);
                CenterNow();   // position after the final size is known
            };
            FinishLayout();
        }

        public static void Show(IWin32Window owner, Palette p, string title, string text, Image icon = null)
        {
            using (var m = new DarkMessage(p, title, text, false, null, icon)) ShowModal(m, owner);
        }

        public static bool Ask(IWin32Window owner, Palette p, string title, string text, string yesText = "Yes")
        {
            using (var m = new DarkMessage(p, title, text, true, yesText)) return ShowModal(m, owner) == DialogResult.Yes;
        }

        Form centerOn;

        // Centers on the owner when it is really on screen, otherwise on the screen under the mouse.
        void CenterNow()
        {
            Rectangle area = centerOn != null
                ? centerOn.Bounds
                : Screen.FromPoint(Cursor.Position).WorkingArea;
            var wa = Screen.FromRectangle(area).WorkingArea;
            int x = area.Left + (area.Width - Width) / 2, y = area.Top + (area.Height - Height) / 2;
            x = Math.Max(wa.Left, Math.Min(x, wa.Right - Width));
            y = Math.Max(wa.Top, Math.Min(y, wa.Bottom - Height));
            Location = new Point(x, y);
        }

        static DialogResult ShowModal(DarkMessage f, IWin32Window owner)
        {
            f.StartPosition = FormStartPosition.Manual;
            var o = owner as Form;
            bool onScreen = o != null && o.Visible && o.WindowState != FormWindowState.Minimized;
            if (!onScreen)
            {
                f.TopMost = true;
                return f.ShowDialog();
            }
            f.centerOn = o;
            return f.ShowDialog(owner);
        }
    }

    /// <summary>iOS-style on/off switch.</summary>
    public sealed class ToggleSwitch : Control
    {
        readonly Palette P;
        bool on;
        public event EventHandler CheckedChanged;

        public ToggleSwitch(Palette p)
        {
            P = p;
            Size = new Size(44, 24);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public bool Checked
        {
            get => on;
            set { if (on != value) { on = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); } }
        }

        Color Fade(Color c) => Enabled ? c : Color.FromArgb(90, c);

        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        /// <summary>Change the state without raising CheckedChanged (e.g. to undo a failed action).</summary>
        public void SetSilently(bool value) { on = value; Invalidate(); }

        protected override void OnClick(EventArgs e) { base.OnClick(e); Checked = !Checked; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = Height - 4, w = Width - 1;
            using (var path = Ui.RoundRect(new RectangleF(0, 2, w, h), h / 2))
            using (var b = new SolidBrush(Fade(on ? P.Accent : P.Border))) g.FillPath(b, path);
            float d = h - 4;
            float x = on ? w - d - 2 : 2;
            using (var b = new SolidBrush(Fade(P.Text))) g.FillEllipse(b, x, 4, d, d);
        }
    }

    /// <summary>App icons painted in code (shield, eye, clock).</summary>
    public static class AppIcons
    {
        public static Bitmap Shield(int s)
        {
            var bmp = new Bitmap(s, s);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var path = new GraphicsPath();
                path.AddLine(s * 0.10f, s * 0.08f, s * 0.90f, s * 0.08f);
                path.AddLine(s * 0.90f, s * 0.08f, s * 0.90f, s * 0.52f);
                path.AddBezier(s * 0.90f, s * 0.52f, s * 0.90f, s * 0.75f, s * 0.70f, s * 0.89f, s * 0.50f, s * 0.96f);
                path.AddBezier(s * 0.50f, s * 0.96f, s * 0.30f, s * 0.89f, s * 0.10f, s * 0.75f, s * 0.10f, s * 0.52f);
                path.CloseFigure();
                using (var br = new LinearGradientBrush(new RectangleF(0, 0, s, s), ColorTranslator.FromHtml("#388bfd"),
                                                        ColorTranslator.FromHtml("#0d419d"), 90f))
                    g.FillPath(br, path);
                using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255), Math.Max(1, s / 32f))) g.DrawPath(pen, path);
                g.SetClip(path);
                using (var white = new SolidBrush(Color.FromArgb(225, 255, 255, 255)))
                {
                    float hr = s * 0.155f, hx = s * 0.5f, hy = s * 0.38f;
                    g.FillEllipse(white, hx - hr, hy - hr, hr * 2, hr * 2);
                    g.FillEllipse(white, hx - hr * 1.65f, hy + hr * 2.35f - hr * 1.3f, hr * 3.3f, hr * 2.6f);
                }
            }
            return bmp;
        }

        public static Bitmap Eye(int s)
        {
            var bmp = new Bitmap(s, s);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var cyan = ColorTranslator.FromHtml("#4FC3F7");
                using (var bg = new SolidBrush(ColorTranslator.FromHtml("#0D1B2A"))) g.FillEllipse(bg, 1, 1, s - 3, s - 3);
                using (var pen = new Pen(cyan, Math.Max(1.5f, s / 21f))) g.DrawEllipse(pen, 1.5f, 1.5f, s - 4, s - 4);
                float ew = s * 0.72f, eh = s * 0.38f;
                using (var w = new SolidBrush(ColorTranslator.FromHtml("#E3F2FD"))) g.FillEllipse(w, (s - ew) / 2, (s - eh) / 2, ew, eh);
                float ir = s * 0.20f, pr = s * 0.10f, c = s / 2f;
                using (var b = new SolidBrush(cyan)) g.FillEllipse(b, c - ir, c - ir, ir * 2, ir * 2);
                using (var b = new SolidBrush(ColorTranslator.FromHtml("#0A1520"))) g.FillEllipse(b, c - pr, c - pr, pr * 2, pr * 2);
                float gl = Math.Max(2, s / 16f);
                g.FillEllipse(Brushes.White, c + s * 0.05f, c - s * 0.09f, gl, gl);
            }
            return bmp;
        }

        public static Bitmap Clock(int s)
        {
            var bmp = new Bitmap(s, s);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var accent = ColorTranslator.FromHtml("#58a6ff");
                float m = Math.Max(1, s / 20f), c = s / 2f, r = s / 2f - s / 8f;
                using (var bg = new SolidBrush(ColorTranslator.FromHtml("#161b22"))) g.FillEllipse(bg, m, m, s - 2 * m, s - 2 * m);
                using (var pen = new Pen(accent, Math.Max(1.5f, s / 18f))) g.DrawEllipse(pen, m, m, s - 2 * m, s - 2 * m);
                using (var pen = new Pen(accent, Math.Max(1.5f, s / 16f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(pen, c, c, c - r * 0.39f, c - r * 0.23f);
                using (var pen = new Pen(ColorTranslator.FromHtml("#e6edf3"), Math.Max(1.2f, s / 22f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(pen, c, c, c + r * 0.65f, c);
                float d = Math.Max(1.5f, s / 14f);
                using (var b = new SolidBrush(accent)) g.FillEllipse(b, c - d, c - d, d * 2, d * 2);
            }
            return bmp;
        }

        /// <summary>Run Manager: a startup list with a green "run" arrow.</summary>
        public static Bitmap RunList(int s)
        {
            var bmp = new Bitmap(s, s);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var green = ColorTranslator.FromHtml("#3fb950");
                float m = Math.Max(1, s / 20f);
                using (var path = Ui.RoundRect(new RectangleF(m, m, s - 2 * m - 1, s - 2 * m - 1), s * 0.22f))
                {
                    using (var bg = new SolidBrush(ColorTranslator.FromHtml("#161b22"))) g.FillPath(bg, path);
                    using (var pen = new Pen(green, Math.Max(1.5f, s / 18f))) g.DrawPath(pen, path);
                }
                using (var b = new SolidBrush(green))
                    g.FillPolygon(b, new[] { new PointF(s * 0.22f, s * 0.24f), new PointF(s * 0.44f, s * 0.36f), new PointF(s * 0.22f, s * 0.48f) });
                using (var pen = new Pen(ColorTranslator.FromHtml("#e6edf3"), Math.Max(1.5f, s / 14f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(pen, s * 0.54f, s * 0.36f, s * 0.78f, s * 0.36f);
                    g.DrawLine(pen, s * 0.24f, s * 0.60f, s * 0.78f, s * 0.60f);
                    g.DrawLine(pen, s * 0.24f, s * 0.76f, s * 0.64f, s * 0.76f);
                }
            }
            return bmp;
        }

        public static Icon ToIcon(Bitmap bmp) => Icon.FromHandle(bmp.GetHicon());
    }
}
