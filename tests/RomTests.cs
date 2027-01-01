// Compile with ChipMaker/Rom.cs. Run RomTests.exe <bb8-groups> <bb8-test.bin> [<effects folder>].
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace ChipMaker.Tests
{
    internal static class RomTests
    {
        private const string Reference = "B1E1ED25A91221B6285CC1BEA19F1A3A470A6ED3E866C215CA0EEA44F36702AD";
        private static int checks;

        private static void Check(bool success, string name)
        {
            if (!success) throw new Exception("Test failed: " + name);
            ++checks;
        }

        private static void Reject(Action operation, string name)
        {
            try { operation(); }
            catch (InvalidDataException) { ++checks; return; }
            throw new Exception("Invalid input accepted: " + name);
        }

        private static byte[] Flip(byte[] data, int index)
        {
            var copy = (byte[])data.Clone();
            copy[index] ^= 0x80;
            return copy;
        }

        private static string Digest(byte[] bytes)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
        }

        private static int Main(string[] args)
        {
            if (args.Length != 2 && args.Length != 3)
            {
                Console.Error.WriteLine("Usage: RomTests.exe <bb8-groups> <bb8-test.bin> [<effects folder>]");
                return 2;
            }
            string scratch = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + "-rom.sp5");
            try
            {
                var files = new string[12][];
                for (int i = 0; i < files.Length; ++i)
                {
                    files[i] = Directory.GetFiles(Path.Combine(args[0], (i + 1).ToString("D2", CultureInfo.InvariantCulture)), "*.sp5");
                    Array.Sort(files[i], StringComparer.Ordinal);
                }
                byte[] original = File.ReadAllBytes(args[1]);
                byte[] built = Rom.Build(files, 2, 5);
                Check(Digest(original) == Reference && original.Length == 487904, "reference fixture identity");
                Check(built.SequenceEqual(original), "byte-for-byte agreement with JavaScript builder");
                Console.WriteLine(Rom.Inspect(built));
                Console.WriteLine("SHA-256 " + Digest(built));
                for (int i = 0; i < 12; ++i)
                    for (int j = 0; j < files[i].Length; ++j)
                        Check(Rom.ExtractSp5(built, i + 1, j + 1).SequenceEqual(File.ReadAllBytes(files[i][j])),
                            "SP5 round-trip, bank " + (i + 1) + " track " + (j + 1));

                var reversed = (string[][])files.Clone();
                reversed[0] = files[0].Reverse().ToArray();
                byte[] changed = Rom.Build(reversed, 1, 9);
                Check(changed[36] == 1 && changed[38] == 1 && changed[40] == 9, "personality and affiliation");
                Check(Rom.ExtractSp5(changed, 1, 1).SequenceEqual(File.ReadAllBytes(files[0].Last())), "ordered slots");
                Check(Rom.ExtractSp5(changed, 7, 3).SequenceEqual(Rom.ExtractSp5(original, 7, 3)), "unmodified slots");

                var invalid = (string[][])files.Clone();
                invalid[0] = new string[0];
                Reject(() => Rom.Build(invalid, 2, 5), "missing required bank");
                Reject(() => Rom.Build(new string[11][], 2, 5), "bank count");
                Reject(() => Rom.Build(files, 0, 5), "zero ID");
                Reject(() => Rom.Build(files, 256, 1), "wrapped ID");
                Reject(() => Rom.Build(files, 1, 3), "unassigned affiliation");
                Reject(() => Rom.Inspect(null), "null image");
                Reject(() => Rom.Inspect(new byte[64]), "truncated header");
                Reject(() => Rom.Inspect(original.Take(original.Length - 1).ToArray()), "truncated trailer");
                Reject(() => Rom.Inspect(original.Concat(new byte[] { 255 }).ToArray()), "unexpected tail");
                int first = BitConverter.ToInt32(original, 120);
                foreach (int index in new [] { 0, 8, 24, 27, 38, 64, 68, 116, 119, 120, 123, first - 1, first, first + 8, first + 9, original.Length - 1 })
                    Reject(() => Rom.Inspect(Flip(original, index)), "corrupt ROM byte " + index);
                byte[] firstSp5 = File.ReadAllBytes(files[0][0]);
                foreach (int index in new [] { 0, 4, 17, 22, 23, 26, 30, 48, 49, 51 })
                {
                    File.WriteAllBytes(scratch, Flip(firstSp5, index));
                    Reject(() => Rom.ReadSp5(scratch), "corrupt SP5 byte " + index);
                }
                File.WriteAllBytes(scratch, firstSp5.Take(48).ToArray());
                Reject(() => Rom.ReadSp5(scratch), "SP5 has no payload");
                var padded = new byte[16 * 1024 * 1024];
                Buffer.BlockCopy(built, 0, padded, 0, built.Length);
                for (int i = built.Length; i < padded.Length; ++i) padded[i] = 255;
                Check(Rom.Inspect(padded) == Rom.Inspect(built), "full-size verified FF padding");
                padded[padded.Length - 1] = 0;
                Reject(() => Rom.Inspect(padded), "non-erased extra data");
                invalid[0] = Enumerable.Repeat(files[0][0], 437).ToArray();
                Reject(() => Rom.Build(invalid, 2, 5), "oversize image");
                if (args.Length == 3)
                {
                    files[10] = new [] { Path.Combine(args[2], "47.sp5"), Path.Combine(args[2], "48.sp5") };
                    files[11] = new [] { Path.Combine(args[2], "49.sp5"), Path.Combine(args[2], "50.sp5") };
                    byte[] withEffects = Rom.Build(files, 2, 5);
                    Console.WriteLine(Rom.Inspect(withEffects));
                    Check(Rom.Inspect(withEffects).Contains("28 clips | 4 with events"), "four accessory event clips");
                    Console.WriteLine("SHA-256 " + Digest(withEffects));
                    files[4][0] = Path.Combine(args[2], "53.sp5");
                    withEffects = Rom.Build(files, 2, 5);
                    Check(Rom.Inspect(withEffects).Contains("28 clips | 5 with events"), "head event");
                    foreach (int group in new [] { 5, 11, 12 })
                        for (int slot = 1; slot <= files[group-1].Length; ++slot)
                            Check(Rom.ExtractSp5(withEffects, group, slot).SequenceEqual(File.ReadAllBytes(files[group-1][slot-1])), "preserve cue bytes");
                    byte[] cut = File.ReadAllBytes(files[11][0]);
                    File.WriteAllBytes(scratch, cut.Take(cut.Length - 3).ToArray());
                    Reject(() => Rom.ReadSp5(scratch), "truncated event tail");
                }
                Console.WriteLine("ROM checks passed: " + checks);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { if (File.Exists(scratch)) File.Delete(scratch); }
        }
    }
}
