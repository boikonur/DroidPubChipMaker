// Stage beside media and ChipAudio.exe, as with SmokeTests. No device or private clips needed.
using System;
using System.IO;
using System.Linq;

namespace ChipMaker.Tests
{
    static class PortableTests
    {
        const string Offline = "DROIDPUB_OFFLINE_TEST";
        static int checks;

        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            checks++;
        }

        static void Reject(Action test, string message)
        {
            try { test(); }
            catch (InvalidDataException) { checks++; return; }
            throw new Exception("Invalid portable clip accepted. " + message);
        }

        // Two original 12 kHz inputs. One frame of silence, then a short pulse
        // with a one-sample tail. Reference frames let the suite run without G+.
        static readonly string[] Expected = {
            "AP8A/0dFTkVSQUxQTFVTIFNQAAD+AiEAEADgLgAAEKQAAAAAAAAAAAABAAAAAAAAAhoAAP8AAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            "AP8A/0dFTkVSQUxQTFVTIFNQAAD+AiEAEADgLgAAEKQAAAAAAAAAAAABAAAAAAAAAjAAAP8AAAAAAELwAAAAAAAAAAAAAAAAABgBAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
        };

        static Clip Signal(int i)
        {
            int n = 32 + i;
            byte[] data = new byte[44 + 2 * n];
            Array.Copy(File.ReadAllBytes(Storage.BuiltIn(0, "wav")), data, 44);
            BitConverter.GetBytes(data.Length-8).CopyTo(data, 4);
            BitConverter.GetBytes(2*n).CopyTo(data, 40);
            if (i == 1) BitConverter.GetBytes((short)4096).CopyTo(data, 44+2*8);
            return new Clip { name = "Test " + i, wav = Convert.ToBase64String(data) };
        }

        static void Exercise(string scratch)
        {
            Project p = new Project {
                version = 1, profile = "BB", target = "BB", affiliation = 5, accessories = true,
                pack = File.ReadAllText(Path.Combine(Storage.Root, "media", "pack.txt")),
                custom = new[] {Signal(0), Signal(1)},
                banks = new[] {
                    new[]{54}, new[]{54}, new[]{54}, new[]{54}, new[]{54}, new[]{54},
                    new[]{54,54,54}, new[]{54}, new int[0], new int[0], new[]{54,54}, new[]{54,54}
                }
            };
            Storage.State = Path.Combine(scratch, "author");
            string package = Path.Combine(scratch, "portable.dchip");
            // A valid 240-character Windows path must leave room for atomic staging.
            string ordinary = Path.Combine(scratch, new string('s', Math.Max(1, 240 - scratch.Length - 7)) + ".dchip");
            p.Save(ordinary);
            Check(Project.Load(ordinary).custom[0].sp5 == null, "Ordinary save should stay unencoded.");
            bool builtin = Sp5.UseBuiltin;
            string[] expected = Expected;
            if (builtin)
            {
                short[] pulsePcm = new short[33];
                pulsePcm[8] = 4096;
                expected = new[] { Convert.ToBase64String(Sp5.EncodeBuiltin(new short[32])),
                                   Convert.ToBase64String(Sp5.EncodeBuiltin(pulsePcm)) };
            }
            p.SavePortable(package, null);
            Check(p.custom.All(c => c.sp5 == null), "Portable copy changed the live project.");
            byte[] originalImage = p.Build(s => {});

            Environment.SetEnvironmentVariable(Offline, "1");
            Storage.State = Path.Combine(scratch, "new-pc");
            Check(Sp5.FindEncoder() == null && Audio.Ffmpeg() == null, "External tools still available.");
            Project loaded = Project.Load(package);
            Check(loaded.custom.Select(c => c.sp5).SequenceEqual(expected), "Both clips must be included.");
            Check(Audio.GetSp5Bytes(loaded, 55).SequenceEqual(Convert.FromBase64String(expected[1])),
                "Offline SP5 export failed.");
            Check(!Directory.Exists(Storage.State), "Opening or exporting imported clips should not populate a cache.");
            Check(loaded.Build(s => {}).SequenceEqual(originalImage), "Offline image changed.");
            loaded.banks[7][0] = 55;
            loaded.Save(ordinary);
            loaded = Project.Load(ordinary);
            loaded.SavePortable(package, null);
            Check(Rom.ExtractSp5(Project.Load(package).Build(s => {}), 8, 1)
                    .SequenceEqual(Convert.FromBase64String(expected[1])), "Offline reassignment failed.");
            Check(!Directory.Exists(Path.Combine(Storage.State, "Audio-v1")) &&
                  !Directory.Exists(Path.Combine(Storage.State, "Builtin-v1")), "Imported clip leaked into encoder cache.");

            Clip first = loaded.custom[0], pulse = loaded.custom[1];
            first.binding = null;
            Reject(loaded.Validate, "Missing binding.");
            first.binding = pulse.binding;
            Reject(loaded.Validate, "Swapped binding.");
            loaded = Project.Load(package);
            byte[] wav = loaded.Sound(55);
            wav[44] ^= 1;
            loaded.custom[1].wav = Convert.ToBase64String(wav);
            Reject(loaded.Validate, "Edited PCM with unchanged SP5.");

            // Recompute the binding on purpose. It cannot replace independent frame checks.
            foreach (int offset in new[] { 22, 49, 52, 73, 74, 95 })
            {
                loaded = Project.Load(package);
                byte[] data = Convert.FromBase64String(Expected[1]);
                if (offset == 52) data[offset] = 0x20;
                else data[offset] ^= 1;
                loaded.custom[1].sp5 = Convert.ToBase64String(data);
                loaded.custom[1].binding = Audio.Binding(loaded.Sound(55), data);
                Reject(loaded.Validate, "Malformed header or frame at byte " + offset);
            }
            loaded = Project.Load(package);
            byte[] eventData = Convert.FromBase64String(Expected[0])
                .Concat(new byte[] { 8, 80, 4, 240, 0, 241, 0, 0 }).ToArray();
            loaded.custom[0].sp5 = Convert.ToBase64String(eventData);
            loaded.custom[0].binding = Audio.Binding(loaded.Sound(54), eventData);
            Reject(loaded.Validate, "Unexpected accessory data.");
            loaded = Project.Load(package);
            loaded.custom[1] = Signal(1);
            loaded.SavePortable(package, null);
            byte[] updated = Audio.GetSp5Bytes(Project.Load(package), 55);
            Check(Sp5.DecodeSamples(updated)[8] == 4096, "Offline edit failed to encode.");
            Check(Directory.Exists(Path.Combine(Storage.State, "Builtin-v1")), "Missing offline encoder cache.");
            byte[] before = File.ReadAllBytes(package);
            loaded.custom[1].wav = "AAAA";
            Reject(() => loaded.SavePortable(package, null), "Invalid recording.");
            Check(File.ReadAllBytes(package).SequenceEqual(before), "Failed save overwrote the project.");
            Console.WriteLine("Portable project checks passed: " + checks +
                (builtin ? " (built-in encode and offline rebuild)." : " (G+ encode, offline edits and rebuild)."));
        }

        static int Main()
        {
            string previous = Environment.GetEnvironmentVariable(Offline);
            string dir = Path.Combine(Path.GetTempPath(), "dp-" + Path.GetRandomFileName());
            if (Directory.Exists(dir)) throw new IOException("Fresh test directory required.");
            Directory.CreateDirectory(dir);
            try { Exercise(dir); return 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                Environment.SetEnvironmentVariable(Offline, previous);
                Directory.Delete(dir, true);
            }
        }
    }
}
