// Compile with Programmer.cs and Rom.cs. Run without arguments for synthetic
// data or supply the validated BB-8 BIN. Neither mode opens hardware or a codec.
using System;
using System.IO;
using ChipMaker;

internal static class ProgrammerTests
{
    static int checks;
    static void Check(bool success, string what)
    {
        if (!success) throw new Exception("Test failed: " + what);
        checks++;
    }

    // Independent emulation of a NOR device at the raw SPI command boundary.
    // It rejects commands absent from the allowed set (including changes to SR).
    sealed class Model : Programmer.ISpi
    {
        internal byte[] Data = new byte[Programmer.Capacity];
        internal int BadId, Disconnect, Ids, Reads, Erases, Opens, Closes, Programs, Writes;
        internal int LastPageBytes;
        internal bool Unstable, DenyWrites, RejectErase, FailedErase, HungPage;
        internal byte SR1, SR2, SR3;
        int busy;

        public Programmer.ISpi Open() { Opens++; return this; }
        public void Dispose() { Closes++; }

        public void Transfer(byte[] packet)
        {
            int address = packet.Length >= 4 ? (packet[1] << 16 | packet[2] << 8 | packet[3]) : 0;
            switch (packet[0])
            {
                case 0x9F:
                    Ids++;
                    packet[1] = (byte)(Ids == BadId ? 0x42 : 0xEF);
                    packet[2] = 0x40; packet[3] = 0x18;
                    return;
                case 0x05:
                    packet[1] = (byte)(SR1 | ((busy > 0 || (HungPage && Programs != 0)) ? 1 : 0));
                    if (busy > 0) busy--;
                    return;
                case 0x35: packet[1] = SR2; return;
                case 0x15: packet[1] = SR3; return;
                case 0x03:
                    if (++Reads == Disconnect) throw new IOException("USB disconnected");
                    if (busy != 0 || packet.Length > 4096) throw new Exception("Invalid read");
                    Buffer.BlockCopy(Data, address, packet, 4, packet.Length - 4);
                    if (Unstable && Reads == 2) packet[4] ^= 1;
                    return;
                case 0x06:
                    if (busy != 0) throw new Exception("WREN while busy");
                    Writes++;
                    if (!DenyWrites) SR1 |= 2;
                    return;
                case 0xC7:
                    if (SR1 != 2 || packet.Length != 1) throw new Exception("Bad erase");
                    Erases++;
                    if (RejectErase) return;
                    for (int n = 0; n < Data.Length; n++) Data[n] = 0xFF;
                    if (FailedErase) Data[Data.Length - 1] = 0;
                    SR1 = 0; busy = 1;
                    return;
                case 0x02:
                    if (SR1 != 2 || busy != 0 || (address & 255) != 0 || packet.Length < 5 ||
                        packet.Length > 260) throw new Exception("Bad page program");
                    LastPageBytes = packet.Length - 4;
                    for (int i = 4; i < packet.Length; i++) Data[address + i - 4] &= packet[i];
                    Programs++;
                    SR1 = 0; busy = 1;
                    return;
                default: throw new Exception("Unexpected SPI opcode");
            }
        }
    }

    static string Run(Model m, string op, string file)
    {
        try { return Programmer.Execute(op, file, null, m.Open); }
        finally { Check(m.Opens == m.Closes, "device closed for " + op); }
    }
    static void Fails(Model m, string op, string file, string expected)
    {
        try { Run(m, op, file); }
        catch (Exception ex)
        {
            if (ex.Message.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0)
                throw new Exception("Expected " + expected + ", got " + ex.Message, ex);
            return;
        }
        throw new Exception("Missing error for " + expected);
    }

    // The sample bytes exercise SPI page boundaries and are not playable audio.
    static byte[] SyntheticImage(string clip)
    {
        byte[] header = {
            0, 255, 0, 255, 71, 69, 78, 69, 82, 65, 76, 80, 76, 85, 83, 32,
            83, 80, 0, 0, 254, 2, 33, 0, 16, 0, 224, 46, 0, 0, 16, 164,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0
        };
        var payload = new byte[65536];
        payload[0] = 2;
        payload[3] = 1; // 24-bit little-endian payload length 00 00 01.
        for (int i = 4; i < payload.Length; ++i)
            payload[i] = (byte)((i * 31 + (i >> 8)) & 255);
        using (var file = File.Create(clip))
        {
            file.Write(header, 0, header.Length);
            file.Write(payload, 0, payload.Length);
        }
        var banks = new string[12][];
        for (int i = 0; i < banks.Length; ++i)
            banks[i] = i < 7 ? new[] { clip } : new string[0];
        return Rom.Build(banks, 1, 1);
    }

    static void CheckUsb()
    {
        var calls = new System.Collections.Generic.List<byte[]>();
        var data = new byte[1028];
        data[0] = 0x9f;
        WinUsbSpi.Exchange(data,calls.Add,n => {
            var result = new byte[n];
            result[0] = 0xf7;
            return result;
        });
        Check(calls.Count == 36 && calls[0][1] == 0xb6 && calls[35][1] == 0xb7, "single CS pulse");
        Check(calls[1].Length == 32 && calls[1][0] == 0xa8 && calls[1][1] == 0xf9 &&
              calls[34].Length == 6 && data[0] == 0xef && data[1023] == 0xef, "USB chunk and bit order");
        calls.Clear();
        try {
            WinUsbSpi.Exchange(data,calls.Add,n => { throw new IOException(); });
            throw new Exception("USB failure ignored");
        } catch (IOException) { Check(calls.Count == 3 && calls[2][1] == 0xb7,"CS released after error"); }
    }

    static int Main(string[] args)
    {
        if (args.Length > 1) throw new ArgumentException("Usage: ProgrammerTests.exe [BB8.bin]");
        CheckUsb();
        bool synthetic = args.Length == 0;
        string dir = Path.Combine(Path.GetTempPath(), "ChipMakerTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string clip = Path.Combine(dir, "synthetic.sp5");
        string source = synthetic ? Path.Combine(dir, "synthetic.bin") : args[0];
        string backup = Path.Combine(dir, "snapshot.bin");
        string invalid = Path.Combine(dir, "invalid.bin");
        try
        {
            if (synthetic) File.WriteAllBytes(source, SyntheticImage(clip));
            byte[] image = File.ReadAllBytes(source);
            Check(image.Length == (synthetic ? 459096 : 487904), synthetic ? "Synthetic fixture" : "BB-8 reference fixture");
            string expectedHash = synthetic
                ? "7d9a3b9c8d839fb63dd92b93d511391d3da1dead395ac598e26459ed88ee28ea"
                : "b1e1ed25a91221b6285cc1bea19f1a3a470a6ed3e866c215ca0eea44f36702ad";
            var m = new Model();
            Check(Run(m, "detect", null).Contains("EF4018"), "detected");
            Check(m.Writes == 0 && m.Ids >= 3, "detect is read only");
            File.WriteAllBytes(invalid, new byte[0]);
            Fails(m, "flash", invalid, "nonempty");
            File.WriteAllBytes(invalid, new byte[1024]);
            try { Run(m, "flash", invalid); throw new Exception("invalid image accepted"); }
            catch (InvalidDataException) { }
            Check(m.Opens == 1, "invalid images blocked before device open");
            m.SR1 = 4; Fails(m, "flash", source, "protection"); m.SR1 = 0;
            m.SR2 = 64; Fails(m, "flash", source, "protection"); m.SR2 = 0;
            m.SR3 = 4; Fails(m, "flash", source, "protection"); m.SR3 = 0;
            m.SR1 = 1; Fails(m, "flash", source, "busy"); m.SR1 = 0;
            m.SR1 = 2; Fails(m, "flash", source, "latch"); m.SR1 = 0;
            m.BadId = m.Ids + 3;
            Fails(m, "flash", source, "424018");
            m.Reads = 0; m.Unstable = true;
            Fails(m, "flash", source, "unstable"); m.Unstable = false;
            Check(m.Writes == 0, "preflight blocks before WREN");
            m.DenyWrites = true; Fails(m, "flash", source, "latch"); m.DenyWrites = false;
            Check(m.Erases == 0, "denied write could not erase");
            m.RejectErase = true; Fails(m, "flash", source, "accept"); m.RejectErase = false; m.SR1 = 0;
            m.FailedErase = true; Fails(m, "flash", source, "erase check"); m.FailedErase = false;
            Check(m.Programs == 0, "failed erase stops program");
            m.HungPage = true; Fails(m, "flash", source, "timed out"); m.HungPage = false;
            Check(m.Programs == 1, "page timeout stops program");
            m.Programs = 0;
            m.SR3 = 0xFF; // Legacy part without SR3.
            string result = Run(m, "flash", source);
            Check(result.Contains(expectedHash), "fixture hash");
            Check(m.Programs > 1000 && m.LastPageBytes == image.Length % 256, "page programming and short last page");
            int writes = m.Writes;
            for (int i = 0; i < m.Data.Length; i++)
                if (m.Data[i] != (i < image.Length ? image[i] : 0xff)) throw new Exception("Mismatch at " + i);
            m.Data[17] ^= 0x20; Fails(m, "verify", source, "0x000011"); m.Data[17] ^= 0x20;
            m.Data[0xffffff] = 0; Fails(m, "verify", source, "0xFFFFFF"); m.Data[0xffffff] = 255;
            m.Disconnect = m.Reads + 17;
            Fails(m, "read", backup, "disconnected");
            Check(!File.Exists(backup) && Directory.GetFiles(dir, "*.partial").Length == 0, "no partial backup");
            Run(m, "read", backup);
            Check(new FileInfo(backup).Length == Programmer.Capacity, "backup full length");
            Check(Run(m, "verify", backup).Contains("Verified"), "verify backup");
            Fails(m, "read", backup, "already exists");
            Check(m.Writes == writes, "backup and verify never write to chip");
            Console.WriteLine("Simulated SPI checks passed: " + checks + ". " + result);
            return 0;
        }
        finally
        {
            if (synthetic)
            {
                File.Delete(clip);
                File.Delete(source);
            }
            File.Delete(invalid);
            File.Delete(backup);
            Directory.Delete(dir);
        }
    }
}
