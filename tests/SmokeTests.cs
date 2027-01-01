// Build with Project, Audio, Sp5 and Rom. Run beside ChipAudio.exe and the staged media directory.
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ChipMaker.Tests
{
    internal static class SmokeTests
    {
        // Only this exact local media set has known-good reference images.
        const string OriginalPack = "5838e58462d80743ecccf9d4656466e91f91a0506ea1d7df57d3ad3a14eb1274";
        const string OriginalBB = "b1e1ed25a91221b6285cc1bea19f1a3a470a6ed3e866c215ca0eea44f36702ad";
        const string OriginalFx = "64ff62b700eb1938383f3ae6548f1ccea1f53148ab6f1a99373ddb42a217920b";
        static int checks;
        static string pack;

        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Test failed: " + message);
            checks++;
        }

        static void Reject(Action action, string message)
        {
            try { action(); }
            catch (InvalidDataException) { checks++; return; }
            throw new Exception("Invalid input accepted: " + message);
        }

        static Project Starter(string profile)
        {
            int[] counts = profile == "BB" ? new[] {5,3,3,1,1,5,5,1} : new[] {4,4,3,1,1,4,5,1};
            int id = profile == "BB" ? 0 : 24;
            var banks = new int[12][];
            for (int i = 0; i < counts.Length; i++)
            {
                banks[i] = Enumerable.Range(id, counts[i]).ToArray();
                id += counts[i];
            }
            banks[8] = banks[9] = new int[0];
            banks[10] = new[] {47, 48};
            banks[11] = new[] {49, 50};
            return new Project {
                version = 1, pack = pack, profile = profile, target = "RC", affiliation = 5,
                accessories = true, custom = new Clip[0], banks = banks
            };
        }

        // A quarter-second test signal with no dependency on recordings from the starter pack.
        static byte[] Signal(int rate, short channels)
        {
            int count = rate / 4, size = count * channels * 2;
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + size);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16); w.Write((short)1); w.Write(channels);
                w.Write(rate); w.Write(rate * channels * 2);
                w.Write((short)(2 * channels)); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(size);
                for (int i = 0; i < count; i++)
                    for (int c = 0; c < channels; c++)
                        w.Write((short)((10000 - c * 2000) * Math.Sin(2 * Math.PI * 750 * i / rate)));
                return stream.ToArray();
            }
        }

        static byte[] ImportedSignal()
        {
            byte[] stereo = Signal(44100, 2);
            Reject(() => Audio.CheckPcm(stereo), "unnormalized stereo audio");
            Reject(() => Audio.Import("unsupported.bin"), "unsupported source type");
            if (Audio.Ffmpeg() == null)
            {
                Console.WriteLine("SKIP FFmpeg import (not on PATH). Using generated 12 kHz PCM.");
                return Signal(12000, 1);
            }
            string path = Path.Combine(Storage.State, "custom source \u03a9.wav");
            File.WriteAllBytes(path, stereo);
            byte[] wav = Audio.Import(path);
            Audio.CheckPcm(wav);
            Check(wav.Length == 6044 && BitConverter.ToInt16(wav, 44 + 2 * 100) > 7000,
                "resampled signal duration and amplitude");
            Console.WriteLine("PASS FFmpeg stereo 44.1 kHz to mono 12 kHz PCM");
            return wav;
        }

        static void Validation()
        {
            Action<Action<Project>> invalid = change => {
                var p = Starter("BB");
                change(p);
                Reject(p.Validate, "project validation case " + checks);
            };
            invalid(p => p.pack += "-wrong");
            invalid(p => p.version = 2);
            invalid(p => p.profile = "C");
            invalid(p => p.target = "R");
            invalid(p => p.affiliation = 4);
            invalid(p => p.banks = new int[11][]);
            invalid(p => p.banks[0] = new int[0]);
            invalid(p => p.banks[1] = new int[100]);
            invalid(p => p.banks[3][0] = -1);
            invalid(p => p.banks[4][0] = 54);
            invalid(p => p.banks[6] = new[] {0, 1});
            invalid(p => p.banks[7] = new[] {0, 1});
            invalid(p => p.banks[8] = new[] {0});
            invalid(p => p.banks[9] = new[] {1});
            invalid(p => p.banks[10] = new[] {47});
            invalid(p => p.banks[11] = new int[0]);
            invalid(p => p.custom = new[] { new Clip { name = "bad", wav = "AAAA" } });
            Project r = Starter("R");
            r.banks[6] = new[] {1};
            Reject(r.Validate, "R sleep slot missing");
            Console.WriteLine("PASS project validation");
        }

        static byte[] Build(Project p)
        {
            string last = null;
            byte[] image = p.Build(line => last = line);
            Check(Rom.Inspect(image) == last, "build reports final image layout");
            Console.WriteLine(last);
            return image;
        }

        static void DefaultBuilds()
        {
            var p = Starter("BB");
            if (pack != OriginalPack) Console.WriteLine("SKIP reference hashes (different starter pack)");
            foreach (bool fx in new[] { false, true })
            {
                p.accessories = fx;
                byte[] image = Build(p);
                Check(Rom.Inspect(image).Contains(fx ? "28 clips" : "24 clips"), "default clip count");
                if (pack == OriginalPack)
                {
                    string hash = Storage.Hash(image);
                    Check(hash == (fx ? OriginalFx : OriginalBB), "BB-8 reference SHA-256, got " + hash);
                    Console.WriteLine("PASS BB-8 SHA-256 " + hash);
                }
            }
        }

        static void CustomProject(string profile, byte[] wav)
        {
            Project p = Starter(profile);
            bool bb = profile == "BB";
            int sleep = bb ? 3 : 2;
            p.target = bb ? "BB" : "RC";
            p.affiliation = bb ? 9 : 1;
            p.custom = new[] {new Clip { name = "Signal \u03a9", wav = Convert.ToBase64String(wav) }};
            p.banks[6][sleep - 1] = 54;
            p.banks[7][0] = 54;
            string file = Path.Combine(Storage.State, "project.json");
            p.Save(file);
            Project loaded = Project.Load(file);
            Check(loaded.profile == profile && loaded.target == p.target && loaded.affiliation == p.affiliation &&
                loaded.accessories && loaded.custom.Single().name == p.custom[0].name &&
                loaded.Sound(54).SequenceEqual(wav) && loaded.banks[6][sleep - 1] == 54 &&
                loaded.banks[7][0] == 54, "project round-trip for " + profile);
            p.banks[0][0] = -1;
            Reject(() => p.Save(file), "invalid save");
            Check(Project.Load(file).banks[0][0] >= 0, "last valid project preserved");
            Console.WriteLine("PASS " + profile + " project save and reload");
            byte[] image = Build(loaded);
            Check(image[36] == (bb ? 2 : 1) && image[40] == loaded.affiliation, "personality and affiliation");
            byte[] encoded = File.ReadAllBytes(Audio.ResolveSp5(loaded, 54));
            Check(Rom.ExtractSp5(image, 7, sleep).SequenceEqual(encoded) &&
                Rom.ExtractSp5(image, 8, 1).SequenceEqual(encoded), "worker SP5 reused for sleep and activation");
            loaded.target = bb ? "RC" : "BB";
            Check(image.SequenceEqual(Build(loaded)), "body preview preserves the chip image");
            Console.WriteLine("PASS " + profile + " custom sound through ChipAudio and both body previews");
        }

        static int Main()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "ChipMaker-smoke-" + Guid.NewGuid().ToString("N"));
            Storage.State = scratch;
            Directory.CreateDirectory(scratch);
            try
            {
                pack = File.ReadAllText(Path.Combine(Storage.Root, "media", "pack.txt"));
                Check(!String.IsNullOrWhiteSpace(pack), "starter pack identifier");
                Check(File.Exists(Path.Combine(Storage.Root, "ChipAudio.exe")), "staged ChipAudio.exe");
                for (int i = 0; i < 54; i++) Audio.CheckPcm(File.ReadAllBytes(Storage.BuiltIn(i, "wav")));
                Console.WriteLine("Custom builds use " + (Sp5.UseBuiltin ? "built-in SP5" : "installed G+"));
                Validation();
                byte[] wav = ImportedSignal();
                DefaultBuilds();
                CustomProject("BB", wav);
                CustomProject("R", wav);
                Console.WriteLine("Smoke checks passed: " + checks);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { Directory.Delete(scratch, true); }
        }
    }
}
