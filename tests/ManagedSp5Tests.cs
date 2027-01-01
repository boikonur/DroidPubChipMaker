// The optional decoder comparison runs only in the test process and only
// against the same installed and fingerprinted DLL as the audio worker.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace ChipMaker
{
    internal static class ReferenceDecoder
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void DecInit(int bits);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void DecFrame([In] byte[] frame, [Out] short[] pcm, int final);

        internal static long CompareDecoder(Action<Action<byte[]>> tests)
        {
            string path = Sp5.ForceBuiltin ? null : Sp5.FindEncoder();
            if (path == null) { tests(null); return 0; }
            return Sp5.WithLibrary(path, library => {
                var init = (DecInit)Sp5.Export(library, "A3400Pro_DecInit", typeof(DecInit));
                var decode = (DecFrame)Sp5.Export(library, "A3400Pro_Dec", typeof(DecFrame));
                var frame = new byte[128];
                var samples = new short[160];
                long total = 0;
                tests(raw => {
                    short[] ours = ManagedSp5.DecodeFrames(raw);
                    init(5);
                    for (int i = 0; i < raw.Length; i += 21)
                    {
                        Array.Copy(raw, i, frame, 0, 21);
                        decode(frame, samples, 0);
                        for (int j = 0; j < 32; j++)
                            if (samples[j] != ours[i / 21 * 32 + j])
                                throw new Exception("G+ decoder mismatch at sample " + (total + j));
                        total += 32;
                    }
                });
                return total;
            });
        }
    }

    internal static class ManagedSp5Tests
    {
        static void Check(bool ok, string detail)
        {
            if (!ok) throw new Exception(detail);
        }

        static void Reject(Action f)
        {
            try { f(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid SP5 data accepted.");
        }

        static void Vectors(Action<byte[]> compare)
        {
            var vector = new byte[224 * 32 * 21];
            var symbols = new int[32];
            var restored = new int[32];
            int pos = 0;
            for (int mode = 1; mode <= 7; mode++)
                for (int level = 0; level < 32; level++)
                    for (int shift = 0; shift < 32; shift++)
                    {
                        vector[pos++] = (byte)((level << 3) | mode);
                        for (int i = 0; i < 32; i++) symbols[i] = ((i + shift) % 32) - 16;
                        ManagedSp5.Pack(symbols, vector, pos);
                        ManagedSp5.Unpack(vector, pos, restored);
                        Check(symbols.SequenceEqual(restored), "Five-bit packing failed.");
                        pos += 20;
                    }
            if (compare != null) compare(vector);
            // Independent response to one isolated positive symbol, followed by zeros.
            int[][] response = {
                new[]{2048,0,0}, new[]{2048,2048,2048}, new[]{2048,2048,1024},
                new[]{2048,4096,6144}, new[]{2048,1024,512}, new[]{2048,1024,-1536}, new[]{2048,0,1024}
            };
            for (int mode = 1; mode <= 7; mode++)
            {
                byte[] frame = new byte[21];
                frame[0] = (byte)(248 | mode);
                frame[1] = 1;
                var decoded = ManagedSp5.DecodeFrames(frame);
                for (int j = 0; j < 3; j++) Check(decoded[j] == response[mode-1][j], "Predictor " + mode);
            }
        }

        static void Boundaries(Action<byte[]> compare)
        {
            var random = new Random(12934);
            for (int n = 1; n <= 130; n++)
                for (int trial = 0; trial < 8; trial++)
                {
                    var pcm = new short[n];
                    for (int i = 0; i < n; i++)
                        switch (trial)
                        {
                            case 1: pcm[i] = short.MaxValue; break;
                            case 2: pcm[i] = short.MinValue; break;
                            case 3: pcm[i] = i%2 == 0 ? short.MinValue : short.MaxValue; break;
                            case 4: if (i == n-1) pcm[i] = short.MinValue; break;
                            case 5: if (i%3 == 0) pcm[i] = short.MaxValue; break;
                            case 6: pcm[i] = (short)random.Next(-32768,32768); break;
                            case 7: pcm[i] = (short)random.Next(-2048,2048); break;
                        }
                    var bytes = Sp5.EncodeBuiltin(pcm);
                    int count;
                    var raw = Sp5.ExpandFrames(bytes, out count);
                    Check(count == n && Sp5.DecodeSamples(bytes).Length == n, "Sample count changed.");
                    Check(raw.SequenceEqual(ManagedSp5.EncodeFrames(pcm)), "Headerless tail changed.");
                    if (trial == 0) Check(Sp5.DecodeSamples(bytes).All(s => s == 0), "Nonzero silence.");
                    if (compare != null) compare(raw);
                }
            foreach (int i in new[]{ 0, 49, 52, 73, 74, 95 })
            {
                var bytes = Sp5.EncodeBuiltin(new short[33]);
                if (i == 52) bytes[i] = 0x20;
                else bytes[i] ^= 1;
                Reject(() => Sp5.DecodeSamples(bytes));
            }
            byte[] padded = Sp5.EncodeBuiltin(new short[32]);
            padded[padded.Length-1] = 1;
            Reject(() => Sp5.DecodeSamples(padded));
            Reject(() => Sp5.EncodeBuiltin(new short[0]));
            Reject(() => Sp5.EncodeBuiltin(new short[2160001]));
            Reject(() => ManagedSp5.DecodeFrames(new byte[20]));
            Reject(() => ManagedSp5.DecodeFrames(new byte[21]));
            // One cue, a short and a long silence run, then a 32-sample pulse.
            byte[] effect = Sp5.EncodeBuiltin(new short[32]);
            effect = effect.Take(52).Concat(new byte[] {0x20,8,32,16,0,1})
                .Concat(effect.Skip(52)).Concat(new byte[] {4,0xf1,0,0}).ToArray();
            effect[49] = (byte)(effect.Length-48-4);
            effect[58] = 0xf9;
            effect[59] = 1;
            Reject(() => Sp5.DecodeSamples(effect));
            short[] wave = Sp5.DecodeSamples(effect,true);
            Check(wave.Length == 320 && wave.Take(288).All(s => s == 0) && wave[288] == 2048,
                "SP5 silence or marker changed the duration.");
            foreach (int i in new[]{52,54,56,effect.Length-4,effect.Length-3,effect.Length-2,effect.Length-1})
            {
                var invalid = (byte[])effect.Clone();
                invalid[i] ^= (byte)(i == 52 ? 8 : 1);
                Reject(() => Sp5.DecodeSamples(invalid,true));
            }
            Console.WriteLine("PASS 224 predictor/scale pairs, 1040 boundary cases and malformed inputs.");
        }

        static void Tracks(string media, Action<byte[]> compare)
        {
            long power = 0, error = 0, originalError = 0, total = 0;
            int pairs = 0;
            for (int id = 0; id < 54; id++)
            {
                string wav = Path.Combine(media, "wav", id + ".wav");
                short[] pcm = Sp5.ReadWav(wav);
                var data = Sp5.EncodeBuiltin(pcm);
                int count;
                var raw = Sp5.ExpandFrames(data, out count);
                Check(count == pcm.Length, "Wrong duration for " + id);
                if (compare != null) compare(raw);
                short[] output = Sp5.DecodeSamples(data);
                string existing = Path.Combine(media, "sp5", id + ".sp5");
                if (!File.Exists(existing)) continue;
                byte[] old = File.ReadAllBytes(existing);
                var baseline = Sp5.DecodeSamples(old,true);
                Check(baseline.Length == count, "Reference duration for " + id);
                if (compare != null) compare(Sp5.ExpandFrames(old, out count, true));
                if (old[52] == 0x20) continue; // compare plain audio quality separately
                pairs++;
                for (int j = 0; j < count; j++)
                {
                    long target = pcm[j], diff = target-output[j], refDiff = target-baseline[j];
                    power += target*target;
                    error += diff*diff;
                    originalError += refDiff*refDiff;
                }
                total += count;
            }
            Console.WriteLine("PASS 54 built-in encodes with exact sample counts.");
            if (power > 0) Console.WriteLine("Signal/error for {0} plain pairs ({1} samples): built-in {2:F2} dB, supplied {3:F2} dB.",
                pairs, total, 10*Math.Log10((double)power/error), 10*Math.Log10((double)power/originalError));
        }

        static int Main(string[] args)
        {
            try
            {
                long compared = ReferenceDecoder.CompareDecoder(compare => {
                    Vectors(compare);
                    Boundaries(compare);
                    Tracks(args[0], compare);
                });
                Console.WriteLine(compared == 0 ? "SKIP optional G+ decoder comparison." :
                    "PASS " + compared + " samples agree with G+ on expanded frames.");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
