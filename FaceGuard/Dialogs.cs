// FaceGuard dialogs: admin password, first-run password setup, face
// registration (5 shots) and the one-time model download.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenCvSharp;
using Suite.Core;
using Suite.Shared;

namespace FaceGuard
{
    static class FaceDraw
    {
        static readonly Dictionary<string, Color> Colors = new Dictionary<string, Color>
        {
            ["owner"] = Color.FromArgb(80, 200, 80),
            ["tracked"] = Color.FromArgb(80, 200, 80),
            ["stranger"] = Color.FromArgb(240, 60, 60),
            ["unknown"] = Color.FromArgb(230, 170, 40),
        };

        public static void Draw(FrameItems items)
        {
            if (items?.Image == null) return;
            using (var g = Graphics.FromImage(items.Image))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float thick = Math.Max(2, items.Image.Width / 320f);
                for (int i = 0; i < items.Boxes.Count; i++)
                {
                    var b = items.Boxes[i];
                    string lab = i < items.Labels.Count ? items.Labels[i] : "unknown";
                    var c = Colors.ContainsKey(lab) ? Colors[lab] : Colors["unknown"];
                    using (var pen = new Pen(c, thick)) g.DrawRectangle(pen, b.X, b.Y, b.W, b.H);
                    if (lab != "unknown")
                        using (var f = Fonts.Ui(Math.Max(9, items.Image.Width / 64f), FontStyle.Bold))
                        using (var br = new SolidBrush(c))
                            g.DrawString(lab, f, br, b.X, Math.Max(0, b.Y - f.Height - 2));
                }
            }
        }
    }

    sealed class AdminDialog : DarkForm
    {
        readonly TextBox pw;
        readonly Label err;
        readonly string hash;

        public AdminDialog(string adminHash, string title = "Admin Authentication") : base(Palette.Dark)
        {
            hash = adminHash;
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new System.Drawing.Size(340, 180);

            Controls.Add(new Label { Text = "🔐  Enter admin password", ForeColor = P.Text, Font = Fonts.Ui(11.5f, FontStyle.Bold),
                                     Location = new System.Drawing.Point(24, 20), AutoSize = true });
            pw = new TextBox { UseSystemPasswordChar = true, Location = new System.Drawing.Point(24, 58), Width = 292, Font = Fonts.Ui(10.5f) };
            Ui.StyleInput(pw, P);
            Controls.Add(pw);
            err = new Label { ForeColor = P.Red, Location = new System.Drawing.Point(24, 92), AutoSize = true, Font = Fonts.Ui(9f) };
            Controls.Add(err);
            var ok = Ui.Button(P, "Authenticate", Color.White, P.AccentStrong);
            ok.Location = new System.Drawing.Point(196, 120);
            ok.Click += (s, e) => Auth();
            var cancel = Ui.Button(P, "Cancel", P.Text, P.Surface2);
            cancel.Location = new System.Drawing.Point(104, 120);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
            FinishLayout();
        }

        void Auth()
        {
            if (PasswordHash.Verify(pw.Text, hash)) { DialogResult = DialogResult.OK; Close(); }
            else { err.Text = "Incorrect admin password."; pw.Clear(); pw.Focus(); }
        }

        public static bool Confirm(IWin32Window owner, string adminHash, string title = "Admin Authentication")
        {
            using (var d = new AdminDialog(adminHash, title))
            {
                if (owner == null || (owner is Form f && !f.Visible)) { d.StartPosition = FormStartPosition.CenterScreen; d.TopMost = true; return d.ShowDialog() == DialogResult.OK; }
                return d.ShowDialog(owner) == DialogResult.OK;
            }
        }
    }

    /// <summary>Forces new passwords while the factory defaults are still in use.</summary>
    sealed class PasswordSetupDialog : DarkForm
    {
        public const int MinLen = 4;
        readonly Dictionary<string, (TextBox a, TextBox b)> fields = new Dictionary<string, (TextBox, TextBox)>();
        readonly Label err;
        public Dictionary<string, string> Values = new Dictionary<string, string>();

        public PasswordSetupDialog(bool needUnlock, bool needAdmin) : base(Palette.Dark)
        {
            Text = "Set Your Passwords";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            int y = 20;
            Controls.Add(new Label { Text = "🔐  Default passwords are still in use", ForeColor = P.Text, Font = Fonts.Ui(11.5f, FontStyle.Bold),
                                     Location = new System.Drawing.Point(24, y), AutoSize = true });
            y += 32;
            Controls.Add(new Label
            {
                Text = "Anyone can guess the defaults. Set your own (at least 4 characters). The admin password protects settings, re-registration and quitting.",
                ForeColor = P.Muted, Font = Fonts.Ui(9f), Location = new System.Drawing.Point(24, y), Size = new System.Drawing.Size(372, 52), AutoSize = false,
            });
            y += 60;
            foreach (var (key, label, needed) in new[] { ("fallback_password", "Unlock password", needUnlock), ("admin_password", "Admin password", needAdmin) })
            {
                if (!needed) continue;
                Controls.Add(new Label { Text = label, ForeColor = P.Text, Location = new System.Drawing.Point(24, y), AutoSize = true });
                y += 22;
                var a = new TextBox { UseSystemPasswordChar = true, Location = new System.Drawing.Point(24, y), Width = 372 };
                var b = new TextBox { UseSystemPasswordChar = true, Location = new System.Drawing.Point(24, y + 30), Width = 372 };
                Ui.StyleInput(a, P); Ui.StyleInput(b, P);
                Controls.Add(a); Controls.Add(b);
                Controls.Add(new Label { Text = "(type it twice)", ForeColor = P.Faint, Font = Fonts.Ui(8f), Location = new System.Drawing.Point(300, y - 20), AutoSize = true });
                fields[key] = (a, b);
                y += 70;
            }
            err = new Label { ForeColor = P.Red, Location = new System.Drawing.Point(24, y), AutoSize = true };
            Controls.Add(err);
            y += 26;
            var save = Ui.Button(P, "Save Passwords", Color.White, P.AccentStrong);
            save.Location = new System.Drawing.Point(270, y);
            save.Click += (s, e) => Ok();
            var later = Ui.Button(P, "Later", P.Text, P.Surface2);
            later.Location = new System.Drawing.Point(190, y);
            later.DialogResult = DialogResult.Cancel;
            Controls.Add(save); Controls.Add(later);
            AcceptButton = save;
            ClientSize = new System.Drawing.Size(420, y + 50);
            FinishLayout();
        }

        void Ok()
        {
            var vals = new Dictionary<string, string>();
            foreach (var kv in fields)
            {
                string p = kv.Value.a.Text;
                if (p.Length < MinLen) { err.Text = $"Passwords must be at least {MinLen} characters."; return; }
                if (p != kv.Value.b.Text) { err.Text = "Passwords do not match."; return; }
                if (p == FgSettings.DefaultUnlockPw || p == FgSettings.DefaultAdminPw) { err.Text = "Please choose something other than the default."; return; }
                vals[kv.Key] = PasswordHash.Hash(p);
            }
            Values = vals;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>Capture 5 shots of the owner's face.</summary>
    sealed class RegisterDialog : DarkForm
    {
        const int Shots = 5;
        readonly FaceEngine engine;
        readonly int cameraIndex;
        readonly PictureBox feed;
        readonly Label status;
        readonly Button capture;
        readonly Label[] dots = new Label[Shots];
        readonly object frameLock = new object();
        Mat last;
        Thread thread;
        volatile bool stop;

        public readonly List<float[]> Embeddings = new List<float[]>();
        public readonly LightRefs Light = new LightRefs();
        public Mat Cover;

        public RegisterDialog(FaceEngine engine, int cameraIndex) : base(Palette.Dark)
        {
            this.engine = engine;
            this.cameraIndex = cameraIndex;
            Text = "Register Face";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new System.Drawing.Size(680, 590);

            Controls.Add(new Label { Text = $"Capture {Shots} shots of your face", ForeColor = P.Text, Font = Fonts.Ui(11.5f, FontStyle.Bold),
                                     Location = new System.Drawing.Point(20, 16), AutoSize = true });
            feed = new PictureBox { Location = new System.Drawing.Point(20, 50), Size = new System.Drawing.Size(640, 400),
                                    BackColor = Color.FromArgb(10, 10, 15), SizeMode = PictureBoxSizeMode.Zoom };
            Controls.Add(feed);
            for (int i = 0; i < Shots; i++)
            {
                dots[i] = new Label { Text = "○", ForeColor = P.Border, Font = Fonts.Ui(18f), AutoSize = true,
                                      Location = new System.Drawing.Point(260 + i * 34, 456) };
                Controls.Add(dots[i]);
            }
            status = new Label { Text = "Look at the camera, then click Capture", ForeColor = P.Muted, AutoSize = false,
                                 TextAlign = ContentAlignment.MiddleCenter, Location = new System.Drawing.Point(20, 500), Size = new System.Drawing.Size(640, 24) };
            Controls.Add(status);
            capture = Ui.Button(P, "📷  Capture", Color.White, P.AccentStrong);
            capture.Location = new System.Drawing.Point(250, 536);
            capture.Click += (s, e) => DoCapture();
            var cancel = Ui.Button(P, "Cancel", P.Text, P.Surface2);
            cancel.Location = new System.Drawing.Point(370, 536);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(capture); Controls.Add(cancel);
            CancelButton = cancel;
            FinishLayout();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            thread = new Thread(CameraLoop) { IsBackground = true };
            thread.Start();
        }

        void CameraLoop()
        {
            var cap = FaceEngine.OpenCamera(cameraIndex, 3);
            if (cap == null)
            {
                SafeInvoke(() => { status.Text = "⚠  Could not open the camera — check the camera index in Settings."; capture.Enabled = false; });
                return;
            }
            int n = 0;
            var boxes = new List<FaceBox>();
            try
            {
                using (var m = new Mat())
                {
                    while (!stop)
                    {
                        if (!cap.Read(m) || m.Empty()) { Thread.Sleep(50); continue; }
                        lock (frameLock) { last?.Dispose(); last = m.Clone(); }
                        if (++n % 2 == 0) { try { boxes = engine.DetectBoxes(m); } catch { } }
                        var items = new FrameItems { Image = FaceEngine.ToBitmap(m) };
                        foreach (var b in boxes) { items.Boxes.Add(b); items.Labels.Add("owner"); }
                        FaceDraw.Draw(items);
                        SafeInvoke(() => { var old = feed.Image; feed.Image = items.Image; old?.Dispose(); });
                        Thread.Sleep(80);
                    }
                }
            }
            finally
            {
                try { cap.Release(); cap.Dispose(); } catch { }
            }
        }

        void SafeInvoke(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        void DoCapture()
        {
            if (Embeddings.Count >= Shots) return;
            Mat frame;
            lock (frameLock) frame = last?.Clone();
            if (frame == null) { status.Text = "No frame yet — wait a moment."; return; }
            using (frame)
            {
                if (!FaceEngine.Quality(frame, out string reason, out _)) { status.Text = reason + " — improve lighting."; return; }
                var emb = engine.EmbedSingle(frame, out int count);
                if (emb == null)
                {
                    status.Text = count == 0 ? "No face detected — look at the camera." : $"{count} faces visible — only you should be in frame.";
                    return;
                }
                if (Embeddings.Count > 0 && FaceMath.MinCosineDistance(emb, Embeddings) > 0.55)
                {
                    status.Text = "This looks like a different person — keep the same person in frame.";
                    return;
                }
                Embeddings.Add(emb);
                try { engine.AddLightRefs(frame, Light); } catch { }
                if (Cover == null) Cover = frame.Clone();
            }
            int done = Embeddings.Count;
            dots[done - 1].Text = "●";
            dots[done - 1].ForeColor = P.Green;
            if (done >= Shots)
            {
                status.Text = $"All {Shots} shots captured!";
                capture.Enabled = false;
                var t = new System.Windows.Forms.Timer { Interval = 600 };
                t.Tick += (s, e) => { t.Stop(); DialogResult = DialogResult.OK; Close(); };
                t.Start();
            }
            else status.Text = $"Shot {done}/{Shots} ✓ — move slightly, then capture again";
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            stop = true;
            thread?.Join(2000);
            lock (frameLock) { last?.Dispose(); last = null; }
            base.OnFormClosing(e);
        }
    }

    /// <summary>One-time download of the two ONNX models (~38 MB).</summary>
    sealed class ModelDownloadForm : DarkForm
    {
        readonly ProgressBar bar1, bar2;
        readonly Label status;
        public bool Success { get; private set; }

        public ModelDownloadForm() : base(Palette.Dark)
        {
            Text = "Downloading Models";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ControlBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new System.Drawing.Size(420, 230);
            Controls.Add(new Label { Text = "Downloading face recognition models", ForeColor = P.Text, Font = Fonts.Ui(10.5f, FontStyle.Bold),
                                     Location = new System.Drawing.Point(28, 24), AutoSize = true });
            Controls.Add(new Label { Text = "One-time download (~38 MB). Please wait.", ForeColor = P.Muted, Location = new System.Drawing.Point(28, 50), AutoSize = true });
            Controls.Add(new Label { Text = "YuNet detector", ForeColor = P.Text, Location = new System.Drawing.Point(28, 86), AutoSize = true });
            bar1 = new ProgressBar { Location = new System.Drawing.Point(28, 108), Size = new System.Drawing.Size(364, 10) };
            Controls.Add(bar1);
            Controls.Add(new Label { Text = "SFace recognizer", ForeColor = P.Text, Location = new System.Drawing.Point(28, 130), AutoSize = true });
            bar2 = new ProgressBar { Location = new System.Drawing.Point(28, 152), Size = new System.Drawing.Size(364, 10) };
            Controls.Add(bar2);
            status = new Label { Text = "Starting…", ForeColor = P.Faint, Location = new System.Drawing.Point(28, 182), AutoSize = true };
            Controls.Add(status);
            FinishLayout();
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                Paths.EnsureDirs();
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
                {
                    status.Text = "Downloading YuNet detector…";
                    await Download(http, Paths.YuNetUrl, Paths.YuNetPath, bar1);
                    status.Text = "Downloading SFace recognizer…";
                    await Download(http, Paths.SFaceUrl, Paths.SFacePath, bar2);
                }
                Success = true;
                status.Text = "Done ✓";
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                DarkMessage.Show(this, P, "Download Failed", "Could not download the models:\n" + ex.Message + "\n\nCheck your internet connection and start FaceGuard again.");
                DialogResult = DialogResult.Cancel;
            }
            Close();
        }

        async Task Download(HttpClient http, string url, string dest, ProgressBar bar)
        {
            if (File.Exists(dest)) { bar.Value = 100; return; }
            string tmp = dest + ".part";
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
                    {
                        resp.EnsureSuccessStatusCode();
                        long total = resp.Content.Headers.ContentLength ?? -1;
                        using (var src = await resp.Content.ReadAsStreamAsync())
                        using (var dst = File.Create(tmp))
                        {
                            var buf = new byte[81920];
                            long read = 0;
                            int n;
                            while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                            {
                                await dst.WriteAsync(buf, 0, n);
                                read += n;
                                if (total > 0) bar.Value = (int)Math.Min(100, read * 100 / total);
                            }
                        }
                    }
                    if (File.Exists(dest)) File.Delete(dest);
                    File.Move(tmp, dest);
                    bar.Value = 100;
                    return;
                }
                catch when (attempt < 2)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    await Task.Delay(1000 * (1 << attempt));
                }
            }
        }
    }
}
