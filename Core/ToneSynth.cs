// EyeGuardian sound sets: small melodies synthesised in code (no sound files needed).
// Pure logic: produces a 16-bit mono PCM .wav in memory.
using System;
using System.Collections.Generic;
using System.IO;

namespace Suite.Core
{
    public enum Timbre { Chime, Bell, Marimba, Glass, Digital }

    public enum SoundKind { Alert, Lock, Unlock }

    /// <summary>One note: frequency (Hz), start and length (ms), loudness 0..1.</summary>
    public struct Note
    {
        public double Freq, StartMs, LengthMs, Gain;
        public Note(double freq, double startMs, double lengthMs, double gain = 1) { Freq = freq; StartMs = startMs; LengthMs = lengthMs; Gain = gain; }
    }

    public sealed class SoundSet
    {
        public string Id, Label;
        public Timbre Timbre;
        public bool UsesBeep;                    // "Classic": the old PC-speaker style beeps
        public Note[] Alert, Lock, Unlock;

        public Note[] Get(SoundKind k) => k == SoundKind.Alert ? Alert : k == SoundKind.Lock ? Lock : Unlock;
    }

    public static class SoundSets
    {
        // note frequencies
        const double C4 = 261.63, E4 = 329.63, G4 = 392.00, A4 = 440.00, C5 = 523.25, D5 = 587.33, E5 = 659.25,
                     G5 = 783.99, A5 = 880.00, C6 = 1046.50, E6 = 1318.51;

        public const string Default = "chime";

        public static readonly SoundSet[] All =
        {
            new SoundSet { Id = "chime", Label = "Soft Chime", Timbre = Timbre.Chime,
                Alert  = new[] { new Note(G5, 0, 500, .7), new Note(G5, 260, 600, .5) },
                Lock   = new[] { new Note(E5, 0, 700), new Note(C5, 280, 1100) },                          // falling: rest now
                Unlock = new[] { new Note(C5, 0, 500), new Note(E5, 160, 500), new Note(G5, 320, 1000) } }, // rising: back to work
            new SoundSet { Id = "bell", Label = "Temple Bell", Timbre = Timbre.Bell,
                Alert  = new[] { new Note(E5, 0, 1400, .6) },
                Lock   = new[] { new Note(A4, 0, 2200) },
                Unlock = new[] { new Note(A4, 0, 1200, .8), new Note(E5, 450, 1800) } },
            new SoundSet { Id = "marimba", Label = "Marimba", Timbre = Timbre.Marimba,
                Alert  = new[] { new Note(E5, 0, 300, .8), new Note(E5, 180, 300, .8) },
                Lock   = new[] { new Note(G4, 0, 400), new Note(E4, 150, 400), new Note(C4, 300, 700) },
                Unlock = new[] { new Note(C5, 0, 300), new Note(E5, 120, 300), new Note(G5, 240, 300), new Note(C6, 360, 600) } },
            new SoundSet { Id = "glass", Label = "Glass", Timbre = Timbre.Glass,
                Alert  = new[] { new Note(C6, 0, 900, .6) },
                Lock   = new[] { new Note(C6, 0, 800, .8), new Note(G5, 300, 1300) },
                Unlock = new[] { new Note(G5, 0, 600, .8), new Note(C6, 200, 700), new Note(E6, 400, 1300, .8) } },
            new SoundSet { Id = "digital", Label = "Digital", Timbre = Timbre.Digital,
                Alert  = new[] { new Note(C6, 0, 90, .6), new Note(C6, 160, 90, .6) },
                Lock   = new[] { new Note(A5, 0, 120), new Note(D5, 170, 220) },
                Unlock = new[] { new Note(D5, 0, 110), new Note(A5, 150, 110), new Note(C6, 300, 220) } },
            new SoundSet { Id = "classic", Label = "Classic Beep", UsesBeep = true,
                Alert  = new[] { new Note(660, 0, 120), new Note(880, 120, 180) },
                Lock   = new[] { new Note(784, 0, 150), new Note(523, 150, 250) },
                Unlock = new[] { new Note(523, 0, 150), new Note(659, 150, 150), new Note(784, 300, 250) } },
        };

        public static SoundSet Find(string id)
        {
            foreach (var s in All) if (string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) return s;
            return All[0];
        }
    }

    public static class ToneSynth
    {
        public const int Rate = 44100;

        /// <summary>Renders the notes with the given timbre into a .wav file (bytes).</summary>
        public static byte[] RenderWav(Timbre timbre, IList<Note> notes, double volume = 0.25)
        {
            double endMs = 0;
            foreach (var n in notes) endMs = Math.Max(endMs, n.StartMs + n.LengthMs);
            int total = (int)(Rate * (endMs + 40) / 1000.0);
            var buf = new double[total];

            foreach (var n in notes)
            {
                int start = (int)(Rate * n.StartMs / 1000.0);
                int len = Math.Min(total - start, (int)(Rate * n.LengthMs / 1000.0));
                for (int i = 0; i < len; i++)
                {
                    double t = (double)i / Rate;
                    buf[start + i] += n.Gain * Sample(timbre, n.Freq, t, n.LengthMs / 1000.0);
                }
            }

            double peak = 1e-9;
            foreach (var v in buf) peak = Math.Max(peak, Math.Abs(v));
            double scale = volume / peak;

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                int dataBytes = total * 2;
                w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                w.Write(36 + dataBytes);
                w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                w.Write(16);                 // fmt chunk size
                w.Write((short)1);           // PCM
                w.Write((short)1);           // mono
                w.Write(Rate);
                w.Write(Rate * 2);           // byte rate
                w.Write((short)2);           // block align
                w.Write((short)16);          // bits
                w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                w.Write(dataBytes);
                foreach (var v in buf) w.Write((short)Math.Round(Math.Max(-1, Math.Min(1, v * scale)) * 32767));
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>One sample of a note at time t (s) into it; len = note length (s).</summary>
        static double Sample(Timbre timbre, double f, double t, double len)
        {
            double attack = Math.Min(1, t / 0.006);                          // 6 ms fade-in: no clicks
            double release = Math.Min(1, Math.Max(0, (len - t) / 0.03));      // 30 ms fade-out
            double env = attack * release;
            double w = 2 * Math.PI * f * t;
            switch (timbre)
            {
                case Timbre.Chime:
                    return env * (Math.Sin(w) * Math.Exp(-t / 0.55)
                                + 0.35 * Math.Sin(2 * w) * Math.Exp(-t / 0.30)
                                + 0.12 * Math.Sin(3 * w) * Math.Exp(-t / 0.18));
                case Timbre.Bell:   // inharmonic partials, long ring
                    return env * (Math.Sin(w) * Math.Exp(-t / 1.1)
                                + 0.55 * Math.Sin(2.0 * w) * Math.Exp(-t / 0.7)
                                + 0.35 * Math.Sin(2.76 * w) * Math.Exp(-t / 0.45)
                                + 0.15 * Math.Sin(5.4 * w) * Math.Exp(-t / 0.2));
                case Timbre.Marimba: // woody, short
                    return env * (Math.Sin(w) * Math.Exp(-t / 0.22)
                                + 0.25 * Math.Sin(4 * w) * Math.Exp(-t / 0.05)
                                + 0.08 * Math.Sin(10 * w) * Math.Exp(-t / 0.02));
                case Timbre.Glass:   // pure, slightly shimmering
                    double vib = 1 + 0.003 * Math.Sin(2 * Math.PI * 5 * t);
                    return env * (Math.Sin(w * vib) * Math.Exp(-t / 0.8)
                                + 0.30 * Math.Sin(2.32 * w) * Math.Exp(-t / 0.35)
                                + 0.12 * Math.Sin(4.25 * w) * Math.Exp(-t / 0.15));
                default:             // Digital: soft square wave (odd harmonics)
                    return env * 0.6 * (Math.Sin(w) + Math.Sin(3 * w) / 3 + Math.Sin(5 * w) / 5 + Math.Sin(7 * w) / 7);
            }
        }
    }
}
