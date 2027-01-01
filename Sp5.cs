using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ManagedSp5Tests")]
namespace ChipMaker
{
    // Audio only. Do not pass .geax files here. Their cue data is part of the track.
    public static class Sp5
    {
        private const int MaxSamples = 12000 * 180;
        private const int HeaderSize = 48;
        private const int PrefixSize = HeaderSize + 4;
        private const int SamplesPerFrame = 32;
        private const int FrameSize = 21;
        private static readonly byte[] Header = {
            0, 255, 0, 255, 71, 69, 78, 69, 82, 65, 76, 80, 76, 85, 83, 32,
            83, 80, 0, 0, 254, 2, 33, 0, 16, 0, 224, 46, 0, 0, 16, 164,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0
        };

        // The native codec keeps global state. The desktop app uses a private x86 worker.
        private static readonly object CodecLock = new object();
        private const string CodecSha256 = "F231B4F327A1EA902E4C22BF4B1BDAB006E92C89ED118CEFFB9A18D5D8221FD7";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr library, string name);
        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr library);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int Init(int bits);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void Predict([In] short[] pcm);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ProcessFrame([In] short[] pcm, [Out] byte[] frame, int final);

        // The ABI is specific to the A34Pro 4.0.1.1 build shipped by these installers.
        // Resolve only the installed file. Do not redistribute it or search the project directory.
        public static string FindEncoder()
        {
            if (Environment.GetEnvironmentVariable("DROIDPUB_OFFLINE_TEST")=="1") return null;
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (String.IsNullOrEmpty(root)) root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (String.IsNullOrEmpty(root)) return null;
            foreach (string product in new[] { "G+ Gadget 1.2.0", "G+Eventor 2.3.2" })
            {
                string path = Path.Combine(root, "Generalplus", product, "Algorithms", "A34Pro.dll");
                if (!File.Exists(path)) continue;
                using (var stream = File.OpenRead(path))
                using (var sha = SHA256.Create())
                    if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") == CodecSha256)
                        return path;
            }
            return null;
        }

        internal static Delegate Export(IntPtr library, string name, Type type)
        {
            IntPtr address = GetProcAddress(library, name);
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return Marshal.GetDelegateForFunctionPointer(address, type);
        }

        public static short[] ReadWav(string path)
        {
            if (!String.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Convert the source to a WAV first. GEAX events require a separate import.");
            using (var stream = File.OpenRead(path))
            using (var r = new BinaryReader(stream))
            {
                if (stream.Length < 46 || stream.Length > 16 * 1024 * 1024 ||
                    r.ReadUInt32() != 0x46464952 || r.ReadUInt32() != stream.Length - 8 || r.ReadUInt32() != 0x45564157)
                    throw new InvalidDataException("Expected a complete RIFF/WAVE file.");
                bool format = false;
                short[] samples = null;
                while (stream.Position < stream.Length)
                {
                    if (stream.Length - stream.Position < 8) throw new InvalidDataException("Truncated WAV chunk.");
                    uint type = r.ReadUInt32(), size = r.ReadUInt32();
                    long next = stream.Position + size + (size & 1);
                    if (next > stream.Length) throw new InvalidDataException("WAV chunk exceeds file size.");
                    if (type == 0x20746D66) // fmt
                    {
                        if (format || size < 16 || r.ReadUInt16() != 1 || r.ReadUInt16() != 1 ||
                            r.ReadUInt32() != 12000 || r.ReadUInt32() != 24000 || r.ReadUInt16() != 2 || r.ReadUInt16() != 16)
                            throw new InvalidDataException("Expected mono, 16-bit, 12 kHz PCM.");
                        format = true;
                    }
                    else if (type == 0x61746164) // data
                    {
                        if (!format || samples != null || size < 2 || size > MaxSamples * 2 || (size & 1) != 0)
                            throw new InvalidDataException("Expected a single PCM track, 3 minutes or shorter.");
                        samples = new short[size / 2];
                        Buffer.BlockCopy(r.ReadBytes((int)size), 0, samples, 0, (int)size);
                    }
                    stream.Position = next; // skip LIST, JUNK, and other metadata
                }
                if (samples == null) throw new InvalidDataException("WAV has no samples.");
                return samples;
            }
        }

        public static bool ForceBuiltin
        {
            get { return String.Equals(Environment.GetEnvironmentVariable("DROIDPUB_ENCODER"),
                         "builtin", StringComparison.OrdinalIgnoreCase); }
        }

        public static bool UseBuiltin { get { return ForceBuiltin || FindEncoder() == null; } }

        private static byte[] NewContainer(int count)
        {
            int whole = count / SamplesPerFrame, tail = count % SamplesPerFrame;
            // A partial frame has a two-byte sample count marker and 20 encoded bytes.
            // The converter reserves a zero at the end of that frame and aligns to a word.
            int size = PrefixSize + whole * FrameSize + (tail != 0 ? 23 : 0);
            byte[] result = new byte[size + (size & 1)];
            Buffer.BlockCopy(Header, 0, result, 0, HeaderSize);
            int length = result.Length - HeaderSize;
            result[48] = 2;
            result[49] = (byte)(length & 255);
            result[50] = (byte)((length >> 8) & 255);
            result[51] = (byte)(length >> 16);
            return result;
        }

        public static byte[] EncodeBuiltin(short[] samples)
        {
            byte[] frames = ManagedSp5.EncodeFrames(samples);
            byte[] result = NewContainer(samples.Length);
            int wholeBytes = samples.Length / SamplesPerFrame * FrameSize;
            Buffer.BlockCopy(frames, 0, result, PrefixSize, wholeBytes);
            int tail = samples.Length % SamplesPerFrame;
            if (tail != 0)
            {
                int pos = PrefixSize + wholeBytes;
                result[pos++] = 0x18;
                result[pos++] = (byte)tail;
                Buffer.BlockCopy(frames, wholeBytes + 1, result, pos, FrameSize - 1);
            }
            return result;
        }

        // Walk frame boundaries. Looking for control bytes inside the payload
        // would misinterpret valid five-bit samples as cue or silence records.
        private static int Walk(byte[] data, bool allowEffects, Stream frames)
        {
            int end = AudioEnd(data);
            int pos = PrefixSize, samples = 0, markers = 0, lastMarker = -1;
            byte header = 1;
            while (pos < end)
            {
                byte op = data[pos++];
                if ((op & 7) != 0)
                {
                    if (pos + 20 > end) throw new InvalidDataException("Short SP5 frame.");
                    if (frames != null) frames.Write(data, pos - 1, FrameSize);
                    header = op;
                    pos += 20;
                    samples += SamplesPerFrame;
                }
                else if (op == 0x18)
                {
                    if (pos + 22 > end || data[pos] < 1 || data[pos] >= SamplesPerFrame ||
                        data[pos+21] != 0 || end - pos > 23)
                        throw new InvalidDataException("Malformed partial SP5 frame.");
                    samples += data[pos++];
                    if (frames != null) { frames.WriteByte(header); frames.Write(data, pos, 20); }
                    pos += 21;
                }
                else if (allowEffects && (op == 8 || op == 16))
                {
                    if (pos + op / 8 > end) throw new InvalidDataException("Missing SP5 silence count.");
                    int count = data[pos++];
                    if (op == 16) count += data[pos++] << 8;
                    if (count == 0 || count % 32 != 0 || samples + count > MaxSamples)
                        throw new InvalidDataException("Invalid SP5 silence count.");
                    samples += count;
                    // A zero frame in predictor mode 1 also clears decoder history.
                    header = 1;
                    if (frames != null)
                        for (int i = 0; i < count; i += 32) frames.Write(SilentFrame, 0, FrameSize);
                }
                else if (allowEffects && op == (0x20 | ((markers & 3) << 3)))
                {
                    if (lastMarker == samples) throw new InvalidDataException("Repeated SP5 marker.");
                    lastMarker = samples;
                    markers++;
                }
                else if (op != 0 || pos != end)
                    throw new InvalidDataException("Unsupported SP5 control or malformed frame.");
                if (samples > MaxSamples) throw new InvalidDataException("Track exceeds 3 minutes.");
            }
            if (samples == 0 || lastMarker >= samples) throw new InvalidDataException("Missing SP5 audio.");
            // Validate timing and termination, then discard cues for WAV export.
            for (int group = 0; group < markers; group++)
            {
                if (pos == data.Length || (data[pos] & 3) != (group & 3))
                    throw new InvalidDataException("Missing or out-of-order SP5 cue.");
                int count = data[pos++] >> 2;
                if (count == 0 || pos + count*2 > data.Length) throw new InvalidDataException("Short SP5 cue.");
                for (int k = 0; k < count; k++, pos += 2)
                {
                    bool last = group == markers-1 && k == count-1;
                    if ((data[pos] == 0xf1) != last || (last && data[pos+1] != 0))
                        throw new InvalidDataException("Invalid SP5 stop command.");
                }
            }
            if ((pos & 1) != 0 && pos < data.Length && data[pos] == 0) pos++;
            if (pos != data.Length) throw new InvalidDataException("Unmatched data after SP5 audio.");
            return samples;
        }

        private static readonly byte[] SilentFrame = { 1,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0 };

        public static int PlainSampleCount(byte[] data) { return Walk(data, false, null); }
        public static int PlainSampleCount(string file) { return PlainSampleCount(ReadTrack(file)); }

        public static byte[] ExpandFrames(byte[] data, out int samples, bool allowEffects = false)
        {
            using (var frames = new MemoryStream())
            {
                samples = Walk(data, allowEffects, frames);
                return frames.ToArray();
            }
        }

        public static short[] DecodeSamples(byte[] data, bool allowEffects = false)
        {
            int count;
            short[] pcm = ManagedSp5.DecodeFrames(ExpandFrames(data, out count, allowEffects));
            if (pcm.Length != count) Array.Resize(ref pcm, count);
            return pcm;
        }

        public static void Decode(string sp5Path, string wavPath)
        {
            short[] pcm = DecodeSamples(ReadTrack(sp5Path), true);
            using (var output = new FileStream(wavPath, FileMode.CreateNew, FileAccess.Write))
            using (var w = new BinaryWriter(output))
            {
                w.Write(0x46464952); w.Write(36 + 2 * pcm.Length);
                w.Write(0x45564157); w.Write(0x20746D66); w.Write(16);
                w.Write((short)1); w.Write((short)1); w.Write(12000); w.Write(24000);
                w.Write((short)2); w.Write((short)16);
                w.Write(0x61746164); w.Write(2 * pcm.Length);
                foreach (short sample in pcm) w.Write(sample);
            }
        }

        private static byte[] EncodeFrames(short[] samples, IntPtr library)
        {
            var init = (Init)Export(library, "A3400Pro_Init", typeof(Init));
            var predict = (Predict)Export(library, "A3400Pro_LPC", typeof(Predict));
            var encode = (ProcessFrame)Export(library, "A3400Pro_Proc", typeof(ProcessFrame));
            if (init(5) != 0) throw new InvalidOperationException("The G+ 5-bit encoder could not initialize.");
            byte[] result = NewContainer(samples.Length);
            int tail = samples.Length % SamplesPerFrame;
            var input = new short[160];
            var output = new byte[128];
            int pos = PrefixSize;
            for (int i = 0; i < samples.Length; i += SamplesPerFrame)
            {
                bool last = samples.Length - i < SamplesPerFrame;
                Array.Clear(input, 0, input.Length);
                Array.Copy(samples, i, input, 0, Math.Min(input.Length, samples.Length - i));
                // Recalculate the predictor every three full frames, looking ahead 96 samples.
                if (!last && i % (3 * SamplesPerFrame) == 0) predict(input);
                if (last)
                {
                    result[pos++] = 0x18;
                    result[pos++] = (byte)tail;
                }
                int bytes = encode(input, output, last ? 1 : 0);
                if (bytes != (last ? FrameSize - 1 : FrameSize))
                    throw new InvalidDataException("Unexpected G+ frame length.");
                Buffer.BlockCopy(output, 0, result, pos, bytes);
                pos += bytes;
            }
            return result;
        }

        internal static T WithLibrary<T>(string path, Func<IntPtr, T> process)
        {
            if (IntPtr.Size != 4) throw new PlatformNotSupportedException("Run the 32-bit ChipAudio encoder.");
            if (path == null) throw new FileNotFoundException("The reference G+ codec is unavailable.");
            lock (CodecLock)
            {
                // Resolve dependencies only from the codec directory and Windows System32.
                IntPtr handle = LoadLibraryEx(path, IntPtr.Zero, 0x100 | 0x800);
                if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                try { return process(handle); }
                finally { FreeLibrary(handle); }
            }
        }

        public static void Encode(string wavPath, string sp5Path, bool builtin = false)
        {
            short[] pcm = ReadWav(wavPath);
            string path = (builtin || ForceBuiltin) ? null : FindEncoder();
            byte[] sp5 = path == null ? EncodeBuiltin(pcm) : WithLibrary(path, h => EncodeFrames(pcm, h));
            if (PlainSampleCount(sp5) != pcm.Length) throw new InvalidDataException("SP5 duration changed.");
            using (var output = new FileStream(sp5Path, FileMode.CreateNew, FileAccess.Write))
                output.Write(sp5, 0, sp5.Length);
        }

        private static byte[] ReadTrack(string sp5Path)
        {
            using (var stream = File.OpenRead(sp5Path))
            using (var r = new BinaryReader(stream))
            {
                if (stream.Length < PrefixSize + FrameSize || stream.Length > 16 * 1024 * 1024 || (stream.Length & 1) != 0)
                    throw new InvalidDataException("Invalid SP5 size.");
                return r.ReadBytes((int)stream.Length);
            }
        }

        private static int AudioEnd(byte[] b)
        {
            if (b == null || b.Length < PrefixSize + FrameSize || b.Length > 16 * 1024 * 1024 || (b.Length & 1) != 0)
                throw new InvalidDataException("Invalid SP5 size.");
            for (int i = 0; i < HeaderSize; i++)
                if (b[i] != Header[i]) throw new InvalidDataException("Expected an A3400Pro 5-bit, 12 kHz SP5 header.");
            int end = HeaderSize + (b[49] | (b[50] << 8) | (b[51] << 16));
            if (b[48] != 2 || end <= PrefixSize || end > b.Length || (end & 1) != 0)
                throw new InvalidDataException("SP5 audio length is inconsistent.");
            return end;
        }

        public static byte[] Validate(string sp5Path) { return Validate(ReadTrack(sp5Path)); }

        public static byte[] Validate(byte[] b)
        {
            PlainSampleCount(b);
            return b;
        }

        // Optional transfer to G+ Gadget's Audio Batch Converter. No machine-specific template.
        public static string WriteConfig(string[] inputs, string outputDirectory)
        {
            if (inputs == null || inputs.Length == 0) throw new ArgumentException("Choose WAV files for conversion.");
            string folder = Path.GetFullPath(outputDirectory);
            var s = new StringBuilder();
            s.AppendLine("[UserSetting]\r\nAlgorithm=8\r\nBitRate=0\r\nPlatform=0\r\nBody=0");
            s.AppendLine("OutputFolder=" + folder);
            s.AppendLine("InputListNum=" + inputs.Length);
            s.AppendLine("PlayListNum=0");
            for (int i = 0; i < inputs.Length; ++i)
            {
                string path = Path.GetFullPath(inputs[i]);
                ReadWav(path);
                s.AppendLine("InputFile" + i + "=" + path);
                s.AppendLine("InputType" + i + "=0");
                s.AppendLine("InputSampleRate" + i + "=12000");
            }
            for (int pin = 1; pin <= 112; ++pin)
            {
                bool enabled = pin <= 5 || (pin >= 17 && pin <= 21) || (pin >= 80 && pin <= 84);
                s.AppendLine();
                s.AppendLine("[Pin" + (pin - 1) + "]");
                s.AppendLine("Pin_Enable=" + (enabled ? 1 : 0));
                s.AppendLine("IO_Pin=" + pin);
                s.AppendLine("PWM_Type=" + pin);
                s.AppendLine("PWM_Level_Status=256\r\nXResolution_Status=30\r\nYResolution_Status=255");
                s.AppendLine("Keep_Level_Status=0\r\nInitStop_Value_Status=0\r\nMechanical_Delay=0");
                s.AppendLine("Points_Num=2\r\npoint0_x=0\r\npoint0_y=0\r\npoint1_x=255\r\npoint1_y=255\r\nInvert_Option=0");
            }
            s.AppendLine("\r\n[PWM]\r\nPWM_FREQ=60\r\nPWM_LEVEL_INDEX=0\r\n");
            byte[] bytes = Encoding.Default.GetBytes(s.ToString());
            if (Encoding.Default.GetString(bytes) != s.ToString())
                throw new ArgumentException("Use paths supported by the Windows ANSI code page for G+ Gadget.");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "DroidDepot-" + Guid.NewGuid().ToString("N") + ".conf");
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
                output.Write(bytes, 0, bytes.Length);
            return file;
        }
    }
}
