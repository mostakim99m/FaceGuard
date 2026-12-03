// Pure maths behind face detection/recognition, kept free of OpenCV so it can be
// unit-tested: YuNet (2023mar) output decoding + NMS, SFace alignment transform,
// cosine distance and frame-quality rules.
using System;
using System.Collections.Generic;

namespace Suite.Core
{
    public sealed class DetectedFace
    {
        public float X, Y, W, H, Score;
        public float[] Landmarks = new float[10];   // 5 points: (x, y) × 5
    }

    public static class FaceMath
    {
        public static readonly int[] Strides = { 8, 16, 32 };

        /// <summary>YuNet needs input sizes divisible by 32 (padding goes right/bottom).</summary>
        public static int PadTo32(int v) => (v + 31) / 32 * 32;

        /// <summary>
        /// Decode YuNet outputs (one array per stride for cls, obj, bbox[4], kps[10]),
        /// exactly as OpenCV's FaceDetectorYN does, then apply NMS.
        /// </summary>
        public static List<DetectedFace> DecodeYuNet(
            float[][] cls, float[][] obj, float[][] bbox, float[][] kps,
            int padW, int padH, float scoreThreshold, float nmsThreshold, int topK)
        {
            var faces = new List<DetectedFace>();
            for (int s = 0; s < Strides.Length; s++)
            {
                int stride = Strides[s];
                int cols = padW / stride, rows = padH / stride;
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        int idx = r * cols + c;
                        if (idx >= cls[s].Length || idx >= obj[s].Length) continue;
                        float clsScore = Clamp01(cls[s][idx]);
                        float objScore = Clamp01(obj[s][idx]);
                        float score = (float)Math.Sqrt(clsScore * objScore);
                        if (score < scoreThreshold) continue;

                        float cx = (c + bbox[s][idx * 4 + 0]) * stride;
                        float cy = (r + bbox[s][idx * 4 + 1]) * stride;
                        float w = (float)Math.Exp(bbox[s][idx * 4 + 2]) * stride;
                        float h = (float)Math.Exp(bbox[s][idx * 4 + 3]) * stride;
                        var f = new DetectedFace { X = cx - w / 2, Y = cy - h / 2, W = w, H = h, Score = score };
                        for (int n = 0; n < 5; n++)
                        {
                            f.Landmarks[2 * n] = (kps[s][idx * 10 + 2 * n] + c) * stride;
                            f.Landmarks[2 * n + 1] = (kps[s][idx * 10 + 2 * n + 1] + r) * stride;
                        }
                        faces.Add(f);
                    }
                }
            }
            return Nms(faces, nmsThreshold, topK);
        }

        static float Clamp01(float v) => v < 0 ? 0 : (v > 1 ? 1 : v);

        public static List<DetectedFace> Nms(List<DetectedFace> faces, float iouThreshold, int topK)
        {
            faces.Sort((a, b) => b.Score.CompareTo(a.Score));
            var keep = new List<DetectedFace>();
            foreach (var f in faces)
            {
                bool suppressed = false;
                foreach (var k in keep)
                {
                    if (IoU(f, k) > iouThreshold) { suppressed = true; break; }
                }
                if (!suppressed)
                {
                    keep.Add(f);
                    if (topK > 0 && keep.Count >= topK) break;
                }
            }
            return keep;
        }

        public static float IoU(DetectedFace a, DetectedFace b)
        {
            float ix = Math.Max(0, Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X));
            float iy = Math.Max(0, Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y));
            float inter = ix * iy;
            float union = a.W * a.H + b.W * b.H - inter;
            return union > 0 ? inter / union : 0;
        }

        /// <summary>SFace's canonical 112×112 landmark positions.</summary>
        public static readonly float[] SFaceTemplate =
        {
            38.2946f, 51.6963f, 73.5318f, 51.5014f, 56.0252f, 71.7366f,
            41.5493f, 92.3655f, 70.7299f, 92.2041f,
        };

        /// <summary>
        /// Least-squares similarity transform (rotation + uniform scale + shift, no reflection)
        /// mapping src points onto dst points. Returns [a, -b, tx, b, a, ty] (row-major 2×3).
        /// </summary>
        public static double[] SimilarityTransform(float[] src, float[] dst)
        {
            int n = src.Length / 2;
            double msx = 0, msy = 0, mdx = 0, mdy = 0;
            for (int k = 0; k < n; k++)
            {
                msx += src[2 * k]; msy += src[2 * k + 1];
                mdx += dst[2 * k]; mdy += dst[2 * k + 1];
            }
            msx /= n; msy /= n; mdx /= n; mdy /= n;

            double num1 = 0, num2 = 0, den = 0;
            for (int k = 0; k < n; k++)
            {
                double x = src[2 * k] - msx, y = src[2 * k + 1] - msy;
                double u = dst[2 * k] - mdx, v = dst[2 * k + 1] - mdy;
                num1 += x * u + y * v;
                num2 += x * v - y * u;
                den += x * x + y * y;
            }
            if (den < 1e-12) return new double[] { 1, 0, mdx - msx, 0, 1, mdy - msy };
            double a = num1 / den, b = num2 / den;
            double tx = mdx - (a * msx - b * msy);
            double ty = mdy - (b * msx + a * msy);
            return new double[] { a, -b, tx, b, a, ty };
        }

        public static float[] Normalize(float[] v)
        {
            double sum = 0;
            foreach (float x in v) sum += x * x;
            double norm = Math.Sqrt(sum) + 1e-10;
            var r = new float[v.Length];
            for (int i = 0; i < v.Length; i++) r[i] = (float)(v[i] / norm);
            return r;
        }

        /// <summary>Smallest cosine distance (1 − cos) between an embedding and any reference.</summary>
        public static double MinCosineDistance(float[] emb, IList<float[]> refs)
        {
            double best = double.NaN;
            foreach (var r in refs)
            {
                double dot = 0;
                int len = Math.Min(r.Length, emb.Length);
                for (int i = 0; i < len; i++) dot += r[i] * emb[i];
                double d = 1.0 - dot;
                if (double.IsNaN(best) || d < best) best = d;
            }
            return best;
        }

        /// <summary>Frame usability from grey-level mean / std-dev.</summary>
        public static bool AssessQuality(double mean, double std, out string reason)
        {
            if (mean < 30) { reason = $"Too dark (brightness={mean:0})"; return false; }
            if (mean > 230) { reason = $"Too bright (brightness={mean:0})"; return false; }
            if (std < 8) { reason = $"Camera covered / no contrast (std={std:0.0})"; return false; }
            reason = "OK";
            return true;
        }

        public static byte[] GammaLut(double gamma)
        {
            var lut = new byte[256];
            for (int i = 0; i < 256; i++)
                lut[i] = (byte)Math.Min(255, Math.Round(Math.Pow(i / 255.0, gamma) * 255));
            return lut;
        }

        /// <summary>("3:02", "PM", "Wednesday, 14 October")</summary>
        public static string[] Clock12h(DateTime now)
        {
            int hour = now.Hour % 12;
            if (hour == 0) hour = 12;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return new[]
            {
                $"{hour}:{now.Minute:00}",
                now.Hour < 12 ? "AM" : "PM",
                now.ToString("dddd", ci) + ", " + now.Day + " " + now.ToString("MMMM", ci),
            };
        }
    }
}
