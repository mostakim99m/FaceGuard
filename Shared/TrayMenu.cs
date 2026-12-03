// Dark tray menu shared by all apps: rounded corners (Windows 11), a small
// painted icon on every item, rounded hover highlight, no wasted check-margin.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Suite.Shared
{
    public sealed class TrayMenu
    {
        public readonly ContextMenuStrip Strip;
        readonly Palette P;
        readonly int iconPx;
        readonly float scale = 1f;

        public TrayMenu(Palette p)
        {
            P = p;
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f; } catch { }
            iconPx = Math.Max(16, (int)Math.Round(16 * scale));

            Strip = new FitStrip
            {
                ShowCheckMargin = false,
                ShowImageMargin = true,
                BackColor = P.Surface,
                ForeColor = P.Text,
                Font = Fonts.Ui(9.75f),
                ImageScalingSize = new Size(iconPx, iconPx),
                Renderer = new Renderer(P, scale),
                AutoSize = false,
            };
            Strip.Opening += (s, e) => FitSize();
            // Windows positions the popup (above/below the cursor) using the size it has BEFORE
            // Opening, so keep the size up to date whenever items change.
            Strip.ItemAdded += (s, e) => FitSize();
            Strip.ItemRemoved += (s, e) => FitSize();
            if (Win32.IsWindows11) Strip.DropShadowEnabled = false;   // DWM draws a rounded shadow instead
            Strip.Opened += (s, e) => Win32.RoundCorners(Strip.Handle, P.Border);
        }

        /// <summary>
        /// Exact size: longest text + icon, with the same gap on the left and right,
        /// and a slightly larger gap at the top and bottom. WinForms' own sizing
        /// reserves extra columns, so FitStrip enforces this size and inner area.
        /// </summary>
        void FitSize()
        {
            var fs = (FitStrip)Strip;
            fs.Side = (int)Math.Round(4 * scale);     // + IconX inside the item = left gap
            fs.VPad = (int)Math.Round(12 * scale);    // top/bottom gap
            int maxText = 0, h = 0;
            foreach (ToolStripItem it in Strip.Items)
            {
                if (!it.Available) continue;
                h += it.GetPreferredSize(Size.Empty).Height + it.Margin.Vertical;
                if (it is ToolStripMenuItem mi)
                    maxText = Math.Max(maxText, TextRenderer.MeasureText(mi.Text, mi.Font ?? Strip.Font, Size.Empty,
                        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width);
            }
            // left:  Side + IconX | icon | text  ...  right: IconX + Side  → both sides equal
            int w = fs.Side * 2 + Renderer.TextX(scale, iconPx) + maxText + Renderer.IconX(scale);
            fs.FixedSize = new Size(w, h + fs.VPad * 2);
            Strip.Size = fs.FixedSize;
            Strip.PerformLayout();
        }

        /// <summary>ContextMenuStrip that keeps the size and inner area we computed.</summary>
        sealed class FitStrip : ContextMenuStrip
        {
            public Size FixedSize;
            public int Side, VPad;

            protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
            {
                if (FixedSize.Width > 0) { width = FixedSize.Width; height = FixedSize.Height; }
                base.SetBoundsCore(x, y, width, height, specified);
            }

            public override Size GetPreferredSize(Size proposedSize)
                => FixedSize.Width > 0 ? FixedSize : base.GetPreferredSize(proposedSize);

            public override Rectangle DisplayRectangle
            {
                get
                {
                    if (FixedSize.Width <= 0) return base.DisplayRectangle;
                    var c = ClientRectangle;
                    return new Rectangle(c.X + Side, c.Y + VPad, Math.Max(0, c.Width - Side * 2), Math.Max(0, c.Height - VPad * 2));
                }
            }
        }

        public ToolStripMenuItem Add(string text, string icon, Color iconColor, Action click)
        {
            var item = new ToolStripMenuItem(text)
            {
                Image = Icon(icon, iconColor),
                ForeColor = P.Text,
                Padding = new Padding(0, 3, 0, 3),
                ImageScaling = ToolStripItemImageScaling.None,
            };
            if (click != null) item.Click += (s, e) => click();
            item.TextChanged += (s, e) => FitSize();
            item.AvailableChanged += (s, e) => FitSize();
            Strip.Items.Add(item);
            return item;
        }

        /// <summary>Bold, non-clickable line (e.g. "Next Break: 12:34").</summary>
        public ToolStripMenuItem Header(string text, string icon, Color iconColor)
        {
            var item = Add(text, icon, iconColor, null);
            item.Font = Fonts.Ui(9.75f, FontStyle.Bold);
            item.Tag = "header";
            FitSize();
            return item;
        }

        public void Separator() => Strip.Items.Add(new ToolStripSeparator());

        public void SetIcon(ToolStripMenuItem item, string icon, Color color)
        {
            var old = item.Image;
            item.Image = Icon(icon, color);
            old?.Dispose();
        }

        // ── icons (painted, like the Python versions) ────────────────────
        public Bitmap Icon(string kind, Color c) => Paint(kind, c, iconPx);

        public static Bitmap Paint(string kind, Color c, int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float s = size, m = s * 0.10f, w = Math.Max(1.4f, s * 0.11f);
                using (var pen = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                using (var brush = new SolidBrush(c))
                {
                    switch (kind)
                    {
                        case "play":
                            g.FillPolygon(brush, new[] { new PointF(s * 0.24f, m), new PointF(s - m, s / 2), new PointF(s * 0.24f, s - m) });
                            break;
                        case "stop":
                            using (var path = Ui.RoundRect(new RectangleF(s * 0.18f, s * 0.18f, s * 0.64f, s * 0.64f), s * 0.12f)) g.FillPath(brush, path);
                            break;
                        case "pause":
                            g.FillRectangle(brush, s * 0.24f, s * 0.16f, s * 0.18f, s * 0.68f);
                            g.FillRectangle(brush, s * 0.58f, s * 0.16f, s * 0.18f, s * 0.68f);
                            break;
                        case "lock":
                            g.DrawArc(pen, s * 0.28f, s * 0.08f, s * 0.44f, s * 0.48f, 180, 180);
                            g.DrawLine(pen, s * 0.28f, s * 0.32f, s * 0.28f, s * 0.46f);
                            g.DrawLine(pen, s * 0.72f, s * 0.32f, s * 0.72f, s * 0.46f);
                            using (var path = Ui.RoundRect(new RectangleF(s * 0.16f, s * 0.44f, s * 0.68f, s * 0.48f), s * 0.08f)) g.FillPath(brush, path);
                            break;
                        case "window":
                            g.DrawRectangle(pen, s * 0.12f, s * 0.26f, s * 0.58f, s * 0.58f);
                            g.DrawLine(pen, s * 0.30f, s * 0.12f, s * 0.88f, s * 0.12f);
                            g.DrawLine(pen, s * 0.88f, s * 0.12f, s * 0.88f, s * 0.70f);
                            break;
                        case "info":
                            g.FillEllipse(brush, m, m, s - 2 * m, s - 2 * m);
                            using (var dark = new SolidBrush(Color.FromArgb(13, 17, 23)))
                            {
                                g.FillEllipse(dark, s * 0.44f, s * 0.24f, s * 0.12f, s * 0.12f);
                                g.FillRectangle(dark, s * 0.445f, s * 0.42f, s * 0.11f, s * 0.34f);
                            }
                            break;
                        case "close":
                            g.DrawLine(pen, s * 0.24f, s * 0.24f, s * 0.76f, s * 0.76f);
                            g.DrawLine(pen, s * 0.76f, s * 0.24f, s * 0.24f, s * 0.76f);
                            break;
                        case "key":
                            g.DrawEllipse(pen, s * 0.10f, s * 0.30f, s * 0.38f, s * 0.38f);
                            g.DrawLine(pen, s * 0.48f, s * 0.49f, s * 0.90f, s * 0.49f);
                            g.DrawLine(pen, s * 0.78f, s * 0.49f, s * 0.78f, s * 0.68f);
                            g.DrawLine(pen, s * 0.64f, s * 0.49f, s * 0.64f, s * 0.62f);
                            break;
                        case "gear":
                            for (int i = 0; i < 8; i++)
                            {
                                double a = i * Math.PI / 4;
                                g.DrawLine(pen, s / 2 + (float)Math.Cos(a) * s * 0.30f, s / 2 + (float)Math.Sin(a) * s * 0.30f,
                                           s / 2 + (float)Math.Cos(a) * s * 0.42f, s / 2 + (float)Math.Sin(a) * s * 0.42f);
                            }
                            g.DrawEllipse(pen, s * 0.26f, s * 0.26f, s * 0.48f, s * 0.48f);
                            break;
                        case "clock":
                            g.DrawEllipse(pen, m, m, s - 2 * m, s - 2 * m);
                            g.DrawLine(pen, s / 2, s / 2, s / 2, s * 0.26f);
                            g.DrawLine(pen, s / 2, s / 2, s * 0.68f, s * 0.60f);
                            break;
                        case "toggle-on":
                            using (var path = Ui.RoundRect(new RectangleF(m, s * 0.24f, s - 2 * m, s * 0.52f), s * 0.26f)) g.FillPath(brush, path);
                            using (var knob = new SolidBrush(Color.White)) g.FillEllipse(knob, s * 0.52f, s * 0.31f, s * 0.38f, s * 0.38f);
                            break;
                        case "toggle-off":
                            using (var path = Ui.RoundRect(new RectangleF(m, s * 0.24f, s - 2 * m, s * 0.52f), s * 0.26f)) g.DrawPath(new Pen(c, Math.Max(1.2f, s * 0.08f)), path);
                            g.FillEllipse(brush, s * 0.18f, s * 0.36f, s * 0.28f, s * 0.28f);
                            break;
                        case "eye":
                            using (var path = new GraphicsPath())
                            {
                                path.AddBezier(s * 0.06f, s / 2, s * 0.30f, s * 0.14f, s * 0.70f, s * 0.14f, s * 0.94f, s / 2);
                                path.AddBezier(s * 0.94f, s / 2, s * 0.70f, s * 0.86f, s * 0.30f, s * 0.86f, s * 0.06f, s / 2);
                                g.DrawPath(pen, path);
                            }
                            g.FillEllipse(brush, s * 0.37f, s * 0.37f, s * 0.26f, s * 0.26f);
                            break;
                        case "folder":
                            using (var path = new GraphicsPath())
                            {
                                path.AddLines(new[] { new PointF(s * 0.10f, s * 0.80f), new PointF(s * 0.10f, s * 0.22f), new PointF(s * 0.38f, s * 0.22f),
                                                      new PointF(s * 0.48f, s * 0.34f), new PointF(s * 0.90f, s * 0.34f), new PointF(s * 0.90f, s * 0.80f) });
                                path.CloseFigure();
                                g.DrawPath(pen, path);
                            }
                            break;
                        case "copy":
                            using (var path = Ui.RoundRect(new RectangleF(s * 0.32f, s * 0.30f, s * 0.54f, s * 0.58f), s * 0.08f)) g.DrawPath(pen, path);
                            g.DrawLines(pen, new[] { new PointF(s * 0.18f, s * 0.68f), new PointF(s * 0.18f, s * 0.14f), new PointF(s * 0.64f, s * 0.14f) });
                            break;
                        case "trash":
                            g.DrawLine(pen, s * 0.14f, s * 0.24f, s * 0.86f, s * 0.24f);
                            g.DrawLine(pen, s * 0.38f, s * 0.12f, s * 0.62f, s * 0.12f);
                            g.DrawLines(pen, new[] { new PointF(s * 0.24f, s * 0.24f), new PointF(s * 0.30f, s * 0.88f),
                                                     new PointF(s * 0.70f, s * 0.88f), new PointF(s * 0.76f, s * 0.24f) });
                            g.DrawLine(pen, s * 0.44f, s * 0.40f, s * 0.44f, s * 0.72f);
                            g.DrawLine(pen, s * 0.56f, s * 0.40f, s * 0.56f, s * 0.72f);
                            break;
                        case "link":   // "open where the entry lives"
                            g.DrawLines(pen, new[] { new PointF(s * 0.56f, s * 0.14f), new PointF(s * 0.86f, s * 0.14f), new PointF(s * 0.86f, s * 0.44f) });
                            g.DrawLine(pen, s * 0.86f, s * 0.14f, s * 0.46f, s * 0.54f);
                            g.DrawLines(pen, new[] { new PointF(s * 0.70f, s * 0.60f), new PointF(s * 0.70f, s * 0.86f), new PointF(s * 0.14f, s * 0.86f),
                                                     new PointF(s * 0.14f, s * 0.30f), new PointF(s * 0.40f, s * 0.30f) });
                            break;
                    }
                }
            }
            return bmp;
        }

        // ── renderer ─────────────────────────────────────────────────────
        sealed class Renderer : ToolStripProfessionalRenderer
        {
            readonly Palette p;
            readonly float scale;
            public Renderer(Palette palette, float scale) : base(new Colors(palette)) { p = palette; this.scale = scale; RoundedEdges = false; }

            public static int IconX(float scale) => (int)(8 * scale);
            public static int TextX(float scale, int iconPx) => IconX(scale) + iconPx + (int)(10 * scale);

            protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
            {
                var img = e.Image;
                if (img == null) return;
                int y = (e.Item.Height - img.Height) / 2;
                if (e.Item.Enabled) e.Graphics.DrawImage(img, IconX(scale), y, img.Width, img.Height);
                else
                    using (var ia = new System.Drawing.Imaging.ImageAttributes())
                    {
                        var cm = new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.35f };
                        ia.SetColorMatrix(cm);
                        e.Graphics.DrawImage(img, new Rectangle(IconX(scale), y, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                    }
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(p.Surface);

            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                if (Win32.IsWindows11) return;   // DWM draws the rounded border
                using (var pen = new Pen(p.Border))
                    e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected || !e.Item.Enabled || (e.Item.Tag as string) == "header") return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new RectangleF(2, 0, e.Item.Width - 4, e.Item.Height);
                using (var path = Ui.RoundRect(r, 5))
                using (var b = new SolidBrush(p.AccentDim))
                    e.Graphics.FillPath(b, path);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (!(e.Item is ToolStripMenuItem mi)) { base.OnRenderItemText(e); return; }
                int iconPx = mi.Image?.Width ?? (int)(16 * scale);
                int x = TextX(scale, iconPx);
                var r = new Rectangle(x, 0, Math.Max(1, e.Item.Width - x), e.Item.Height);
                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, r, e.Item.Enabled ? p.Text : p.Faint,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using (var pen = new Pen(p.Border)) e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }
        }

        sealed class Colors : ProfessionalColorTable
        {
            readonly Palette p;
            public Colors(Palette palette) { p = palette; UseSystemColors = false; }
            public override Color ToolStripDropDownBackground => p.Surface;
            public override Color MenuBorder => p.Border;
            public override Color MenuItemBorder => Color.Transparent;
            public override Color MenuItemSelected => p.AccentDim;
            public override Color ImageMarginGradientBegin => p.Surface;
            public override Color ImageMarginGradientMiddle => p.Surface;
            public override Color ImageMarginGradientEnd => p.Surface;
            public override Color SeparatorDark => p.Border;
            public override Color SeparatorLight => p.Surface;
        }
    }
}
