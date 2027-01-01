using System;
using System.IO;
namespace ChipMaker
{
    internal static class AudioWorker
    {
        public static int Main(string[] args)
        {
            try {
                bool decode = args.Length == 3 && args[0] == "--decode";
                bool builtin = args.Length == 3 && args[0] == "--builtin";
                if ((!decode && !builtin && args.Length != 2) ||
                    !args[args.Length-1].EndsWith(decode ? ".wav" : ".sp5", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Usage: ChipAudio [--builtin] input.wav new-output.sp5" +
                        Environment.NewLine + "       ChipAudio --decode input.sp5 new-output.wav");
                if (decode) Sp5.Decode(args[1], args[2]);
                else Sp5.Encode(args[args.Length-2], args[args.Length-1], builtin);
                return 0;
            } catch (Exception e) {Console.Error.WriteLine(e.Message);return 1;}
        }
    }
}
