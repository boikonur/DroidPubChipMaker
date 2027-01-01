using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace ChipMaker
{
    /// <summary>GeneralPlus GP_SPIFI speech images, GPCD9T / eight-byte audio headers.</summary>
    public static class Rom
    {
        private const int BankCount = 12;
        private const int MaxTracksPerBank = 1000;
        private const int Capacity = 16 * 1024 * 1024;
        private const int DirectoryOffset = 0x44;
        private const int TablesOffset = DirectoryOffset + 4 * BankCount;
        private const int TrailerSize = 4 * BankCount;
        private const int SpHeaderSize = 48;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("GP_SPIFI");
        private static readonly byte[] AudioHead = { 0x65, 0x0d, 0x21, 0, 0xe0, 0x2e, 0, 0 };
        // Header of the validated 12 kHz/42 kbps GeneralPlus converter output.
        private static readonly byte[] SpHeader = {
            0, 255, 0, 255, 71, 69, 78, 69, 82, 65, 76, 80, 76, 85, 83, 32,
            83, 80, 0, 0, 254, 2, 33, 0, 16, 0, 224, 46, 0, 0, 16, 164,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0
        };

        private static void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidDataException(detail);
        }

        private static int Int32At(byte[] data, int pos)
        {
            Require(pos >= 0 && pos <= data.Length - 4, "Truncated ROM table.");
            return data[pos] | (data[pos + 1] << 8) | (data[pos + 2] << 16) | (data[pos + 3] << 24);
        }

        private static void Put32(byte[] data, int pos, int value)
        {
            unchecked
            {
                for (int i = 0; i != 4; ++i) data[pos + i] = (byte)(value >> (i * 8));
            }
        }

        private static bool Matches(byte[] data, int pos, byte[] pattern, int length)
        {
            if (pos < 0 || pos > data.Length - length) return false;
            for (int i = 0; i < length; ++i)
                if (data[pos + i] != pattern[i]) return false;
            return true;
        }

        private static bool ValidatePayload(byte[] data, int pos, int stop)
        {
            int size = stop - pos;
            Require(size > 4 && data[pos] == 2, "Unsupported or empty SP5 audio payload.");
            int declared = data[pos + 1] | (data[pos + 2] << 8) | (data[pos + 3] << 16);
            // Some GeneralPlus merger output uses zero as an implicit end-of-track marker.
            if (declared == 0 || declared == size) return false;
            Require(declared >= 5 && declared <= size - 7, "SP5 audio length is inconsistent.");
            // Known GEAX-derived clips append an event stream, optionally padded to even length.
            // Keep the entire stream, including its terminator, so the accessories retain their cues.
            int t = pos + declared;
            bool head = data[t] == 0x08 && data[t+1] == 0x50 && (data[t+2] == 4 || data[t+2] == 8) &&
                        data[t+3] == 0xf0 && data[t+4] == 0;
            bool pair = ((data[t] == 0x14 && data[t+2] == 3) || (data[t] == 0x1c && data[t+2] == 13))
                     && data[t+1] == 0x53 && data[t+3] == 0x54 && data[t+4] == data[t+2]
                     && data[t+5] == 0xf0 && data[t+6] == 0;
            bool terminator = data[stop-1] == 0 && (data[stop-2] == 0xf1 ||
                             (data[stop-2] == 0 && data[stop-3] == 0xf1));
            Require((head || pair) && terminator, "Unsupported SP5 event layout or incorrect audio length.");
            return true;
        }

        /// <summary>Load a standalone SP5 and return its ROM-ready track, including its 8-byte head.</summary>
        public static byte[] ReadSp5(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("Missing SP5 path.");
            byte[] data;
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                Require(stream.Length > SpHeaderSize + 4 && stream.Length <= Capacity, "Invalid SP5 size in " + path);
                data = reader.ReadBytes((int)stream.Length);
                Require(data.Length == stream.Length, "Incomplete SP5 read in " + path);
            }
            Require(Matches(data, 0, SpHeader, 18), "Missing GeneralPlus SP5 header in " + path);
            Require(data[22] == 0x21 && data[23] == 0 && Int32At(data, 26) == 12000 && Int32At(data, 30) == 42000,
                "Expected GeneralPlus A3400Pro 5-bit at 12 kHz and 42 kb/s in " + path);
            try { ValidatePayload(data, SpHeaderSize, data.Length); }
            catch (InvalidDataException ex) { throw new InvalidDataException(ex.Message + " File " + path, ex); }
            byte[] track = new byte[AudioHead.Length + data.Length - SpHeaderSize];
            Buffer.BlockCopy(AudioHead, 0, track, 0, AudioHead.Length);
            Buffer.BlockCopy(data, SpHeaderSize, track, AudioHead.Length, data.Length - SpHeaderSize);
            return track;
        }

        /// <summary>Build a compact BIN in the supplied bank and slot order. Use empty arrays for unused banks.</summary>
        public static byte[] Build(string[][] files, int id, int affiliation)
        {
            Require(files != null && files.Length == BankCount, "Exactly 12 sound banks are required.");
            Require(id >= 1 && id <= 255, "Personality ID must be between 1 and 255.");
            Require(affiliation == 1 || affiliation == 5 || affiliation == 9, "Choose affiliation 1, 5 or 9.");
            var clips = new byte[BankCount][][];
            int first = TablesOffset;
            for (int i = 0; i < BankCount; ++i)
            {
                Require(files[i] != null && files[i].Length <= MaxTracksPerBank, "Invalid bank " + (i + 1));
                Require(i >= 7 || files[i].Length != 0, "Reaction bank " + (i + 1) + " is empty.");
                // Empty groups still reserve four bytes in the trailing directory padding.
                first += 8 + 4 * files[i].Length;
            }
            int end = first;
            for (int i = 0; i < BankCount; ++i)
            {
                clips[i] = new byte[files[i].Length][];
                for (int j = 0; j < files[i].Length; ++j)
                {
                    var track = ReadSp5(files[i][j]);
                    Require(track.Length <= Capacity - TrailerSize - end, "Image exceeds the 16 MiB chip capacity.");
                    clips[i][j] = track;
                    end += track.Length;
                }
            }
            byte[] image = new byte[end + TrailerSize];
            Buffer.BlockCopy(Magic, 0, image, 0, Magic.Length);
            image[8] = image[9] = image[10] = image[0x16] = image[0x20] = 1;
            image[0x24] = image[0x26] = (byte)id;
            image[0x28] = (byte)affiliation;
            Put32(image, 0x18, end);
            Put32(image, 0x40, BankCount);
            int table = TablesOffset, next = first;
            for (int i = 0; i < BankCount; ++i)
            {
                Put32(image, DirectoryOffset + 4 * i, table);
                Put32(image, table, clips[i].Length);
                table += 4;
                foreach (var clip in clips[i])
                {
                    Put32(image, table, next);
                    table += 4;
                    Buffer.BlockCopy(clip, 0, image, next, clip.Length);
                    next += clip.Length;
                }
                if (clips[i].Length > 0) { Put32(image, table, next); table += 4; }
                Put32(image, end + 4 * i, -256); // 00 FF FF FF
            }
            var parsed = Parse(image);
            for (int i = 0; i < BankCount; ++i)
                for (int j = 0; j < clips[i].Length; ++j)
                {
                    byte[] clip = clips[i][j];
                    int offset = parsed.Starts[i][j];
                    Require(parsed.Starts[i][j+1] - offset == clip.Length && Matches(image, offset, clip, clip.Length),
                        "Internal error while checking the assembled image.");
                }
            return image;
        }

        private sealed class Layout
        {
            public readonly int[][] Starts = new int[BankCount][];
            public int Size, Total, WithEvents;
        }

        private static Layout Parse(byte[] image)
        {
            Require(image != null && image.Length >= TablesOffset + 8 * BankCount + TrailerSize &&
                image.Length <= Capacity && Matches(image, 0, Magic, Magic.Length), "Expected a GP_SPIFI BIN up to 16 MiB.");
            Require(image[8] == 1 && image[9] == 1 && image[10] == 1 && image[0x16] == 1 &&
                    (image[0x20] == 1 || image[0x20] == 2), "Unsupported GP_SPIFI header version.");
            Require(image[0x24] > 0 && image[0x24] == image[0x26], "Missing or inconsistent personality ID.");
            Require(Int32At(image, 0x40) == BankCount, "Expected 12 GP_SPIFI banks.");
            int end = Int32At(image, 0x18);
            Require(end >= TablesOffset + 8 * BankCount && end <= image.Length - TrailerSize,
                "The audio boundary lies outside the image.");
            Layout data = new Layout();
            data.Size = end + TrailerSize;
            int table = TablesOffset, padding = 0;
            for (int i = 0; i < BankCount; ++i)
            {
                Require(Int32At(image, DirectoryOffset + i * 4) == table && table <= end - 4, "Bad bank offset for bank " + (i + 1));
                int count = Int32At(image, table);
                table += 4;
                Require(count >= 0 && count <= MaxTracksPerBank && (i >= 7 || count > 0), "Invalid track count in bank " + (i + 1));
                int[] offsets = data.Starts[i] = new int[count + 1];
                data.Total += count;
                if (count == 0) { padding += 4; continue; }
                Require(table + offsets.Length * 4 <= end, "Truncated bank directory.");
                for (int j = 0; j < offsets.Length; ++j, table += 4) offsets[j] = Int32At(image, table);
            }
            Require(table + padding <= end, "Bank directory extends into trailer.");
            for (int i = 0; i < padding; ++i) Require(image[table+i] == 0, "Invalid empty bank padding.");
            int next = table + padding;
            foreach (int[] offsets in data.Starts)
            {
                for (int i = 0; i < offsets.Length - 1; ++i)
                {
                    int start = offsets[i], stop = offsets[i+1];
                    Require(start == next && stop > start + AudioHead.Length && stop <= end, "Invalid or noncontiguous track offsets.");
                    Require(Matches(image, start, AudioHead, AudioHead.Length), "Unsupported GP_SPIFI track format.");
                    if (ValidatePayload(image, start + AudioHead.Length, stop)) ++data.WithEvents;
                    next = stop;
                }
            }
            Require(next == end, "Audio does not end at the trailer.");
            for (int i = 0; i < BankCount; ++i) Require(Int32At(image, end + 4 * i) == -256, "Invalid GP_SPIFI trailer.");
            // A physical readback may contain the entire chip instead of just the compact BIN.
            if (data.Size != image.Length)
            {
                Require(image.Length == Capacity, "Unexpected bytes after the GP_SPIFI image.");
                for (int i = data.Size; i < image.Length; ++i)
                    if (image[i] != 255) throw new InvalidDataException("Non-erased data after the GP_SPIFI image.");
            }
            return data;
        }

        /// <summary>Validate all ranges, audio headers, optional event delimiters and trailing bytes.</summary>
        public static string Inspect(byte[] image)
        {
            Layout data = Parse(image);
            int aff = image[0x28];
            string label = aff == 1 ? "Scoundrel" : aff == 5 ? "Resistance" : aff == 9 ? "First Order" : "Custom " + aff;
            var counts = new int[BankCount];
            for (int i = 0; i < counts.Length; ++i) counts[i] = data.Starts[i].Length - 1;
            return String.Format(CultureInfo.InvariantCulture,
                "GP_SPIFI | ID {0} | {1} | {2} clips | {3} with events | {4:N0} bytes | Banks {5}",
                image[0x24], label, data.Total, data.WithEvents, data.Size, String.Join(", ", counts));
        }

        /// <summary>Return a standalone SP5 for a one-based bank and slot, preserving cue data.</summary>
        public static byte[] ExtractSp5(byte[] image, int group, int slot)
        {
            Layout data = Parse(image);
            if (group < 1 || group > BankCount) throw new ArgumentOutOfRangeException("group");
            int[] offsets = data.Starts[group - 1];
            if (slot < 1 || slot >= offsets.Length) throw new ArgumentOutOfRangeException("slot");
            int start = offsets[slot - 1] + AudioHead.Length, length = offsets[slot] - start;
            byte[] sp5 = new byte[SpHeaderSize + length];
            Buffer.BlockCopy(SpHeader, 0, sp5, 0, SpHeaderSize);
            Buffer.BlockCopy(image, start, sp5, SpHeaderSize, length);
            return sp5;
        }
    }
}
