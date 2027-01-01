// Original 12 kHz A3400Pro 5-bit audio interoperability model.
// No native libraries, vendor code, fixtures or external tools at runtime.
using System;
using System.IO;

namespace ChipMaker
{
    internal static class ManagedSp5
    {
        // Calibration from controlled decoder responses. Upper levels are linear.
        // Lower levels use quantized anchors with halfway points for odd symbols.
        static readonly int[] Gain = {21,35,44,55,62,69,77,87,98,109,123,137,154,172,193,215};
        static readonly int[][] Levels = Calibrate();

        static int Anchor(int level, int k)
        {
            int v = (k * Gain[level] + 7) >> 3;
            if (k == 8 && ((0xA6BD >> level) & 1) != 0) v++;
            if ((level == 6 || level == 10) && (k == -5 || k == -2 || k == 3 || k == 6))
                v += level == 6 ? 1 : -1;
            if ((level == 8 || level == 12) && (k == -3 || k == 5)) v--;
            if (level == 14 && (k == -7 || k == 1)) v--;
            return v * 16;
        }

        static int[][] Calibrate()
        {
            var table = new int[32][];
            for (int level = 0; level < 32; level++)
            {
                table[level] = new int[32];
                for (int symbol = -16; symbol <= 15; symbol++)
                    table[level][symbol+16] = level >= 16
                        ? symbol * (level-15) * 128
                        : (Anchor(level, symbol >> 1) + Anchor(level, (symbol+1) >> 1)) / 2;
            }
            return table;
        }

        // All 160 bits in a frame payload are used. Eight signed symbols each span
        // five bytes. The preceding header carries mode and scale.
        internal static void Pack(int[] symbols, byte[] bytes, int offset)
        {
            for (int i = 0; i < 32; i += 8, offset += 5)
            {
                int a = symbols[i]&31, b = symbols[i+1]&31, c = symbols[i+2]&31, d = symbols[i+3]&31;
                int e = symbols[i+4]&31, f = symbols[i+5]&31, g = symbols[i+6]&31, h = symbols[i+7]&31;
                bytes[offset]   = (byte)(a | ((b&1)<<7) | ((c&16)<<2) | ((d&1)<<5));
                bytes[offset+1] = (byte)((b>>1) | ((c&15)<<4));
                bytes[offset+2] = (byte)((d>>1) | ((e&1)<<7) | ((f&16)<<2) | ((g&1)<<5) | (h&16));
                bytes[offset+3] = (byte)((e>>1) | ((f&15)<<4));
                bytes[offset+4] = (byte)((g>>1) | ((h&15)<<4));
            }
        }

        internal static void Unpack(byte[] bytes, int offset, int[] symbols)
        {
            for (int i = 0; i < 32; i += 8, offset += 5)
            {
                int a=bytes[offset], b=bytes[offset+1], c=bytes[offset+2], d=bytes[offset+3], e=bytes[offset+4];
                symbols[i] = a&31;
                symbols[i+1] = (a>>7) | ((b&15)<<1);
                symbols[i+2] = (b>>4) | ((a&64)>>2);
                symbols[i+3] = ((a>>5)&1) | ((c&15)<<1);
                symbols[i+4] = (c>>7) | ((d&15)<<1);
                symbols[i+5] = (d>>4) | ((c&64)>>2);
                symbols[i+6] = ((c>>5)&1) | ((e&15)<<1);
                symbols[i+7] = (e>>4) | (c&16);
            }
            for (int j=0;j<32;j++) if(symbols[j] >= 16) symbols[j] -= 32;
        }

        static int Predict(int mode, int a, int b)
        {
            switch (mode)
            {
                case 1: return 0;
                case 2: return a;
                case 3: return a - (b >> 1);
                case 4: return 2*a - b;
                case 5: return a >> 1;
                case 6: return (a >> 1) - b;
                case 7: return b >> 1;
                default: throw new InvalidDataException("A control record is not an audio frame.");
            }
        }

        internal static short[] DecodeFrames(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length % 21 != 0 || bytes.Length > 67500 * 21)
                throw new InvalidDataException("Expected 1 to 67500 whole SP5 audio frames.");
            var samples = new short[bytes.Length / 21 * 32];
            var symbols = new int[32];
            int a=0, b=0, pos=0;
            for (int start=0; start<bytes.Length; start+=21)
            {
                int mode=bytes[start]&7;
                int[] levels=Levels[bytes[start]>>3];
                Unpack(bytes,start+1,symbols);
                foreach(int s in symbols)
                {
                    int predicted=Predict(mode,a,b);
                    b=a;
                    a=unchecked((short)(predicted+levels[s+16]));
                    samples[pos++]=(short)a;
                }
            }
            return samples;
        }

        static int Nearest(int[] levels, int delta)
        {
            if (delta <= levels[0]) return 0;
            if (delta >= levels[31]) return 31;
            int lo=0, hi=31;
            while (hi-lo>1)
            {
                int mid=(lo+hi)>>1;
                if(levels[mid]<delta) lo=mid; else hi=mid;
            }
            return delta-levels[lo] <= levels[hi]-delta ? lo : hi;
        }

        // Independent selection by closed-loop squared reconstruction error.
        // Carry exactly what the decoder will reconstruct, never the source sample.
        internal static byte[] EncodeFrames(short[] pcm)
        {
            if(pcm==null || pcm.Length<1 || pcm.Length>12000*180)
                throw new InvalidDataException("Expected 1 to 2160000 PCM samples.");
            int count=(pcm.Length+31)/32;
            var bytes=new byte[count*21];
            // A partial frame has no header. Search its symbols together with
            // the preceding frame so that one predictor and gain work for both.
            var trial=new int[64];
            var best=new int[64];
            int prev=0,prev2=0;
            for(int frame=0;frame<count;)
            {
                long minimum=long.MaxValue;
                int bestHeader=0,endA=0,endB=0;
                int remaining=pcm.Length-frame*32;
                int n=remaining<64 ? remaining : 32;
                // Fresh G+ state uses mode 1, level 0 if no full frame exists.
                for(int mode=1;mode<=(n<32 ? 1 : 7) && minimum!=0;mode++)
                for(int level=0;level<(n<32 ? 1 : 32) && minimum!=0;level++)
                {
                    int a=prev,b=prev2;
                    long cost=0;
                    var levels=Levels[level];
                    for(int i=0;i<n;i++)
                    {
                        int target=pcm[frame*32+i];
                        int p=Predict(mode,a,b);
                        int idx=Nearest(levels,target-p);
                        // Avoid wraparound in the encoded audio even at PCM extrema.
                        if (p+levels[idx]>32767) idx--;
                        else if (p+levels[idx]<-32768) idx++;
                        if (idx<0 || idx>=32 || p+levels[idx]>32767 || p+levels[idx]<-32768)
                        {cost=long.MaxValue;break;}
                        b=a; a=p+levels[idx];trial[i]=idx-16;
                        long error=target-a;
                        cost+=error*error;
                        if(cost>=minimum)break;
                    }
                    if(cost<minimum)
                    {
                        minimum=cost;bestHeader=(level<<3)|mode;endA=a;endB=b;
                        var swap=best;best=trial;trial=swap;
                    }
                }
                if(bestHeader==0)throw new InvalidDataException("Could not encode frame.");
                prev=endA; prev2=endB;
                if (n % 32 != 0) Array.Clear(best,n,32-n%32);
                bytes[frame*21]=(byte)bestHeader;
                Pack(best,bytes,frame*21+1);
                frame++;
                if (n>32)
                {
                    // This header is for DecodeFrames only. The file stores 18, count instead.
                    bytes[frame*21]=(byte)bestHeader;
                    Array.Copy(best,32,best,0,32);
                    Pack(best,bytes,frame*21+1);
                    frame++;
                }
            }
            return bytes;
        }
    }
}
