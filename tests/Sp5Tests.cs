// Compile with Sp5.cs, ManagedSp5.cs and /platform:x86. Pass the ChipMaker media directory.
using System;
using System.IO;
using System.Linq;

namespace ChipMaker.Tests
{
    internal static class Sp5Tests
    {
        private static void Require(bool ok, string detail)
        {
            if (!ok) throw new Exception(detail);
        }

        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception("Expected " + typeof(T).Name);
        }

        private static int Main(string[] args)
        {
            if (Sp5.UseBuiltin) {
                Console.WriteLine("SKIP byte-exact G+ reference check (built-in encoder selected).");
                return 0;
            }
            string dir = Path.Combine(Path.GetTempPath(), "Sp5Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string media = args.Length == 0 ? "media" : args[0];
                string[] wav = new string[24];
                int count = 0;
                for (int i = 0; i < wav.Length; ++i)
                {
                    wav[i] = Path.GetFullPath(Path.Combine(media, "wav", i + ".wav"));
                    string encoded = Path.Combine(dir, i + ".sp5");
                    byte[] expected = Sp5.Validate(Path.Combine(media, "sp5", i + ".sp5"));
                    Sp5.Encode(wav[i], encoded);
                    byte[] actual = Sp5.Validate(encoded);
                    Require(actual.SequenceEqual(expected), "G+ reference mismatch at clip " + i);
                    count += expected.Length;
                }
                Console.WriteLine("All 24 G+ Gadget references match byte for byte ({0} bytes).", count);

                string input = Path.Combine(dir, "test.wav");
                string output = Path.Combine(dir, "test.sp5");
                byte[] source = File.ReadAllBytes(wav[0]);
                foreach (int samples in new[] { 1, 31, 32, 33, 64, 95, 96, 97, 192, 193 })
                {
                    byte[] clip = source.Take(44 + samples * 2).ToArray();
                    BitConverter.GetBytes(clip.Length - 8).CopyTo(clip, 4);
                    BitConverter.GetBytes(samples * 2).CopyTo(clip, 40);
                    File.WriteAllBytes(input, clip);
                    Sp5.Encode(input, output);
                    byte[] sp5 = Sp5.Validate(output);
                    if (samples % 32 != 0)
                    {
                        int marker = 52 + samples / 32 * 21;
                        Require(sp5[marker] == 0x18 && sp5[marker + 1] == samples % 32, "Partial frame marker");
                    }
                    Reject<IOException>(() => Sp5.Encode(input, output));
                    Require(sp5.SequenceEqual(File.ReadAllBytes(output)), "Existing output was changed.");
                    sp5[49] ^= 1;
                    File.WriteAllBytes(output, sp5);
                    Reject<InvalidDataException>(() => Sp5.Validate(output));
                    File.Delete(output);
                }
                source[22] = 2;
                File.WriteAllBytes(input, source);
                Reject<InvalidDataException>(() => Sp5.Encode(input, output));
                File.WriteAllBytes(input, source.Take(41).ToArray());
                Reject<InvalidDataException>(() => Sp5.Encode(input, output));
                Require(!File.Exists(output), "Bad source produced output.");
                string config = File.ReadAllText(Sp5.WriteConfig(wav, dir), System.Text.Encoding.Default);
                Require(config.Contains("InputListNum=24") && config.Contains("InputFile23=" + wav[23]) &&
                    config.Contains("Algorithm=8") && config.Contains("[Pin111]"), "Missing batch settings.");
                Console.WriteLine("Passed short and partial frames, no overwrite, malformed inputs and batch config.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                foreach (string file in Directory.GetFiles(dir)) File.Delete(file);
                Directory.Delete(dir);
            }
        }
    }
}
