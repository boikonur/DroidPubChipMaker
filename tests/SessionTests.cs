// Compile this test separately, without Programmer.cs. The host resolves these
// dialog doubles instead of opening any real windows. No USB code is linked.
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ChipMaker
{
    internal static class Programmer
    {
        internal const int Capacity = 16 * 1024 * 1024;
        internal static string LastPath, LastHash;
        internal static int Calls;
        internal static bool Fail;

        internal static string Run(string action, string path, Action<string> report)
        {
            ++Calls;
            if (action == "detect") return action;
            if (action != "verify" && action != "flash") throw new Exception("Unexpected action " + action);
            LastPath = path;
            LastHash = Storage.Hash(File.ReadAllBytes(path));
            if (Fail) throw new IOException("Simulated disconnect");
            return action;
        }
    }

    internal static class MessageBox
    {
        internal static string LastPrompt;
        internal static DialogResult Answer = DialogResult.No;

        internal static DialogResult Show(object owner, string message, string title,
            MessageBoxButtons buttons, MessageBoxIcon icon,
            MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
        {
            if (buttons != MessageBoxButtons.OK && defaultButton != MessageBoxDefaultButton.Button2)
                throw new Exception("A confirmation must default to No or Cancel.");
            LastPrompt = message;
            return Answer;
        }
    }

    internal sealed class SaveFileDialog : IDisposable
    {
        internal static string NextPath;
        internal static int Shown;
        public string Title, FileName, DefaultExt, Filter;
        public bool AddExtension, OverwritePrompt, RestoreDirectory;
        public DialogResult ShowDialog(object owner)
        {
            ++Shown;
            FileName = NextPath;
            return FileName == null ? DialogResult.Cancel : DialogResult.OK;
        }
        public void Dispose() {}
    }

    internal sealed class OpenFileDialog : IDisposable
    {
        internal static string NextPath;
        public string FileName, Filter;
        public string[] FileNames = new string[0];
        public bool CheckFileExists, RestoreDirectory, Multiselect;
        public DialogResult ShowDialog(object owner)
        {
            FileName = NextPath;
            return FileName == null ? DialogResult.Cancel : DialogResult.OK;
        }
        public void Dispose() {}
    }

    internal sealed class SessionTests
    {
        const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        const string Pack = "session-test";
        readonly Desktop app;
        readonly Project project;
        int checks;

        // A structurally valid synthetic SP5 payload. Reusing the same track
        // avoids any dependency on private media, FFmpeg or the native encoder.
        static void PrepareFixture(string media)
        {
            Directory.CreateDirectory(Path.Combine(media, "sp5"));
            File.WriteAllText(Path.Combine(media, "pack.txt"), Pack);
            byte[] track = {
                0, 255, 0, 255, 71, 69, 78, 69, 82, 65, 76, 80, 76, 85, 83, 32,
                83, 80, 0, 0, 254, 2, 33, 0, 16, 0, 224, 46, 0, 0, 16, 164,
                0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0,
                2, 25, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21
            };
            File.WriteAllBytes(Storage.BuiltIn(0, "sp5"), track);
        }

        SessionTests(Desktop host)
        {
            app = host;
            project = new Project {
                version = 1, pack = Pack, profile = "BB", target = "RC", affiliation = 5,
                accessories = true, custom = new Clip[0],
                banks = new[] {
                    new int[1], new int[1], new int[1], new int[1], new int[1], new int[1],
                    new int[3], new int[1], new int[0], new int[0], new int[2], new int[2]
                }
            };
        }

        void Check(bool success, string label)
        {
            if (!success) throw new Exception("Session test failed: " + label);
            ++checks;
        }

        object Get(string name) { return typeof(Desktop).GetField(name, PrivateInstance).GetValue(app); }
        void Set(string name, object value) { typeof(Desktop).GetField(name, PrivateInstance).SetValue(app, value); }

        object Call(string action, bool builtin = false)
        {
            var request = new Request { action = action, project = project, builtin = builtin };
            var method = typeof(Desktop).GetMethod("Execute", PrivateInstance);
            var task = (Task<object>)method.Invoke(app, new object[] {request});
            return task.GetAwaiter().GetResult();
        }

        void Reject<T>(string action) where T : Exception
        {
            try { Call(action); }
            catch (T) { ++checks; return; }
            throw new Exception("Expected " + typeof(T).Name + " for " + action);
        }

        void SaveAndOpen()
        {
            string first = Path.Combine(Storage.State, "first.dchip");
            string copy = Path.Combine(Storage.State, "copy.dchip");
            SaveFileDialog.NextPath = first;
            Check((string)Call("save") == "first.dchip" && SaveFileDialog.Shown == 1, "initial save dialog");
            project.affiliation = 9;
            Check((string)Call("save") == "first.dchip" && Project.Load(first).affiliation == 9 &&
                  SaveFileDialog.Shown == 1, "quick save to the original");
            project.affiliation = 5;
            SaveFileDialog.NextPath = copy;
            Check((string)Call("saveAs") == "copy.dchip" && Project.Load(first).affiliation == 9 &&
                  SaveFileDialog.Shown == 2, "save as preserves original");
            OpenFileDialog.NextPath = first;
            Check(Call("open") != null && (string)Get("projectPath") == first, "open sets quick save path");

            Set("dirty", true);
            File.AppendAllText(first, "  ");
            MessageBox.Answer = DialogResult.Cancel;
            Check(Call("save") == null && (bool)Get("dirty") && Project.Load(first).affiliation == 9,
                  "cancel on external change");
            MessageBox.Answer = DialogResult.OK;
            Check((string)Call("save") == "copy.dchip" && Project.Load(first).affiliation == 9 &&
                  Project.Load(copy).affiliation == 5, "save conflict as a copy");
            Set("dirty", true);
            Reject<IOException>("portable");
            string portable = Path.Combine(Storage.State, "portable.dchip");
            SaveFileDialog.NextPath = portable;
            Check((string)Call("portable") == "portable.dchip" && (string)Get("projectPath")==copy &&
                  (bool)Get("dirty") && Project.Load(portable).affiliation == 5, "portable copy independent of quick save");
            SaveFileDialog.NextPath = null;
            Check(Call("portable") == null && (bool)Get("dirty"), "portable cancel preserves edits");
            MessageBox.Answer = DialogResult.No;
            Check(Call("new") == null && (string)Get("projectPath") == copy, "cancel new project");
        }

        void DirectActions()
        {
            string prior = Environment.GetEnvironmentVariable("DROIDPUB_ENCODER");
            try {
                Set("selectedFile", "previous.bin");
                Set("selectedHash", "previous");
                Check((bool)Call("encoder", true) && Sp5.ForceBuiltin && Get("selectedFile") == null &&
                      Get("selectedHash") == null, "select built-in encoder and clear stale image");
                Check((bool)Call("encoder") == (Sp5.FindEncoder() == null) && !Sp5.ForceBuiltin,
                      "restore automatic encoder selection");
            } finally { Environment.SetEnvironmentVariable("DROIDPUB_ENCODER", prior); }
            Set("selectedFile", "unrelated.bin");
            Set("selectedHash", "wrong");
            Reject<InvalidOperationException>("verifyProject");
            Reject<InvalidOperationException>("flashProject");
            Check(Programmer.Calls == 0, "detect required before building for hardware");
            Check((string)Call("detect") == "detect", "mock detect");
            Check((string)Call("verifyProject") == "verify" &&
                  Programmer.LastHash == Storage.Hash(project.Build(s => {})), "verify submitted project");
            string firstPath = Programmer.LastPath, firstHash = Programmer.LastHash;
            Check(Path.GetDirectoryName(firstPath) == Storage.State && !File.Exists(firstPath) &&
                  (string)Get("selectedFile") == "unrelated.bin", "separate temporary BIN and cleanup");

            MessageBox.Answer = DialogResult.No;
            Check(Call("flashProject") == null && Programmer.Calls == 2 &&
                  MessageBox.LastPrompt.Contains("copy.dchip") && MessageBox.LastPrompt.Contains(firstHash) &&
                  !MessageBox.LastPrompt.Contains(Storage.State), "cancel before programming");
            Check(Directory.GetFiles(Storage.State, "*.bin").Length == 0, "cancel cleanup");

            project.affiliation = 1;
            MessageBox.Answer = DialogResult.Yes;
            Check((string)Call("flashProject") == "flash" && Programmer.LastPath != firstPath &&
                  Programmer.LastHash != firstHash && MessageBox.LastPrompt.Contains(Programmer.LastHash) &&
                  !File.Exists(Programmer.LastPath), "confirmed image uses the latest edit");
            Programmer.Fail = true;
            Reject<IOException>("verifyProject");
            Programmer.Fail = false;
            Check(Directory.GetFiles(Storage.State, "*.bin").Length == 0, "error cleanup");

            Check((bool)Call("new") && Get("selectedFile") == null && Get("selectedHash") == null &&
                  Get("projectPath") == null && Get("projectHash") == null && !(bool)Get("dirty") && !(bool)Get("detected"),
                  "new clears project and explicit BIN");
            Set("uiTest", "disabled-hardware");
            int calls = Programmer.Calls;
            Reject<InvalidOperationException>("detect");
            Reject<InvalidOperationException>("flashProject");
            Check(Programmer.Calls == calls, "UI test cannot reach the programmer");
        }

        [STAThread]
        static int Main()
        {
            // build.ps1 gives the test a dedicated staging folder. Never replace
            // or delete a media directory that was present before this run.
            string media = Path.Combine(Storage.Root, "media");
            if (Directory.Exists(media)) throw new IOException("Run SessionTests in an empty staging directory.");
            Storage.State = Path.Combine(Storage.Root, "state-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Storage.State);
            try
            {
                PrepareFixture(media);
                using (var app = (Desktop)Activator.CreateInstance(typeof(Desktop), PrivateInstance, null, new object[] {null}, null))
                {
                    // This test has no message pump. Never show the form or initialize the browser.
                    SynchronizationContext.SetSynchronizationContext(null);
                    var suite = new SessionTests(app);
                    suite.SaveAndOpen();
                    suite.DirectActions();
                    Console.WriteLine("Native session checks passed: " + suite.checks + " (mock dialogs and programmer).");
                }
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                Directory.Delete(Storage.State, true);
                if (Directory.Exists(media)) Directory.Delete(media, true);
            }
        }
    }
}
