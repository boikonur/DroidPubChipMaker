// Optional release step for a complete private media pack. No USB access.
using System;
using System.IO;
using System.Linq;

namespace ChipMaker
{
    internal static class Examples
    {
        static void SaveExample(string output, string name, bool bb, bool fx)
        {
            int[] counts = bb ? new[] {5,3,3,1,1,5,5,1} : new[] {4,4,3,1,1,4,5,1};
            int start = bb ? 0 : 24;
            var groups = new int[12][];
            for (int i = 0; i < 8; i++) {
                groups[i] = Enumerable.Range(start, counts[i]).ToArray();
                start += counts[i];
            }
            groups[8] = groups[9] = new int[0];
            groups[10] = new[] {47, 48};
            groups[11] = new[] {49, 50};
            var p = new Project {
                version = 1, pack = File.ReadAllText(Path.Combine(Storage.Root, "media", "pack.txt")),
                profile = bb ? "BB" : "R", target = bb ? "BB" : "RC", affiliation = 5,
                banks = groups, accessories = fx, custom = new Clip[0]
            };
            var file = Path.Combine(output, name);
            p.Save(file + ".dchip");
            var image = Project.Load(file + ".dchip").Build(s => {});
            Storage.Write(file + ".bin", image);
            Console.WriteLine(name + "   " + Rom.Inspect(image) + "   " + Storage.Hash(image));
        }

        static int Main(string[] args)
        {
            if (args.Length != 1 || !Enumerable.Range(0,54).All(i => File.Exists(Storage.BuiltIn(i,"sp5")))) {
                Console.Error.WriteLine("Examples require 54 pre-encoded tracks and an output folder.");
                return 1;
            }
            Directory.CreateDirectory(args[0]);
            SaveExample(args[0], "BB8-Original", true, false);
            SaveExample(args[0], "BB8-Accessories", true, true);
            SaveExample(args[0], "R2-Accessories", false, true);
            return 0;
        }
    }
}
