// Standalone .NET Framework x86 diagnostic. No WebView2 references, native
// library loading, external processes, USB enumeration or programmer calls.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ChipMaker
{
    internal sealed class SetupCheck : Form
    {
        const string Title = "DroidPub - Chip Maker";
        const int ClipCount = 54;
        readonly RichTextBox report = new RichTextBox();
        readonly Font heading;
        readonly Label status = new Label();

        static bool Present(string file)
        {
            var info = new FileInfo(Path.Combine(Storage.Root, file));
            return info.Exists && info.Length > 0;
        }

        // Check the machine type without executing third-party DLLs.
        static bool X86(string path)
        {
            if (!File.Exists(path)) return false;
            using (var file = File.OpenRead(path))
            using (var reader = new BinaryReader(file))
            {
                if (file.Length < 64 || reader.ReadUInt16() != 0x5a4d) return false;
                file.Position = 60;
                int offset = reader.ReadInt32();
                if (offset < 64 || offset > file.Length - 6) return false;
                file.Position = offset;
                return reader.ReadUInt32() == 0x4550 && reader.ReadUInt16() == 0x014c;
            }
        }

        static string Framework()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
            {
                int release = key == null ? 0 : Convert.ToInt32(key.GetValue("Release", 0));
                return release >= 528040 ? "[OK] .NET Framework 4.8 or later (release " + release + ")."
                    : "[Check] .NET Framework 4.8 or later is required.";
            }
        }

        static string WebView()
        {
            // This program is x86, so HKLM uses the 32-bit EdgeUpdate view.
            const string client = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            using (var key = hive.OpenSubKey(client))
            {
                Version version;
                if (key != null && Version.TryParse(key.GetValue("pv") as string, out version) && version.Major > 0)
                    return "[OK] Microsoft Edge WebView2 Runtime " + version + " registered.";
            }
            return "[Check] Microsoft Edge WebView2 Runtime registration missing. Install or repair the Evergreen Runtime.";
        }

        static string Package()
        {
            string[] required = {
                Title + ".exe", "ChipAudio.exe", "DroidPub.Sp5.dll", "DroidPub.Programmer.dll", "Microsoft.Web.WebView2.Core.dll",
                "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll", @"media\pack.txt",
                @"ui\index.html", @"ui\console.css", @"ui\desktop.css", @"ui\library.js",
                @"ui\editor.js", @"ui\desktop.js"
            };
            var missing = required.Where(file => !Present(file)).ToArray();
            if (missing.Length != 0)
                return "[Check] Extract the complete Windows ZIP. Missing or empty files include " + String.Join(", ", missing) + ".";
            if (!X86(Path.Combine(Storage.Root, "WebView2Loader.dll")))
                return "[Check] Restore the x86 WebView2Loader.dll supplied with the app.";
            return "[OK] Editor, interface files, WebView2 libraries and audio helper present.";
        }

        static string Starter(string extension)
        {
            int valid = 0, broken = 0;
            for (int id = 0; id < ClipCount; id++)
            {
                string path = Storage.BuiltIn(id, extension);
                if (!File.Exists(path)) continue;
                try
                {
                    if (extension == "sp5") Rom.ReadSp5(path);
                    else
                    {
                        if (new FileInfo(path).Length > 12000 * 2 * 180 + 44) throw new InvalidDataException();
                        Audio.CheckPcm(File.ReadAllBytes(path));
                    }
                    valid++;
                }
                catch (InvalidDataException) { broken++; }
                catch (IOException) { broken++; }
            }
            string count = valid + "/" + ClipCount + " valid starter " + extension.ToUpperInvariant() + " files. ";
            if (broken > 0) return "[Check] " + count + broken + " unreadable or damaged. Extract the full pack again.";
            if (extension == "wav")
                return valid == ClipCount ? "[OK] " + count : "[Check] " + count + "Restore the complete media folder.";
            return valid == ClipCount
                ? "[OK] " + count + "These sounds can build without G+."
                : "[Note] " + count + "Missing SP5 tracks will be encoded from their WAV files.";
        }

        static string Encoder()
        {
            if (!Present("ChipAudio.exe")) return "[Check] Restore ChipAudio.exe from the Windows ZIP.";
            return Sp5.UseBuiltin
                ? "[OK] Built-in SP5 encoder selected (experimental). No G+ installation required."
                : "[OK] Installed G+ encoder selected. A built-in SP5 encoder is also available.";
        }

        static string Converter()
        {
            return String.IsNullOrEmpty(Audio.Ffmpeg())
                ? "[Optional] FFmpeg unavailable. WebView2 can still import supported formats."
                : "[OK] FFmpeg found for extra audio formats.";
        }

        static string Driver()
        {
            foreach (string name in new[] { "CH341_A64", "CH341", "CH341_M64", "CH341_I64" })
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name))
            {
                if (key != null && Convert.ToInt32(key.GetValue("Start", 4)) < 4)
                    return "[OK] WCH CH341A parallel/SPI driver registered (" + name + ").";
            }
            return "[Optional] CH341A parallel/SPI driver missing or disabled. Use the WCH driver for physical chips.";
        }

        static string WchDll()
        {
            string file = Environment.GetEnvironmentVariable("CHIPMAKER_WCH_DLL");
            if (String.IsNullOrWhiteSpace(file))
                file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    Environment.Is64BitOperatingSystem ? "SysWOW64" : "System32", "CH341DLL.DLL");
            else if (file.Length < 4 || !Char.IsLetter(file[0]) || file[1] != ':' ||
                     (file[2] != '\\' && file[2] != '/') ||
                     !String.Equals(Path.GetFileName(file), "CH341DLL.DLL", StringComparison.OrdinalIgnoreCase))
                return "[Check] CHIPMAKER_WCH_DLL must point to a trusted local x86 CH341DLL.DLL.";
            return X86(file) ? "[OK] 32-bit CH341DLL.DLL present."
                : "[Optional] The x86 CH341DLL.DLL is missing or incompatible. It is required for USB programming.";
        }

        static string Inspect(string label, Func<string> check)
        {
            try { return check().TrimEnd(); }
            catch (Exception ex) { return "[Check] Could not inspect " + label + ". " + ex.Message; }
        }

        static IEnumerable<string> Lines()
        {
            yield return "Windows editor";
            yield return Inspect(".NET Framework", Framework);
            yield return Inspect("WebView2", WebView);
            yield return Inspect("app files", Package);
            yield return "Sounds and conversion";
            yield return Inspect("WAV clips", () => Starter("wav"));
            yield return Inspect("SP5 tracks", () => Starter("sp5"));
            yield return Inspect("G+ encoder", Encoder);
            yield return Inspect("FFmpeg", Converter);
            yield return "USB programmer";
            string usb = Inspect("CH341A", delegate { return Programmer.HasWinUsbAdapter() ? "[OK] CH341A WinUSB interface present (experimental)." : ""; });
            if (usb.Length > 0) yield return usb;
            else {
                yield return Inspect("WCH driver", Driver);
                yield return Inspect("WCH DLL", WchDll);
            }
            yield return "[Note] No USB device was opened. To test a real chip, start " + Title + ".exe in Windows and select Detect chip.";
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length != 0)
            {
                if (args.Length != 2 || args[0] != "--report" || String.IsNullOrWhiteSpace(args[1])) return 2;
                try
                {
                    using (var file = new FileStream(args[1], FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var output = new StreamWriter(file, new UTF8Encoding(false)))
                    {
                        output.WriteLine(Title + " - Check Setup");
                        foreach (var line in Lines()) output.WriteLine(line);
                    }
                    return 0;
                }
                catch (Exception) { return 1; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var form = new SetupCheck()) Application.Run(form);
            return 0;
        }

        SetupCheck()
        {
            Text = Title + " - Check Setup";
            Font = new Font("Segoe UI", 10);
            heading = new Font(Font, FontStyle.Bold);
            BackColor = Color.FromArgb(11, 21, 35);
            ForeColor = Color.White;
            Padding = new Padding(18);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(520, 390);
            ClientSize = new Size(700, 540);
            report.Dock = DockStyle.Fill;
            report.ReadOnly = true;
            report.BackColor = BackColor;
            report.BorderStyle = BorderStyle.None;
            report.DetectUrls = false;
            report.ScrollBars = RichTextBoxScrollBars.Vertical;
            status.Dock = DockStyle.Top;
            status.Height = 30;
            status.Text = "Check Setup reads local files and settings. It makes no changes.";
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft };
            var close = AddButton(bar, "Close", (s,e) => Close());
            AddButton(bar, "Copy report", (s,e) => {
                try { Clipboard.SetText(Text + Environment.NewLine + report.Text); status.Text = "Report copied."; }
                catch (System.Runtime.InteropServices.ExternalException) { status.Text = "Clipboard busy. Try again."; }
            });
            AddButton(bar, "Check again", (s,e) => RefreshReport());
            Controls.Add(report);
            Controls.Add(bar);
            Controls.Add(status);
            CancelButton = close;
            Shown += (s,e) => RefreshReport();
        }

        Button AddButton(FlowLayoutPanel bar, string text, EventHandler handler)
        {
            var button = new Button { Text = text, AutoSize = true, Padding = new Padding(7, 3, 7, 3),
                FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(27, 62, 92) };
            button.Click += handler;
            bar.Controls.Add(button);
            return button;
        }

        void RefreshReport()
        {
            status.Text = "Local files and settings only. Nothing installed or changed.";
            report.Clear();
            foreach (var line in Lines())
            {
                bool title = line[0] != '[';
                report.SelectionFont = title ? heading : Font;
                report.SelectionColor = title ? Color.LightSkyBlue :
                    line.StartsWith("[OK]") ? Color.Honeydew : Color.Wheat;
                report.AppendText((title && report.TextLength != 0 ? "\n" : "") + line + "\n");
            }
            report.Select(0, 0);
            report.ScrollToCaret();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && heading != null) heading.Dispose();
            base.Dispose(disposing);
        }
    }
}
