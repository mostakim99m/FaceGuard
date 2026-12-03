// FaceGuard decision engine — decides when the camera is needed and when to
// lock / unlock. Pure logic (no camera, no UI) so it can be unit-tested.
using System;
using System.Collections.Generic;

namespace Suite.Core
{
    public struct FaceBox
    {
        public int X, Y, W, H;
        public FaceBox(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }

        public double IoU(FaceBox o)
        {
            double ix = Math.Max(0, Math.Min(X + W, o.X + o.W) - Math.Max(X, o.X));
            double iy = Math.Max(0, Math.Min(Y + H, o.Y + o.H) - Math.Max(Y, o.Y));
            double inter = ix * iy;
            double union = (double)W * H + (double)o.W * o.H - inter;
            return union > 0 ? inter / union : 0;
        }
    }

    /// <summary>One detected face and its best cosine distance to the owner (NaN = unknown).</summary>
    public struct FaceObs
    {
        public FaceBox Box;
        public double Dist;
        public FaceObs(FaceBox box, double dist) { Box = box; Dist = dist; }
        public bool HasDist => !double.IsNaN(Dist);
    }

    public sealed class PresenceConfig
    {
        public double DistanceThreshold = 0.40;
        public double StrangerThreshold = 0.65;
        public double MissingTimeout = 20;
        public double IdleTrigger = 4;
        public double SpotCheckInterval = 60;
        public bool LockOnExtraFace = false;
        public double DarkIdleTimeout = 60;
        public double DarkTimeoutMin = 0;
    }

    public enum PresenceAction { None, Lock, Unlock }

    public sealed class PresenceResult
    {
        public PresenceAction Action;
        public string Status;
        public string Reason;
        public List<string> Labels;
        public PresenceResult(PresenceAction a, string status, string reason, List<string> labels)
        {
            Action = a; Status = status; Reason = reason; Labels = labels ?? new List<string>();
        }
    }

    public sealed class PresenceLogic
    {
        public const int StrangerConfirmFrames = 3;
        public const int UnlockConfirmFrames = 2;
        public const double TrackGrace = 20.0;
        public const double CameraMinOn = 8.0;
        public const double GuestClearNoFace = 3.0;

        public bool Locked;
        public double LastPresent;
        public double LastOwnerMatch = double.NegativeInfinity;
        public FaceBox? OwnerBox;
        public int StrangerStreak;
        public int UnlockStreak;
        public bool GuestMode;
        public double? NoFaceSince;
        public double? BlindSince;
        public bool CamOpen;
        public double CamOpenedAt;

        public PresenceLogic(double now) { LastPresent = now; }

        // ── external events ──────────────────────────────────────────────
        public void OnLocked()
        {
            Locked = true;
            OwnerBox = null;
            UnlockStreak = 0;
            StrangerStreak = 0;
        }

        public void OnUnlocked(double now, bool manual)
        {
            Locked = false;
            LastPresent = now;
            StrangerStreak = 0;
            UnlockStreak = 0;
            GuestMode = manual;
        }

        public void CameraOpened(double now)
        {
            CamOpen = true;
            CamOpenedAt = now;
            OwnerBox = null;
            NoFaceSince = null;
        }

        public void CameraClosed()
        {
            CamOpen = false;
            OwnerBox = null;
            NoFaceSince = null;
        }

        // ── camera scheduling ────────────────────────────────────────────
        public bool OwnerRecent(double now, PresenceConfig cfg) =>
            (now - LastOwnerMatch) < cfg.SpotCheckInterval;

        public bool NeedCamera(double now, double idle, bool previewWanted, PresenceConfig cfg)
        {
            if (Locked || previewWanted) return true;
            if (CamOpen && (now - CamOpenedAt) < CameraMinOn) return true;
            if (idle >= cfg.IdleTrigger) return true;
            if (!OwnerRecent(now, cfg)) return true;
            return false;
        }

        public void OnCameraOffTick(double now)
        {
            if (!Locked) LastPresent = now;
        }

        // ── darkness: camera sees nothing ────────────────────────────────
        PresenceResult OnBlind(double now, string reason, PresenceConfig cfg, double idle)
        {
            OwnerBox = null;
            StrangerStreak = 0;
            UnlockStreak = 0;
            if (BlindSince == null) BlindSince = now;
            if (Locked)
                return new PresenceResult(PresenceAction.None, "Locked", reason + " — can't check face, use password", null);

            double darkT = cfg.DarkTimeoutMin * 60.0;
            double blindFor = now - BlindSince.Value;
            if (darkT > 0 && blindFor >= darkT)
            {
                OnLocked();
                return new PresenceResult(PresenceAction.Lock, "Dark for too long",
                    $"{reason} for {blindFor / 60:0} min", null);
            }
            if (idle >= cfg.DarkIdleTimeout)
            {
                OnLocked();
                return new PresenceResult(PresenceAction.Lock, "Dark + no input",
                    $"no keyboard/mouse for {idle:0}s", null);
            }
            LastPresent = now;
            string extra = darkT > 0 ? $" · locks in {(darkT - blindFor) / 60:0.0} min" : "";
            return new PresenceResult(PresenceAction.None, "Can't see (dark)",
                $"input {idle:0}s ago — locks after {cfg.DarkIdleTimeout:0}s without input{extra}", null);
        }

        // ── one analysed frame ───────────────────────────────────────────
        public PresenceResult OnFrame(double now, IList<FaceObs> faces, bool frameOk, string qualityReason,
                                      PresenceConfig cfg, bool lowLight = false, double idle = 0)
        {
            if (!frameOk) return OnBlind(now, qualityReason, cfg, idle);
            BlindSince = null;

            double matchT = cfg.DistanceThreshold;
            double strangerT = lowLight ? double.PositiveInfinity : cfg.StrangerThreshold;

            var labels = new List<string>();
            int bestOwner = -1, trackedIdx = -1, strangers = 0;
            for (int i = 0; i < faces.Count; i++)
            {
                var f = faces[i];
                string lab;
                if (f.HasDist && f.Dist <= matchT)
                {
                    lab = "owner";
                    if (bestOwner < 0 || f.Dist < faces[bestOwner].Dist) bestOwner = i;
                }
                else if (f.HasDist && f.Dist >= strangerT)
                {
                    lab = "stranger";
                    strangers++;
                }
                else if (!Locked && OwnerBox.HasValue && (now - LastOwnerMatch) <= TrackGrace
                         && f.Box.IoU(OwnerBox.Value) >= 0.3)
                {
                    lab = "tracked";
                    if (trackedIdx < 0) trackedIdx = i;
                }
                else lab = "unknown";
                labels.Add(lab);
            }

            double bestDist = double.NaN;
            foreach (var f in faces)
                if (f.HasDist && (double.IsNaN(bestDist) || f.Dist < bestDist)) bestDist = f.Dist;
            string distTxt = double.IsNaN(bestDist) ? "" : $"dist={bestDist:0.000}";

            // A frame without any face breaks tracking (a seat change always passes through this).
            if (faces.Count > 0) NoFaceSince = null;
            else
            {
                if (NoFaceSince == null) NoFaceSince = now;
                OwnerBox = null;
                if (GuestMode && (now - NoFaceSince.Value) >= GuestClearNoFace) GuestMode = false;
            }

            // ── Locked: only a real, repeated owner match unlocks ──
            if (Locked)
            {
                if (bestOwner >= 0)
                {
                    UnlockStreak++;
                    if (UnlockStreak >= UnlockConfirmFrames)
                    {
                        Locked = false;
                        UnlockStreak = 0;
                        StrangerStreak = 0;
                        GuestMode = false;
                        OwnerBox = faces[bestOwner].Box;
                        LastOwnerMatch = now;
                        LastPresent = now;
                        return new PresenceResult(PresenceAction.Unlock, "Owner recognised", distTxt, labels);
                    }
                    return new PresenceResult(PresenceAction.None, "Verifying owner…", distTxt, labels);
                }
                UnlockStreak = 0;
                string reason;
                if (faces.Count == 0) reason = "No face visible";
                else if (strangers > 0) reason = $"Unknown person ({distTxt})";
                else reason = $"Not recognised ({distTxt})";
                return new PresenceResult(PresenceAction.None, "Locked", reason, labels);
            }

            // ── Unlocked ──
            if (bestOwner >= 0)
            {
                LastOwnerMatch = now;
                OwnerBox = faces[bestOwner].Box;
                GuestMode = false;
            }
            else if (trackedIdx >= 0) OwnerBox = faces[trackedIdx].Box;

            bool ownerPresent = bestOwner >= 0 || trackedIdx >= 0;
            if (ownerPresent || (GuestMode && faces.Count > 0)) LastPresent = now;

            bool strangerCounts = strangers > 0 && !GuestMode && (!ownerPresent || cfg.LockOnExtraFace);
            StrangerStreak = strangerCounts ? StrangerStreak + 1 : 0;
            if (StrangerStreak >= StrangerConfirmFrames)
            {
                OnLocked();
                return new PresenceResult(PresenceAction.Lock, "Stranger detected", distTxt, labels);
            }

            double absent = now - LastPresent;
            if (!ownerPresent && absent >= cfg.MissingTimeout)
            {
                OnLocked();
                string why = faces.Count == 0 ? "no face" : "face not recognised";
                return new PresenceResult(PresenceAction.Lock, $"Owner absent {absent:0}s", why, labels);
            }

            if (bestOwner >= 0)
            {
                string extra = strangers > 0 ? $" · +{strangers} unknown" : "";
                return new PresenceResult(PresenceAction.None, "Owner present", distTxt + extra, labels);
            }
            if (trackedIdx >= 0) return new PresenceResult(PresenceAction.None, "Owner present", "tracking", labels);
            if (GuestMode && faces.Count > 0)
                return new PresenceResult(PresenceAction.None, "Guest (password unlock)", distTxt, labels);
            if (strangers > 0)
                return new PresenceResult(PresenceAction.None, "Stranger in view", distTxt + " · confirming", labels);
            if (faces.Count == 0)
                return new PresenceResult(PresenceAction.None, $"Absent {absent:0}s", "No face visible", labels);
            return new PresenceResult(PresenceAction.None, $"Absent {absent:0}s", $"Face not recognised ({distTxt})", labels);
        }
    }
}
