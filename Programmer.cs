using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ProgrammerTests")]
namespace ChipMaker
{
    // CH341A, CS0, 3-byte SPI addressing, Winbond EF 40 18 only.
    // This driver never writes a status register or disables protection.
    public static class Programmer
    {
        public const int Capacity = 16 * 1024 * 1024;
        const int Page = 256, ReadBlock = 1024;
        const string Part = "Winbond W25Q128 family (EF4018), 16 MiB";
        const string Busy = "The programmer is in use. Close other programmer windows and retry.";

        public static bool HasWinUsbAdapter() { return WinUsbSpi.Find() != null; }

        public static string Run(string action, string path, Action<string> progress)
        {
            return Execute(action, path, progress, delegate {
                string pathName = WinUsbSpi.Find();
                if (pathName == null) return new Wch();
                progress("Using experimental CH341A WinUSB transport");
                return new WinUsbSpi(pathName);
            });
        }

        internal interface ISpi : IDisposable
        {
            // One call, one CS pulse. Incoming bytes replace the outbound bytes.
            void Transfer(byte[] buffer);
        }

        internal static string Execute(string action, string path, Action<string> progress,
                                       Func<ISpi> open)
        {
            if (progress == null) progress = delegate { };
            byte[] image = null;
            switch (action)
            {
                case "flash":
                case "verify":
                    using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (input.Length < 1 || input.Length > Capacity)
                            throw new InvalidDataException("Choose a nonempty image up to 16 MiB.");
                        image = new byte[(int)input.Length];
                        for (int at = 0; at < image.Length; )
                        {
                            int n = input.Read(image, at, image.Length - at);
                            if (n == 0) throw new EndOfStreamException("Image truncated while reading.");
                            at += n;
                        }
                    }
                    if (action == "flash") Rom.Inspect(image);
                    break;
                case "read":
                    path = Path.GetFullPath(path);
                    if (File.Exists(path) || Directory.Exists(path))
                        throw new IOException("Backup destination already exists. Choose a new filename.");
                    if (!Directory.Exists(Path.GetDirectoryName(path)))
                        throw new DirectoryNotFoundException("Choose an existing backup folder.");
                    break;
                case "detect": break;
                default: throw new ArgumentException("Unknown programmer operation.");
            }

            using (var mutex = new Mutex(false, @"Local\DroidPubChipMaker.Ch341A"))
            {
                bool acquired = false;
                try
                {
                    try { acquired = mutex.WaitOne(0); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException(Busy);
                    progress("Checking CH341A and chip ID");
                    using (ISpi spi = open())
                    {
                        string status = Probe(spi, action == "flash");
                        if (action == "detect") return status;
                        progress(status);
                        if (action == "read") return Backup(spi, path, progress);
                        if (action == "flash")
                        {
                            try { Write(spi, image, progress); }
                            catch (Exception ex)
                            {
                                throw new IOException("Flash incomplete. The chip may be erased or only partly programmed. " +
                                    ex.Message, ex);
                            }
                        }
                        Scan(spi, image, null, progress);
                        return (action == "flash" ? "Programmed and verified" : "Verified") +
                            " all 16,777,216 bytes. Image: " + image.Length + " bytes; erased tail: " +
                            (Capacity - image.Length) + " bytes. Image SHA-256: " + Hash(image);
                    }
                }
                finally { if (acquired) mutex.ReleaseMutex(); }
            }
        }

        static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        static void Identify(ISpi spi)
        {
            byte[] id = { 0x9F, 0, 0, 0 };
            spi.Transfer(id);
            if (id[1] == 0xEF && id[2] == 0x40 && id[3] == 0x18) return;
            string value = BitConverter.ToString(id, 1, 3).Replace("-", "");
            if (value == "FFFFFF" || value == "000000")
                throw new IOException("No reliable SPI response (" + value + "). Check the socket and power.");
            throw new IOException("Unexpected JEDEC ID " + value + ". Only EF4018 is supported.");
        }

        static byte Status(ISpi spi, byte opcode)
        {
            byte[] cmd = { opcode, 0 };
            spi.Transfer(cmd);
            return cmd[1];
        }

        static string Probe(ISpi spi, bool writing)
        {
            for (int n = 0; n < 3; n++) Identify(spi);
            byte s1 = Status(spi, 0x05), s2 = Status(spi, 0x35), s3 = Status(spi, 0x15);
            if ((s1 & 1) != 0 || (s2 & 0x80) != 0)
                throw new IOException("Chip is busy, suspended, or not responding. Wait and detect it again.");
            if (s1 != Status(spi, 0x05) || s2 != Status(spi, 0x35) || s3 != Status(spi, 0x15))
                throw new IOException("Status registers changed between reads. Check chip contact.");
            // Some older EF4018 parts lack SR3 and return FF. A successful erase must
            // enter BUSY, clear WEL and leave blank samples before we program anything.
            bool protectedChip = (s1 & 0x1C) != 0 || (s2 & 0x40) != 0 ||
                                 (s3 != 0xFF && (s3 & 4) != 0);
            if (writing && protectedChip)
                throw new IOException("Flash blocked by protection settings. No protection bits were changed.");
            if (writing && (s1 & 2) != 0)
                throw new IOException("Chip already has the write-enable latch set. Reconnect and detect again.");
            // Compare independent reads, including the highest address bit, before erasing.
            foreach (int address in new[] { 0, Capacity / 2, Capacity - ReadBlock })
            {
                byte[] a = Read(spi, address), b = Read(spi, address);
                for (int i = 4; i < a.Length; i++)
                    if (a[i] != b[i]) throw new IOException("Unstable SPI data at 0x" +
                        (address + i - 4).ToString("X6") + ". Check chip contact.");
            }
            return Part + ". SR1 / SR2 / SR3: " + s1.ToString("X2") + " / " + s2.ToString("X2") +
                " / " + s3.ToString("X2") + (protectedChip ? " (write protection detected)" : "") +
                (s3 == 0xFF ? " (SR3 unavailable)" : "");
        }

        static byte[] Packet(byte opcode, int address, int count)
        {
            byte[] buf = new byte[count + 4];
            buf[0] = opcode; buf[1] = (byte)(address >> 16);
            buf[2] = (byte)((address >> 8) & 255); buf[3] = (byte)(address & 255);
            return buf;
        }

        static byte[] Read(ISpi spi, int address)
        {
            byte[] cmd = Packet(0x03, address, ReadBlock);
            spi.Transfer(cmd);
            return cmd;
        }

        static void Scan(ISpi spi, byte[] expected, byte[] output, Action<string> report)
        {
            string phase = expected == null ? "Reading " : "Verifying ";
            int last = -1;
            for (int address = 0; address < Capacity; address += ReadBlock)
            {
                if ((address & 0x3FFFF) == 0) Identify(spi);
                int percent = address * 100 / Capacity;
                if (percent != last) { last = percent; report(phase + percent + "%"); }
                byte[] buf = Read(spi, address);
                if (expected == null) Buffer.BlockCopy(buf, 4, output, address, ReadBlock);
                else for (int n = 0; n < ReadBlock; n++)
                {
                    int at = address + n;
                    byte want = at < expected.Length ? expected[at] : (byte)0xFF;
                    if (buf[n + 4] != want)
                        throw new IOException("Verification failed at 0x" + at.ToString("X6") +
                            ": expected " + want.ToString("X2") + ", read " + buf[n + 4].ToString("X2") + ".");
                }
            }
            Identify(spi);
            report(phase + "100%");
        }

        static string Backup(ISpi spi, string path, Action<string> report)
        {
            // Reserve a new temporary file first. Publish only a complete backup,
            // and never replace a file that appears while the programmer is busy.
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".partial";
            bool created = false;
            try
            {
                var data = new byte[Capacity];
                using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    Scan(spi, null, data, report);
                    output.Write(data, 0, data.Length);
                    output.Flush(true);
                }
                File.Move(tmp, path);
                created = false;
                return "Saved 16 MiB backup to " + path + ". SHA-256: " + Hash(data);
            }
            finally { if (created) { try { File.Delete(tmp); } catch (IOException) { } } }
        }

        static void Mutate(ISpi spi, byte[] command, bool erase, Action<string> report)
        {
            spi.Transfer(new byte[] { 0x06 }); // WREN must precede every erase and page program.
            if ((Status(spi, 0x05) & 3) != 2)
                throw new IOException("Write-enable latch did not set. Check the chip and its protection.");
            spi.Transfer(command);
            Stopwatch timer = Stopwatch.StartNew();
            int lastSec = 0;
            bool sawBusy = false;
            for (;;)
            {
                byte sr = Status(spi, 0x05);
                if (sr == 0xFF) throw new IOException("Lost SPI contact while checking chip status.");
                if ((sr & 1) == 0)
                {
                    if ((sr & 2) != 0 || (erase && !sawBusy))
                        throw new IOException("Chip did not accept the requested " + (erase ? "erase." : "page program."));
                    return;
                }
                sawBusy = true;
                if (timer.ElapsedMilliseconds > (erase ? 300000 : 1000))
                    throw new TimeoutException("Timed out waiting for the chip. Allow it to finish before reconnecting.");
                int sec = (int)timer.Elapsed.TotalSeconds;
                if (erase && sec > lastSec) { report("Erasing full chip, " + sec + " s elapsed"); lastSec = sec; }
                if (erase) Thread.Sleep(100);
                else if (timer.ElapsedMilliseconds >= 4) Thread.Sleep(1);
            }
        }

        static void Write(ISpi spi, byte[] image, Action<string> report)
        {
            report("Erasing full chip (16 MiB)");
            Identify(spi);
            Mutate(spi, new byte[] { 0xC7 }, true, report);
            Identify(spi);
            foreach (int address in new[] { 0, Capacity / 2, Capacity - ReadBlock })
            {
                byte[] buf = Read(spi, address);
                for (int i = 4; i < buf.Length; i++)
                    if (buf[i] != 0xFF)
                        throw new IOException("Erase check failed at 0x" + (address + i - 4).ToString("X6") + ".");
            }
            int last = -1;
            for (int address = 0; address < image.Length; address += Page)
            {
                if ((address & 0xFFFF) == 0) Identify(spi);
                int percent = address * 100 / image.Length;
                if (percent != last) { report("Programming " + percent + "%"); last = percent; }
                int count = Math.Min(Page, image.Length - address);
                int n = 0;
                while (n < count && image[address + n] == 0xFF) n++;
                if (n == count) continue;
                byte[] cmd = Packet(0x02, address, count);
                Buffer.BlockCopy(image, address, cmd, 4, count);
                Mutate(spi, cmd, false, report);
            }
            report("Programming 100%");
        }

        // Bind the x86 WCH API only for a hardware operation. An offline build,
        // editor or simulated test never needs a USB driver or native DLL.
        sealed class Wch : ISpi
        {
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            static extern IntPtr LoadLibraryEx(string name, IntPtr reserved, uint flags);
            [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
            static extern IntPtr GetProcAddress(IntPtr module, string name);
            [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr OpenDevice(uint index);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CloseDevice(uint index);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Setting(uint index, uint value);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetTimeout(uint index, uint write, uint read);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)]
            delegate int StreamSPI4(uint index, uint cs, uint length, [In, Out] byte[] bytes);
            IntPtr library;
            bool opened, exclusive;
            CloseDevice close;
            Setting setExclusive;
            StreamSPI4 spi;

            T Bind<T>(string name) where T : class
            {
                IntPtr proc = GetProcAddress(library, name);
                if (proc == IntPtr.Zero) throw new EntryPointNotFoundException("WCH driver is missing " + name + ".");
                return (T)(object)Marshal.GetDelegateForFunctionPointer(proc, typeof(T));
            }

            static bool Valid(IntPtr handle) { return handle != IntPtr.Zero && handle != new IntPtr(-1); }

            internal Wch()
            {
                if (IntPtr.Size != 4) throw new PlatformNotSupportedException("Launch the x86 Chip Maker build.");
                var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                // Optional explicit path to another trusted x86 WCH installation.
                // Never load a bare filename from the working directory or PATH.
                string file = Environment.GetEnvironmentVariable("CHIPMAKER_WCH_DLL");
                if (String.IsNullOrWhiteSpace(file))
                    file = Path.Combine(windows, Environment.Is64BitOperatingSystem ? "SysWOW64" : "System32", "CH341DLL.DLL");
                else
                {
                    if (file.Length < 4 || !Char.IsLetter(file[0]) || file[1] != ':' ||
                        (file[2] != '\\' && file[2] != '/') ||
                        !String.Equals(Path.GetFileName(file), "CH341DLL.DLL", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("CHIPMAKER_WCH_DLL must be an absolute local path to a trusted x86 CH341DLL.DLL.");
                    file = Path.GetFullPath(file);
                }
                try
                {
                    // Only the explicit library directory and system directory can provide dependencies.
                    library = LoadLibraryEx(file, IntPtr.Zero, 0x100 | 0x800);
                    if (library == IntPtr.Zero)
                        throw new DllNotFoundException("Unable to load " + file + " (Windows error " +
                            Marshal.GetLastWin32Error() + "). Install the WCH parallel/SPI driver with its x86 CH341DLL.DLL.");
                    var open = Bind<OpenDevice>("CH341OpenDevice");
                    close = Bind<CloseDevice>("CH341CloseDevice");
                    setExclusive = Bind<Setting>("CH341SetExclusive");
                    var timeout = Bind<SetTimeout>("CH341SetTimeout");
                    var stream = Bind<Setting>("CH341SetStream");
                    spi = Bind<StreamSPI4>("CH341StreamSPI4");
                    if (!Valid(open(0)))
                        throw new IOException("Cannot open CH341A. Close other programmer apps and open DroidPub - Chip Maker.exe directly in Windows. Check USB and the WCH parallel/SPI driver.");
                    opened = true;
                    if (Valid(open(1)))
                    {
                        close(1);
                        throw new IOException("Multiple CH341 adapters detected. Connect only the intended programmer.");
                    }
                    if (setExclusive(0, 1) == 0) throw new IOException(Busy);
                    exclusive = true;
                    if (timeout(0, 5000, 5000) == 0 || stream(0, 0x81) == 0)
                        throw new IOException("Could not initialize the CH341A in MSB-first SPI mode.");
                }
                catch { Dispose(); throw; }
            }

            public void Transfer(byte[] packet)
            {
                if (spi(0, 0x80, (uint)packet.Length, packet) == 0)
                    throw new IOException("CH341A SPI transfer failed. Check USB, socket alignment and power.");
            }

            public void Dispose()
            {
                if (exclusive) { setExclusive(0, 0); exclusive = false; }
                if (opened) { close(0); opened = false; }
                if (library != IntPtr.Zero) { FreeLibrary(library); library = IntPtr.Zero; }
            }
        }
    }
}
