// Background camera loops. MonitorWorker owns the camera while monitoring runs;
// PreviewWorker shows the live feed when monitoring is stopped. Callbacks run on
// the worker thread — the UI marshals them with BeginInvoke.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using OpenCvSharp;
using Suite.Core;
using Suite.Shared;

namespace FaceGuard
{
    sealed class FrameItems
    {
        public Bitmap Image;
        public List<FaceBox> Boxes = new List<FaceBox>();
        public List<string> Labels = new List<string>();
    }

    static class Clock
    {
        public static double Now => OverlayGuard.UnixNow();
    }

    sealed class MonitorWorker
    {
        const double ActiveTick = 0.35, IdleTick = 0.30, SnapshotGap = 0.25;
        const int SnapshotFrames = 3;

        readonly FaceEngine engine;
        readonly Func<FgSettings> settings;
        readonly Func<bool> previewWanted;
        readonly PresenceLogic logic = new PresenceLogic(Clock.Now);
        readonly ManualResetEvent stopEvent = new ManualResetEvent(false);
        readonly object evLock = new object();
        readonly List<(bool locked, bool manual)> events = new List<(bool, bool)>();
        Thread thread;
        VideoCapture cap;
        double nextCheck;
        (string, string) lastStatus;

        public Action<string, string> Status;
        public Action<int, double, double> Stats;       // faces, best distance (NaN), brightness
        public Action<bool> CameraState;
        public Action<FrameItems> Frame;
        public Action<string> LockRequested;
        public Action UnlockRequested;
        public Action<string> Log;

        public MonitorWorker(FaceEngine engine, Func<FgSettings> settings, Func<bool> previewWanted)
        {
            this.engine = engine;
            this.settings = settings;
            this.previewWanted = previewWanted;
        }

        public bool IsRunning => thread != null && thread.IsAlive;

        public void Start()
        {
            thread = new Thread(Run) { IsBackground = true, Name = "FaceGuard monitor" };
            thread.Start();
        }

        public void Stop()
        {
            stopEvent.Set();
            thread?.Join(4000);
        }

        public void SetLocked(bool locked, bool manual = false)
        {
            lock (evLock) events.Add((locked, manual));
        }

        bool Wait(double seconds) => stopEvent.WaitOne(TimeSpan.FromSeconds(Math.Max(0, seconds)));

        void DrainEvents(double now)
        {
            List<(bool locked, bool manual)> evs;
            lock (evLock) { evs = new List<(bool, bool)>(events); events.Clear(); }
            foreach (var e in evs)
            {
                if (e.locked) logic.OnLocked(); else logic.OnUnlocked(now, e.manual);
                nextCheck = 0;   // lock state changed → check again right away
            }
        }

        void EmitStatus(string status, string reason)
        {
            if (lastStatus.Item1 == status && lastStatus.Item2 == reason) return;
            lastStatus = (status, reason);
            Status?.Invoke(status, reason);
        }

        bool OpenCam(FgSettings cfg)
        {
            cap = FaceEngine.OpenCamera(cfg.CameraIndex, 6);
            if (cap == null)
            {
                EmitStatus("Camera error", "Cannot open camera — retrying");
                return false;
            }
            logic.CameraOpened(Clock.Now);
            CameraState?.Invoke(true);
            return true;
        }

        void CloseCam()
        {
            if (cap == null) return;
            try { cap.Release(); cap.Dispose(); } catch { }
            cap = null;
            logic.CameraClosed();
            CameraState?.Invoke(false);
        }

        Mat ReadFrame()
        {
            var m = new Mat();
            if (cap.Read(m) && !m.Empty() && m.Channels() == 3) return m;
            m.Dispose();
            return null;
        }

        /// <summary>Analyse one frame, report it and act. Returns the action and labels.</summary>
        PresenceResult Process(Mat frame, FgSettings cfg, bool preview)
        {
            bool ok = FaceEngine.Quality(frame, out string qreason, out double brightness);
            bool lowLight = false;
            List<FaceObs> faces;
            if (ok) faces = engine.Analyze(frame);
            else
            {
                // Dark room: the laptop screen often still lights the face.
                faces = engine.Analyze(frame);
                if (faces.Count == 0)
                    using (var bright = FaceEngine.EnhanceLowLight(frame)) faces = engine.Analyze(bright);
                if (faces.Count > 0) { ok = true; lowLight = true; }
            }
            var r = logic.OnFrame(Clock.Now, faces, ok, qreason, cfg.ToPresence(), lowLight, Win32.IdleSeconds());
            string reason = lowLight ? (string.IsNullOrEmpty(r.Reason) ? "low light" : r.Reason + " · low light") : r.Reason;
            EmitStatus(r.Status, reason);

            double best = double.NaN;
            foreach (var f in faces) if (f.HasDist && (double.IsNaN(best) || f.Dist < best)) best = f.Dist;
            Stats?.Invoke(faces.Count, best, brightness);

            if (preview && Frame != null)
            {
                var items = new FrameItems { Image = FaceEngine.ToBitmap(frame) };
                for (int i = 0; i < faces.Count; i++)
                {
                    items.Boxes.Add(faces[i].Box);
                    items.Labels.Add(i < r.Labels.Count ? r.Labels[i] : "unknown");
                }
                Frame(items);
            }

            if (r.Action == PresenceAction.Lock)
            {
                Log?.Invoke($"{r.Status} ({r.Reason}) — locking.");
                LockRequested?.Invoke(r.Status);
            }
            else if (r.Action == PresenceAction.Unlock)
            {
                Log?.Invoke($"Owner recognised ({r.Reason}) — unlocking.");
                UnlockRequested?.Invoke();
            }
            return r;
        }

        void Run()
        {
            Log?.Invoke("Monitor started.");
            try
            {
                while (!stopEvent.WaitOne(0))
                {
                    var cfg = settings();
                    double now = Clock.Now;
                    DrainEvents(now);
                    double idle = Win32.IdleSeconds();
                    bool preview = previewWanted();
                    bool continuous = cfg.CameraMode == "continuous" || preview;   // live preview needs a running camera
                    try
                    {
                        if (continuous) ContinuousStep(cfg, now, idle, preview);
                        else { CloseCam(); SnapshotStep(cfg, now, idle); }
                    }
                    catch (Exception ex)
                    {
                        Log?.Invoke("⚠  Monitor error: " + ex.Message);
                        CloseCam();
                        Wait(1.0);
                    }
                }
            }
            finally
            {
                CloseCam();
                CameraState?.Invoke(false);
                Log?.Invoke("Monitor stopped.");
            }
        }

        // Snapshot mode (like the original app): open → up to 3 frames → close.
        void SnapshotStep(FgSettings cfg, double now, double idle)
        {
            var pcfg = cfg.ToPresence();
            if (!logic.Locked && idle < cfg.IdleTrigger && logic.OwnerRecent(now, pcfg))
            {
                logic.OnCameraOffTick(now);
                EmitStatus("Owner active", "Camera off — you are using keyboard/mouse");
                Wait(IdleTick);
                return;
            }
            if (now < nextCheck)
            {
                double left = nextCheck - now;
                EmitStatus(logic.Locked ? "Locked" : "Waiting", $"Camera off · next check in {left:0}s");
                Wait(Math.Min(IdleTick, left));
                return;
            }
            if (!OpenCam(cfg)) { Wait(2.0); return; }
            try
            {
                for (int i = 0; i < SnapshotFrames && !stopEvent.WaitOne(0); i++)
                {
                    using (var frame = ReadFrame())
                    {
                        if (frame == null) break;
                        var r = Process(frame, cfg, false);
                        if (r.Action != PresenceAction.None) break;
                        if (!logic.Locked && r.Labels.Contains("owner")) break;   // confirmed — done
                    }
                    Wait(SnapshotGap);
                }
            }
            finally { CloseCam(); }
            double interval = logic.Locked ? cfg.LockCheckInterval : cfg.CheckInterval;
            nextCheck = Clock.Now + Math.Max(1.0, interval);
        }

        // Continuous mode: camera stays on while needed, ~3 checks per second.
        void ContinuousStep(FgSettings cfg, double now, double idle, bool preview)
        {
            if (!logic.NeedCamera(now, idle, preview, cfg.ToPresence()))
            {
                CloseCam();
                logic.OnCameraOffTick(now);
                EmitStatus("Owner active", "Camera off — you are using keyboard/mouse");
                Wait(IdleTick);
                return;
            }
            if (cap == null && !OpenCam(cfg)) { Wait(2.0); return; }
            using (var frame = ReadFrame())
            {
                if (frame == null)
                {
                    CloseCam();
                    EmitStatus("Camera error", "Frame read failed — reopening");
                    Wait(1.0);
                    return;
                }
                Process(frame, cfg, preview);
            }
            Wait(ActiveTick);
        }
    }

    /// <summary>Live dashboard preview while monitoring is stopped (detection only, every 6th frame).</summary>
    sealed class PreviewWorker
    {
        readonly FaceEngine engine;
        readonly int cameraIndex;
        readonly ManualResetEvent stopEvent = new ManualResetEvent(false);
        Thread thread;

        public Action<FrameItems> Frame;
        public Action<bool> CameraState;
        public Action<int> FaceCount;
        public Action Failed;

        public PreviewWorker(FaceEngine engine, int cameraIndex)
        {
            this.engine = engine;
            this.cameraIndex = cameraIndex;
        }

        public void Start()
        {
            thread = new Thread(Run) { IsBackground = true, Name = "FaceGuard preview" };
            thread.Start();
        }

        public void Stop()
        {
            stopEvent.Set();
            thread?.Join(3000);
        }

        void Run()
        {
            var cap = FaceEngine.OpenCamera(cameraIndex, 2);
            if (cap == null) { Failed?.Invoke(); return; }
            CameraState?.Invoke(true);
            var boxes = new List<FaceBox>();
            int n = 0;
            try
            {
                using (var m = new Mat())
                {
                    while (!stopEvent.WaitOne(0))
                    {
                        if (!cap.Read(m) || m.Empty()) { stopEvent.WaitOne(200); continue; }
                        if (++n % 6 == 0 && engine.Ready)
                        {
                            try { boxes = engine.DetectBoxes(m); FaceCount?.Invoke(boxes.Count); } catch { }
                        }
                        var items = new FrameItems { Image = FaceEngine.ToBitmap(m) };
                        foreach (var b in boxes) { items.Boxes.Add(b); items.Labels.Add("unknown"); }
                        Frame?.Invoke(items);
                        stopEvent.WaitOne(100);
                    }
                }
            }
            finally
            {
                try { cap.Release(); cap.Dispose(); } catch { }
                CameraState?.Invoke(false);
            }
        }
    }
}
