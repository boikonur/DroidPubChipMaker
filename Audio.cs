using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Linq;

namespace ChipMaker
{
    internal static class Audio
    {
        internal static void CheckPcm(byte[] b)
        {
            if (b.Length < 46 || b.Length > 12000*2*180+44 || (b.Length&1)!=0 ||
                Encoding.ASCII.GetString(b,0,4)!="RIFF" || Encoding.ASCII.GetString(b,8,8)!="WAVEfmt " ||
                Encoding.ASCII.GetString(b,36,4)!="data" || BitConverter.ToInt32(b,4)!=b.Length-8 ||
                BitConverter.ToInt32(b,16)!=16 || BitConverter.ToUInt16(b,20)!=1 ||
                BitConverter.ToUInt16(b,22)!=1 || BitConverter.ToInt32(b,24)!=12000 ||
                BitConverter.ToInt32(b,28)!=24000 || BitConverter.ToUInt16(b,32)!=2 ||
                BitConverter.ToUInt16(b,34)!=16 || BitConverter.ToInt32(b,40)!=b.Length-44)
                throw new InvalidDataException("Expected 12 kHz mono 16-bit PCM, 3 minutes or shorter.");
        }

        public static string Ffmpeg()
        {
            if (Environment.GetEnvironmentVariable("DROIDPUB_OFFLINE_TEST") == "1") return null;
            string bundled = Path.Combine(Storage.Root, "tools", "ffmpeg.exe");
            if (File.Exists(bundled)) return bundled;
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(';'))
            {
                try {
                    string d=dir.Trim(' ','"');
                    if (!Path.IsPathRooted(d)) continue;
                    string path=Path.Combine(d,"ffmpeg.exe");
                    if (File.Exists(path)) return path;
                } catch (ArgumentException) {}
            }
            return null;
        }

        static string Arg(string path)
        {
            if (path.IndexOf('"')>=0) throw new InvalidDataException("Unexpected quote in path.");
            return "\""+path+"\"";
        }

        // Do not load native codecs on the UI thread. A failed worker cannot take down the editor.
        static void Run(string file, string args)
        {
            var psi=new ProcessStartInfo(file,args){
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true,
                WorkingDirectory=Path.GetDirectoryName(file)
            };
            using(var process=new Process {StartInfo=psi})
            {
                var log=new StringBuilder();
                process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null && log.Length<1400)log.AppendLine(e.Data);};
                process.Start();
                process.BeginErrorReadLine();
                if(!process.WaitForExit(60000)) {
                    try { process.Kill(); process.WaitForExit(); } catch(InvalidOperationException) {}
                    throw new TimeoutException("Audio conversion timed out.");
                }
                process.WaitForExit();
                if(process.ExitCode!=0) throw new InvalidDataException(log.Length>0?log.ToString().Trim():"Audio conversion stopped. Exit code "+process.ExitCode);
            }
        }

        internal static byte[] Import(string input)
        {
            string ext=Path.GetExtension(input).ToLowerInvariant();
            if(!new[]{".mp3",".ogg",".wav",".flac",".m4a",".aac",".opus"}.Contains(ext))
                throw new InvalidDataException("Choose WAV, MP3, FLAC, M4A, AAC, Opus or OGG.");
            if(new FileInfo(input).Length>64000000)throw new InvalidDataException("Audio input exceeds 64 MB.");
            string tool=Ffmpeg();
            if(tool==null)throw new FileNotFoundException("FFmpeg is missing. Drop supported audio files into the editor for built-in conversion.");
            string tmp=Path.Combine(Path.GetTempPath(),"ddcm-"+Guid.NewGuid().ToString("N")+".wav");
            try {
                Run(tool,"-nostdin -loglevel error -protocol_whitelist file -i "+Arg(input)+
                    " -t 181 -map 0:a:0 -vn -ac 1 -ar 12000 -c:a pcm_s16le -map_metadata -1 -fflags +bitexact -flags:a +bitexact "+Arg(tmp));
                byte[] wav=File.ReadAllBytes(tmp);
                CheckPcm(wav);
                return wav;
            } finally { if(File.Exists(tmp))File.Delete(tmp); }
        }

        // Detect accidental swaps or edits. A project can supply its own checksums,
        // so validate the format independently and keep imported data out of Audio-v1.
        internal static string Binding(byte[] wav, byte[] encoded)
        {
            return Storage.Hash(Encoding.ASCII.GetBytes("sp5-v1/" + Storage.Hash(wav) + Storage.Hash(encoded)));
        }

        internal static byte[] Embedded(Clip clip, byte[] wav)
        {
            if (clip.sp5 == null && clip.binding == null) return null;
            int samples = (wav.Length - 44) / 2;
            int marker = 52 + samples / 32 * 21, tail = samples % 32;
            int used = marker + (tail != 0 ? 23 : 0), length = used + (used & 1);
            if (clip.sp5 == null || clip.binding == null || clip.sp5.Length != ((length + 2) / 3) * 4)
                throw new InvalidDataException("A portable clip is missing or has the wrong length.");
            byte[] data = Convert.FromBase64String(clip.sp5);
            // Only plain encodes are accepted, never appended accessory commands.
            if (data.Length != length || Sp5.PlainSampleCount(data) != samples)
                throw new InvalidDataException("Portable audio does not match the recording's frame layout.");
            if (clip.binding != Binding(wav, data))
                throw new InvalidDataException("Portable audio changed. Recreate the copy from the original project.");
            return data;
        }

        static byte[] ReadEmbedded(Project p, int id)
        {
            if (id < 0 || id >= 54 + p.custom.Length) throw new InvalidDataException("No sound selected.");
            if (id < 54) return null;
            Clip clip = p.custom[id - 54];
            if (clip.sp5 == null && clip.binding == null) return null;
            byte[] wav = p.Sound(id);
            CheckPcm(wav);
            return Embedded(clip, wav);
        }

        internal static byte[] GetSp5Bytes(Project p, int id)
        {
            return ReadEmbedded(p, id) ?? File.ReadAllBytes(ResolveSp5(p, id));
        }

        public static string ResolveSp5(Project p,int id)
        {
            byte[] embedded = ReadEmbedded(p, id);
            if (embedded != null)
            {
                // Rom.Build reads paths. Only derive filenames from the actual
                // encoded content, never from project strings or the WAV hash.
                string dir = Path.Combine(Storage.State, "Portable-v1");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, Storage.Hash(embedded) + ".sp5");
                if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(embedded))
                    Storage.Write(path, embedded);
                return path;
            }
            if (id<54) {
                string built=Storage.BuiltIn(id,"sp5");
                if(File.Exists(built)) {Rom.ReadSp5(built);return built;}
            }
            return Encode(p.Sound(id));
        }

        internal static string Encode(byte[] wav)
        {
            CheckPcm(wav);
            bool builtin=Sp5.UseBuiltin;
            string baseDir=Path.Combine(Storage.State,builtin ? "Builtin-v1" : "Audio-v1");
            Directory.CreateDirectory(baseDir);
            string cache=Path.Combine(baseDir,Storage.Hash(wav)+".sp5");
            if(File.Exists(cache)){
                if(Sp5.PlainSampleCount(cache)!=(wav.Length-44)/2)
                    throw new InvalidDataException("Cached SP5 duration does not match the recording.");
                return cache;
            }
            string prefix=Path.Combine(baseDir,Guid.NewGuid().ToString("N"));
            string input=prefix+".wav", output=prefix+".sp5";
            try {
                File.WriteAllBytes(input,wav);
                Run(Path.Combine(Storage.Root,"ChipAudio.exe"),(builtin ? "--builtin " : "")+Arg(input)+" "+Arg(output));
                Rom.ReadSp5(output);
                if(!File.Exists(cache))File.Move(output,cache);
                Rom.ReadSp5(cache);
                return cache;
            } finally {
                if(File.Exists(input))File.Delete(input);
                if(File.Exists(output))File.Delete(output);
            }
        }
    }
}
