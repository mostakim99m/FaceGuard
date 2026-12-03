// Camera access and face detection / recognition with OpenCvSharp.
// Detection: YuNet ONNX. Recognition: SFace ONNX. Decoding and alignment maths
// live in Suite.Core.FaceMath (unit-tested); this file only moves pixels.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using OpenCvSharp;
using OpenCvSharp.Dnn;
using Suite.Core;
using Suite.Shared;

namespace FaceGuard
{
    sealed class FaceEngine : IDisposable
    {
        const int DetWidth = 640;
        const float ScoreThreshold = 0.6f, NmsThreshold = 0.3f;
        const int TopK = 5;

        static readonly string[] YuNetOutputs =
        {
            "cls_8", "cls_16", "cls_32", "obj_8", "obj_16", "obj_32",
            "bbox_8", "bbox_16", "bbox_32", "kps_8", "kps_16", "kps_32",
        };

        readonly object dnnLock = new object();
        readonly object embLock = new object();
        Net detector, recognizer;
        List<float[]> owner = new List<float[]>();

        public string LoadError { get; private set; }

        public FaceEngine()
        {
            LoadEmbeddings();
            LoadModels();
        }

        public void LoadModels()
        {
            LoadError = null;
            try
            {
                if (detector == null && File.Exists(Paths.YuNetPath)) detector = CvDnn.ReadNetFromOnnx(Paths.YuNetPath);
                if (recognizer == null && File.Exists(Paths.SFacePath)) recognizer = CvDnn.ReadNetFromOnnx(Paths.SFacePath);
            }
            catch (Exception ex)
            {
                LoadError = ex.Message;
            }
        }

        public bool Ready => detector != null && recognizer != null;
        public bool HasOwner { get { lock (embLock) return owner.Count > 0; } }
        public int ShotCount { get { lock (embLock) return owner.Count; } }

        // ── embeddings on disk (DPAPI-encrypted float32, same as Python) ───
        void LoadEmbeddings()
        {
            owner = new List<float[]>();
            if (!File.Exists(Paths.EmbeddingFile)) return;
            try
            {
                byte[] raw = File.ReadAllBytes(Paths.EmbeddingFile);
                byte[] plain;
                try { plain = Win32.Unprotect(raw); }
                catch { plain = StripNpyHeader(raw); }      // unencrypted numpy file (no pywin32)
                int n = plain.Length / (128 * 4);
                for (int i = 0; i < n; i++)
                {
                    var v = new float[128];
                    Buffer.BlockCopy(plain, i * 512, v, 0, 512);
                    owner.Add(FaceMath.Normalize(v));
                }
            }
            catch { owner = new List<float[]>(); }
        }

        static byte[] StripNpyHeader(byte[] raw)
        {
            if (raw.Length > 10 && raw[0] == 0x93 && raw[1] == (byte)'N')
            {
                int major = raw[6];
                int headerLen = major == 1 ? raw[8] | (raw[9] << 8) : BitConverter.ToInt32(raw, 8);
                int start = (major == 1 ? 10 : 12) + headerLen;
                var r = new byte[raw.Length - start];
                Buffer.BlockCopy(raw, start, r, 0, r.Length);
                return r;
            }
            return raw;
        }

        public void SaveEmbeddings(List<float[]> embs, Mat cover)
        {
            var list = new List<float[]>();
            foreach (var e in embs) list.Add(FaceMath.Normalize(e));
            byte[] plain = new byte[list.Count * 512];
            for (int i = 0; i < list.Count; i++) Buffer.BlockCopy(list[i], 0, plain, i * 512, 512);
            Paths.EnsureDirs();
            File.WriteAllBytes(Paths.EmbeddingFile, Win32.Protect(plain));
            if (cover != null && !cover.Empty()) Cv2.ImWrite(Paths.OwnerImageFile, cover);
            lock (embLock) owner = list;
        }

        // ── detection / recognition ──────────────────────────────────────
        Mat Fit(Mat frame, out double scale)
        {
            if (frame.Width == DetWidth) { scale = 1; return frame.Clone(); }
            scale = DetWidth / (double)frame.Width;
            var small = new Mat();
            Cv2.Resize(frame, small, new OpenCvSharp.Size(DetWidth, Math.Max(1, (int)Math.Round(frame.Height * scale))));
            return small;
        }

        static float[] ToArray(Mat m)
        {
            int n = (int)m.Total();
            var a = new float[n];
            if (n > 0) Marshal.Copy(m.Data, a, 0, n);
            return a;
        }

        List<DetectedFace> DetectSmall(Mat small)
        {
            int w = small.Width, h = small.Height;
            int padW = FaceMath.PadTo32(w), padH = FaceMath.PadTo32(h);
            using (var padded = new Mat())
            {
                Cv2.CopyMakeBorder(small, padded, 0, padH - h, 0, padW - w, BorderTypes.Constant, new Scalar(0, 0, 0));
                using (var blob = CvDnn.BlobFromImage(padded, 1.0, new OpenCvSharp.Size(padW, padH), new Scalar(0, 0, 0), false, false))
                {
                    var outs = new Mat[YuNetOutputs.Length];
                    for (int i = 0; i < outs.Length; i++) outs[i] = new Mat();
                    try
                    {
                        lock (dnnLock)
                        {
                            detector.SetInput(blob);
                            detector.Forward(outs, YuNetOutputs);
                        }
                        float[][] cls = new float[3][], obj = new float[3][], bbox = new float[3][], kps = new float[3][];
                        for (int s = 0; s < 3; s++)
                        {
                            cls[s] = ToArray(outs[s]);
                            obj[s] = ToArray(outs[3 + s]);
                            bbox[s] = ToArray(outs[6 + s]);
                            kps[s] = ToArray(outs[9 + s]);
                        }
                        return FaceMath.DecodeYuNet(cls, obj, bbox, kps, padW, padH, ScoreThreshold, NmsThreshold, TopK);
                    }
                    finally
                    {
                        foreach (var o in outs) o.Dispose();
                    }
                }
            }
        }

        float[] EmbedSmall(Mat small, DetectedFace f)
        {
            double[] t = FaceMath.SimilarityTransform(f.Landmarks, FaceMath.SFaceTemplate);
            using (var m = new Mat(2, 3, MatType.CV_64FC1))
            using (var aligned = new Mat())
            {
                for (int k = 0; k < 6; k++) m.Set<double>(k / 3, k % 3, t[k]);
                Cv2.WarpAffine(small, aligned, m, new OpenCvSharp.Size(112, 112));
                using (var blob = CvDnn.BlobFromImage(aligned, 1.0, new OpenCvSharp.Size(112, 112), new Scalar(0, 0, 0), true, false))
                {
                    lock (dnnLock)
                    {
                        recognizer.SetInput(blob);
                        using (var feat = recognizer.Forward())
                            return FaceMath.Normalize(ToArray(feat));
                    }
                }
            }
        }

        static FaceBox ToBox(DetectedFace f, double scale) =>
            new FaceBox((int)(f.X / scale), (int)(f.Y / scale), (int)(f.W / scale), (int)(f.H / scale));

        /// <summary>Every face with its best cosine distance to the owner (NaN if not computable).</summary>
        public List<FaceObs> Analyze(Mat frame)
        {
            var result = new List<FaceObs>();
            if (!Ready || frame == null || frame.Empty()) return result;
            List<float[]> refs;
            lock (embLock) refs = owner;
            using (var small = Fit(frame, out double scale))
            {
                foreach (var f in DetectSmall(small))
                {
                    double dist = double.NaN;
                    if (refs.Count > 0)
                    {
                        try { dist = FaceMath.MinCosineDistance(EmbedSmall(small, f), refs); }
                        catch { dist = double.NaN; }
                    }
                    result.Add(new FaceObs(ToBox(f, scale), dist));
                }
            }
            return result;
        }

        /// <summary>Fast detection only, boxes in frame coordinates.</summary>
        public List<FaceBox> DetectBoxes(Mat frame)
        {
            var r = new List<FaceBox>();
            if (detector == null || frame == null || frame.Empty()) return r;
            using (var small = Fit(frame, out double scale))
                foreach (var f in DetectSmall(small)) r.Add(ToBox(f, scale));
            return r;
        }

        /// <summary>For registration: an embedding when exactly one face is visible.</summary>
        public float[] EmbedSingle(Mat frame, out int faceCount)
        {
            faceCount = 0;
            if (!Ready) return null;
            using (var small = Fit(frame, out _))
            {
                var faces = DetectSmall(small);
                faceCount = faces.Count;
                if (faces.Count != 1) return null;
                try { return EmbedSmall(small, faces[0]); } catch { return null; }
            }
        }

        // ── image helpers ────────────────────────────────────────────────
        public static bool Quality(Mat frame, out string reason, out double brightness)
        {
            using (var gray = new Mat())
            {
                Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);
                Cv2.MeanStdDev(gray, out Scalar mean, out Scalar std);
                brightness = mean.Val0;
                return FaceMath.AssessQuality(mean.Val0, std.Val0, out reason);
            }
        }

        static readonly byte[] Gamma = FaceMath.GammaLut(0.6);

        /// <summary>Brighten a dim frame (gamma + CLAHE on luminance) — the screen usually still lights your face.</summary>
        public static Mat EnhanceLowLight(Mat frame)
        {
            var result = new Mat();
            using (var lut = new Mat(1, 256, MatType.CV_8UC1))
            using (var bright = new Mat())
            using (var lab = new Mat())
            using (var clahe = Cv2.CreateCLAHE(3.0, new OpenCvSharp.Size(8, 8)))
            {
                for (int i = 0; i < 256; i++) lut.Set<byte>(0, i, Gamma[i]);
                Cv2.LUT(frame, lut, bright);
                Cv2.CvtColor(bright, lab, ColorConversionCodes.BGR2Lab);
                Mat[] ch = Cv2.Split(lab);
                try
                {
                    clahe.Apply(ch[0], ch[0]);
                    using (var merged = new Mat())
                    {
                        Cv2.Merge(ch, merged);
                        Cv2.CvtColor(merged, result, ColorConversionCodes.Lab2BGR);
                    }
                }
                finally
                {
                    foreach (var c in ch) c.Dispose();
                }
            }
            return result;
        }

        /// <summary>BGR Mat → 24-bit Bitmap (GDI+ stores 24bpp as BGR, so rows copy directly).</summary>
        public static Bitmap ToBitmap(Mat bgr)
        {
            int w = bgr.Width, h = bgr.Height;
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                long step = bgr.Step();
                var row = new byte[w * 3];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(new IntPtr(bgr.Data.ToInt64() + y * step), row, 0, row.Length);
                    Marshal.Copy(row, 0, new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), row.Length);
                }
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }

        /// <summary>Open a camera (DirectShow first). Discards warm-up frames — the first ones are often dark.</summary>
        public static VideoCapture OpenCamera(int index, int warmupFrames)
        {
            foreach (var api in new[] { VideoCaptureAPIs.DSHOW, VideoCaptureAPIs.ANY })
            {
                VideoCapture cap = null;
                try
                {
                    cap = new VideoCapture(index, api);
                    if (cap.IsOpened())
                    {
                        using (var m = new Mat())
                        {
                            if (cap.Read(m) && !m.Empty())
                            {
                                for (int i = 0; i < warmupFrames; i++) cap.Read(m);
                                return cap;
                            }
                        }
                    }
                }
                catch { }
                cap?.Dispose();
            }
            return null;
        }

        public void Dispose()
        {
            detector?.Dispose();
            recognizer?.Dispose();
        }
    }
}
