// Build with Rom.cs. Only the five effects accompanied by source GEAX examples
// in the Astromech Personality Chip guide are copied into the sound library.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace ChipMaker.Tests
{
    internal static class PrepareEffects
    {
        private const string GuideSha256 = "5E5C849B1D98F68729408A18DAEA05F519255545A75F103EA370E366AD54973F";

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length != 2) throw new ArgumentException("Usage: PrepareEffects.exe <buzz.bin> <output folder>");
                if (new FileInfo(args[0]).Length != 721238) throw new InvalidDataException("Unexpected guide image size.");
                byte[] image = File.ReadAllBytes(args[0]);
                using (var hash = SHA256.Create())
                {
                    if (BitConverter.ToString(hash.ComputeHash(image)).Replace("-", "") != GuideSha256)
                        throw new InvalidDataException("The selected file is not the expected guide reference.");
                }
                Console.WriteLine(Rom.Inspect(image));
                Directory.CreateDirectory(args[1]);
                int[,] effects = { { 11, 1, 47 }, { 11, 2, 48 }, { 12, 1, 49 }, { 12, 2, 50 }, { 5, 1, 53 } };
                for (int i = 0; i < effects.GetLength(0); ++i)
                {
                    int group = effects[i,0], slot = effects[i,1];
                    byte[] sp5 = Rom.ExtractSp5(image, group, slot);
                    int directory = BitConverter.ToInt32(image, 0x44 + (group - 1) * 4);
                    int start = BitConverter.ToInt32(image, directory + slot * 4);
                    int end = BitConverter.ToInt32(image, directory + slot * 4 + 4);
                    int rawSize = BitConverter.ToInt32(image, start + 8) >> 8;
                    if (rawSize <= 0 || start + 8 + rawSize >= end) throw new InvalidDataException("Missing event stream.");
                    string path = Path.Combine(args[1], effects[i,2] + ".sp5");
                    if (File.Exists(path))
                    {
                        if (!File.ReadAllBytes(path).SequenceEqual(sp5))
                            throw new IOException("Refusing to overwrite an unrelated file. " + path);
                    }
                    else
                    {
                        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                            output.Write(sp5, 0, sp5.Length);
                    }
                    byte[] track = Rom.ReadSp5(path);
                    if (track.Length != end - start || !track.SequenceEqual(image.Skip(start).Take(end - start)))
                        throw new InvalidDataException("Track round-trip failed for " + path);
                    Console.WriteLine("Bank {0}, slot {1} -> {2} ({3} event bytes)", group, slot, path, track.Length - 8 - rawSize);
                }
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
    }
}
