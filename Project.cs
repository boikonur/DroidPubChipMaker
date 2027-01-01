using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Security.Cryptography;

namespace ChipMaker
{
    // Projects are portable JSON. Never interpret project strings as filesystem paths.
    public sealed class Clip
    {
        public string name { get; set; }
        public string wav { get; set; }
        // Optional in version 1. New or edited WAVs have neither field.
        public string sp5 { get; set; }
        public string binding { get; set; }
    }

    public sealed class Project
    {
        public int version { get; set; }
        public string pack { get; set; }
        public string profile { get; set; }
        public string target { get; set; }
        public int affiliation { get; set; }
        public bool accessories { get; set; }
        public int[][] banks { get; set; }
        public Clip[] custom { get; set; }

        public int Identity() { return profile == "R" ? 1 : 2; }

        public void Validate()
        {
            if (pack != File.ReadAllText(Path.Combine(Storage.Root, "media", "pack.txt")))
                throw new InvalidDataException("This project uses a different starter sound pack. Open it with the original build.");
            if (version != 1 || (target != "RC" && target != "BB") || (profile != "BB" && profile != "R"))
                throw new InvalidDataException("Unknown project version, starter bank or body.");
            if (affiliation != 1 && affiliation != 5 && affiliation != 9) throw new InvalidDataException("Select a known affiliation.");
            if (custom == null || custom.Length > 512 || banks == null || banks.Length != 12)
                throw new InvalidDataException("Expected 12 banks and at most 512 imported recordings.");
            long payload = 0;
            foreach (var clip in custom)
            {
                if (clip == null || String.IsNullOrWhiteSpace(clip.name) || clip.name.Length > 260 || clip.wav == null)
                    throw new InvalidDataException("Missing recording or name.");
                payload += clip.wav.Length;
                if (payload > 48 * 1024 * 1024) throw new InvalidDataException("Project exceeds 36 MiB of imported PCM. Use shorter recordings.");
                byte[] wav = Convert.FromBase64String(clip.wav);
                Audio.CheckPcm(wav);
                Audio.Embedded(clip, wav);
            }
            for (int i = 0; i < 12; i++)
            {
                int[] group = banks[i];
                if (group == null || group.Any(id => id < 0 || id >= 54 + custom.Length))
                    throw new InvalidDataException("Unknown sound in bank " + (i + 1));
                int n = group.Length;
                if (i < 7 ? n < 1 || n > 99 : i == 7 ? n != 1 : i < 10 ? n != 0 : n != 2)
                    throw new InvalidDataException("Invalid track count for bank " + (i + 1));
            }
            if (banks[6].Length < (Identity() == 1 ? 2 : 3))
                throw new InvalidDataException("The selected personality needs its sleep slot in First Order.");
        }

        public static Project Load(string file)
        {
            if (new FileInfo(file).Length > Storage.MaxProjectBytes) throw new InvalidDataException("Project is too large.");
            Project p = Storage.Json().Deserialize<Project>(File.ReadAllText(file));
            if (p == null) throw new InvalidDataException("Project is empty.");
            p.Validate();
            return p;
        }

        public void Save(string file)
        {
            Validate();
            byte[] data = Encoding.UTF8.GetBytes(Storage.Json().Serialize(this));
            if (data.Length > Storage.MaxProjectBytes) throw new InvalidDataException("Project is too large.");
            Storage.Write(file, data);
        }

        // Keep the live project unchanged, even if an encode fails part way through.
        // Include unused recordings so the next editor can assign them offline too.
        public void SavePortable(string file, Action<string> log)
        {
            Validate();
            Project copy = (Project)MemberwiseClone();
            copy.custom = new Clip[custom.Length];
            for (int i = 0; i < custom.Length; ++i)
            {
                Clip source = custom[i];
                if (source.sp5 != null) { copy.custom[i] = source; continue; }
                if (log != null) log("Preparing recording " + (i + 1) + " of " + custom.Length);
                byte[] wav = Convert.FromBase64String(source.wav);
                byte[] encoded = File.ReadAllBytes(Audio.Encode(wav));
                copy.custom[i] = new Clip {
                    name = source.name, wav = source.wav, sp5 = Convert.ToBase64String(encoded),
                    binding = Audio.Binding(wav, encoded)
                };
            }
            copy.Save(file);
        }

        public byte[] Sound(int index)
        {
            if (index < 0 || index >= 54 + custom.Length) throw new InvalidDataException("No sound selected.");
            return index < 54 ? File.ReadAllBytes(Storage.BuiltIn(index, "wav")) : Convert.FromBase64String(custom[index - 54].wav);
        }

        public byte[] Build(Action<string> log)
        {
            Validate();
            var dictionary = new Dictionary<int,string>();
            var paths = new string[12][];
            for (int i = 0; i < paths.Length; ++i)
            {
                var ids = i >= 10 && !accessories ? new int[0] : banks[i];
                paths[i] = new string[ids.Length];
                for (int j = 0; j < ids.Length; j++)
                {
                    int id = ids[j];
                    if (!dictionary.ContainsKey(id))
                    {
                        log("Preparing bank " + (i + 1) + ", track " + (j + 1));
                        dictionary[id] = Audio.ResolveSp5(this, id);
                    }
                    paths[i][j] = dictionary[id];
                }
            }
            var image = Rom.Build(paths, Identity(), affiliation);
            log(Rom.Inspect(image));
            // Check every payload in the finished image against the exact ordered input.
            for (int i = 0; i < paths.Length; ++i)
                for (int j = 0; j < paths[i].Length; ++j)
                {
                    var embedded = Rom.ExtractSp5(image, i + 1, j + 1);
                    var original = File.ReadAllBytes(paths[i][j]);
                    if (!embedded.Skip(48).SequenceEqual(original.Skip(48)))
                        throw new InvalidDataException("Built clip differs in bank " + (i + 1) + ", slot " + (j + 1));
                }
            return image;
        }
    }

    internal static class Storage
    {
        internal static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        internal static string State = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DroidPubChipMaker");
        // Existing 36 MiB PCM allowance plus matching SP5 and JSON overhead.
        internal const int MaxProjectBytes = 70 * 1024 * 1024;
        internal static JavaScriptSerializer Json() { return new JavaScriptSerializer {MaxJsonLength=MaxProjectBytes, RecursionLimit=20}; }
        internal static string BuiltIn(int id,string extension) { return Path.Combine(Root, "media", extension, id + "." + extension); }
        internal static string Hash(byte[] bytes)
        {
            using (var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        internal static void Write(string file, byte[] bytes)
        {
            // Same-directory staging keeps replacement atomic without appending
            // another 41 characters to a potentially long Windows filename.
            string pending=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file)),
                Guid.NewGuid().ToString("N")+".pending");
            try {
                using (var stream=new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    stream.Write(bytes,0,bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(file)) File.Replace(pending,file,null);
                else File.Move(pending,file);
            } finally { if (File.Exists(pending)) File.Delete(pending); }
        }
    }
}
