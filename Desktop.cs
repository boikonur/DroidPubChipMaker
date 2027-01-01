using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Security.Cryptography;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly:System.Reflection.AssemblyTitle("DroidPub - Chip Maker")]
[assembly:System.Reflection.AssemblyProduct("DroidPub - Chip Maker")]
[assembly:System.Reflection.AssemblyDescription("Arrange sound banks, assign events and program Droid Depot sound chips.")]
[assembly:System.Reflection.AssemblyVersion("0.3.1.0")]
[assembly:System.Reflection.AssemblyFileVersion("0.3.1.5")]
[assembly:System.Reflection.AssemblyInformationalVersion("0.3.1-alpha.5")]

namespace ChipMaker
{
    internal sealed class Request
    {
        public string action {get;set;}
        public int serial {get;set;}
        public bool changed {get;set;}
        public bool builtin {get;set;}
        public bool single {get;set;}
        public int id {get;set;}
        public Project project {get;set;}
    }

    internal sealed class Desktop : Form
    {
        const string Home="https://chipmaker.local/index.html";
        readonly WebView2 web=new WebView2();
        CoreWebView2 core;
        string selectedFile,selectedHash;
        string projectPath,projectHash;
        bool busy,dirty,detected;
        readonly string uiTest;
        readonly Timer timer=new Timer { Interval=32000 };
        [STAThread]
        public static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var form=new Desktop(args.Length==2&&args[0]=="--ui-check"?args[1]:null))
                Application.Run(form);
            return Environment.ExitCode;
        }

        Desktop(string test)
        {
            uiTest=test;
            if(test!=null) {
                Storage.State=Path.Combine(Path.GetFullPath(test),"test-state");
                timer.Tick+=(s,e)=>Fail("Windows UI startup timed out.");
                timer.Start();
            }
            Text="DroidPub - Chip Maker  |  0.3.1-alpha.5";
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.CenterScreen;
            Size available=Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            MinimumSize=new Size(Math.Min(960,available.Width),Math.Min(680,available.Height));
            Size=new Size(Math.Min(1560,available.Width),Math.Min(1020,available.Height));
            BackColor=Color.FromArgb(8,18,34);
            web.DefaultBackgroundColor=BackColor;
            web.Dock=DockStyle.Fill;
            Controls.Add(web);
            web.Resize+=(s,e)=>FitView();
            FormClosing+=(s,e)=>{
                if (busy) {e.Cancel=true;return;}
                if (dirty&&uiTest==null&&MessageBox.Show(this,"Close without saving the current project changes?",
                    Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)e.Cancel=true;
            };
            Shown+=Initialize;
        }

        void Fail(string message)
        {
            Environment.ExitCode=1;timer.Stop();
            if(uiTest!=null) File.WriteAllText(Path.Combine(uiTest,"ui-error.txt"),message);
            else MessageBox.Show(this,message,Text,MessageBoxButtons.OK,MessageBoxIcon.Error);
            busy=false;dirty=false;Close();
        }

        // Keep all three panes in view at the common Windows display scales.
        void FitView()
        {
            if(core==null||web.Width<1||web.Height<1)return;
            using (var g=web.CreateGraphics()) {
                double zoom=Math.Min(web.Width/1216.0,web.Height/772.0)*96.0/g.DpiX;
                web.ZoomFactor=Math.Max(.65,Math.Min(1.0,zoom));
            }
        }

        async void Initialize(object sender,EventArgs e)
        {
            try {
                Directory.CreateDirectory(Storage.State);
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Storage.State,"WebView"));
                await web.EnsureCoreWebView2Async(env);
                core=web.CoreWebView2;
                FitView();
                core.SetVirtualHostNameToFolderMapping("chipmaker.local",Path.Combine(Storage.Root,"ui"),CoreWebView2HostResourceAccessKind.Deny);
                core.Settings.AreDevToolsEnabled=false;
                core.Settings.AreDefaultContextMenusEnabled=false;
                core.Settings.AreBrowserAcceleratorKeysEnabled=false;
                core.Settings.AreHostObjectsAllowed=false;
                core.NavigationStarting+=(s,a)=>{if(a.Uri!=Home||busy||dirty)a.Cancel=true;};
                core.NewWindowRequested+=(s,a)=>a.Handled=true;
                core.PermissionRequested+=(s,a)=>a.State=CoreWebView2PermissionState.Deny;
                core.DownloadStarting+=(s,a)=>a.Cancel=true;
                core.WebMessageReceived+=Message;
                core.Navigate(Home);
            } catch(Exception ex){ Fail("Unable to start the editor. Run CheckSetup.exe in the extracted folder to check WebView2 and the app files.\n\n"+ex.Message); }
        }

        void Send(object message)
        {
            if(!IsDisposed&&core!=null)core.PostWebMessageAsJson(Storage.Json().Serialize(message));
        }
        void Report(string text)
        {
            if(InvokeRequired){BeginInvoke(new Action<string>(Report),text);return;}
            Send(new{progress=text});
        }
        string Open(string filter)
        {
            using(var d=new OpenFileDialog{Filter=filter,CheckFileExists=true,RestoreDirectory=true})
                return d.ShowDialog(this)==DialogResult.OK?d.FileName:null;
        }
        string Save(string title,string name,string ext)
        {
            using(var d=new SaveFileDialog {Title=title,FileName=name+"."+ext,DefaultExt=ext,AddExtension=true,
                       Filter=ext.ToUpperInvariant()+" files|*."+ext,OverwritePrompt=true,RestoreDirectory=true})
            {
                if(d.ShowDialog(this)!=DialogResult.OK)return null;
                if(!String.Equals(Path.GetExtension(d.FileName),"."+ext,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Choose a filename ending in ."+ext);
                return d.FileName;
            }
        }

        void ClearImage()
        {
            selectedFile=null;
            selectedHash=null;
        }

        bool CanDiscard(string question)
        {
            return !dirty || MessageBox.Show(this,question,Text,MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        static string Fingerprint(Stream input)
        {
            using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(input));
        }

        async Task<object> OpenProject()
        {
            if(!CanDiscard("Open another project and discard unsaved changes?"))return null;
            string path=Open("Chip Maker project|*.dchip");
            if(path==null)return null;
            if(!String.Equals(Path.GetExtension(path),".dchip",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a .dchip project.");
            var loaded=await Task.Run(()=>{
                // Both the editor and its conflict check must refer to the same bytes.
                using(var held=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    return new{project=Project.Load(path),hash=Fingerprint(held)};
                }
            });
            detected=false;
            projectPath=path;
            projectHash=loaded.hash;
            dirty=false;
            ClearImage();
            return new{project=loaded.project,name=Path.GetFileName(path)};
        }

        // Keep the original open against writers until the atomic replacement.
        // A missing, locked or changed original requires an explicit Save As.
        static string WriteProject(Project project,string path,string expectedHash)
        {
            FileStream original=null;
            try {
                if(expectedHash!=null){
                    try {
                        original=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                        if(original.Length>Storage.MaxProjectBytes || Fingerprint(original)!=expectedHash)return null;
                    } catch(IOException){return null;}
                      catch(UnauthorizedAccessException){return null;}
                }
                project.Save(path);
                using(var saved=File.OpenRead(path))return Fingerprint(saved);
            } finally {if(original!=null)original.Dispose();}
        }

        async Task<object> SaveProject(Project project,bool saveAs)
        {
            if(project==null)throw new InvalidDataException("No project to save.");
            string path=projectPath,hash=null;
            if(!saveAs && path!=null) {
                hash=await Task.Run(()=>WriteProject(project,path,projectHash));
                if(hash==null && MessageBox.Show(this,
                    "The project changed on disk or is no longer available.\n\n"+path+
                    "\n\nUse Save As to save a copy?",Text,MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return null;
            }
            if(hash==null){
                string name=path==null?"Droid-Personality":Path.GetFileNameWithoutExtension(path);
                if(!saveAs && path!=null)name+=" - Copy";
                path=Save("Save project as",name,"dchip");
                if(path==null)return null;
                hash=await Task.Run(()=>WriteProject(project,path,null));
            }
            projectPath=path;
            projectHash=hash;
            dirty=false;
            return Path.GetFileName(path);
        }

        async Task<object> SavePortable(Project project)
        {
            if(project==null)throw new InvalidDataException("No project to save.");
            var stem=projectPath==null?"Droid-Personality":Path.GetFileNameWithoutExtension(projectPath);
            string path=Save("Save portable copy with all custom recordings",stem+" - Portable","dchip");
            if(path==null)return null;
            if(projectPath!=null && String.Equals(Path.GetFullPath(path),Path.GetFullPath(projectPath),StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a different filename to keep the current project separate.");
            await Task.Run(()=>project.SavePortable(path,Report));
            return Path.GetFileName(path);
        }

        async Task<object> Import(bool single)
        {
            using(var d=new OpenFileDialog{Filter="Audio files|*.wav;*.mp3;*.m4a;*.ogg;*.opus;*.aac;*.flac",
                  Multiselect=!single,CheckFileExists=true,RestoreDirectory=true}){
                if(d.ShowDialog(this)!=DialogResult.OK)return null;
                var files=d.FileNames;
                if(files.Length>100)throw new IOException("Import up to 100 sounds at a time.");
                return await Task.Run<object>(()=>{
                    var clips=new System.Collections.Generic.List<Clip>();
                    var errors=new System.Collections.Generic.List<string>();
                    long n=0;
                    foreach(string path in files){
                        string name=Path.GetFileName(path);
                        Report("Converting "+name);
                        try {
                            var bytes=Audio.Import(path);
                            if(n+bytes.Length>32*1024*1024)throw new InvalidDataException("Batch exceeds 32 MiB of converted audio.");
                            n+=bytes.Length;
                            clips.Add(new Clip{name=name,wav=Convert.ToBase64String(bytes)});
                        }catch(Exception ex){errors.Add(name+" — "+ex.Message);}
                    }
                    return new{clips,errors};
                });
            }
        }

        object SelectImage(string file)
        {
            if(new FileInfo(file).Length>Programmer.Capacity)throw new InvalidDataException("BIN exceeds 16 MiB.");
            var image=File.ReadAllBytes(file);
            string details=Rom.Inspect(image);
            selectedFile=file;
            selectedHash=Storage.Hash(image);
            return new{path=file,hash=selectedHash,details,size=image.Length};
        }
        async Task<object> ProgramAction(string cmd,Project project)
        {
            if(uiTest!=null)throw new InvalidOperationException("Hardware is disabled during UI checks.");
            if(cmd=="detect"){
                detected=false;
                var result=await Task.Run(()=>Programmer.Run("detect",null,Report));
                detected=true; return result;
            }
            if(!detected)throw new InvalidOperationException("Detect the connected chip first.");
            if(cmd=="read"){
                string path=Save("Save chip backup to a new file","Backup-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),"bin");
                if(path==null)return null;
                if(File.Exists(path))throw new IOException("Choose a new backup filename. Existing files are kept.");
                return await Task.Run(()=>Programmer.Run("read",path,Report));
            }
            if(cmd=="flashProject" || cmd=="verifyProject")
                return await ProgramProject(cmd=="flashProject"?"flash":"verify",project);
            if(String.IsNullOrEmpty(selectedFile))throw new InvalidOperationException("Build or open a BIN first.");
            return await RunImage(cmd,selectedFile,selectedHash,"Selected BIN\n"+selectedFile);
        }

        async Task<object> ProgramProject(string cmd,Project project)
        {
            if(project==null)throw new InvalidDataException("No project to build.");
            // Build always validates the submitted snapshot. Never fall back to an
            // earlier exported or opened BIN, even on cancellation or build failure.
            Report("Building the current project");
            var bytes=await Task.Run(()=>project.Build(Report));
            string hash=Storage.Hash(bytes);
            string description="Current project\n"+(projectPath==null?"New project":Path.GetFileName(projectPath));
            if(dirty)description+=" (including unsaved changes)";
            string temporary=Path.Combine(Storage.State,"project-"+Guid.NewGuid().ToString("N")+".bin");
            bool created=false;
            try {
                using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    created=true;
                    await output.WriteAsync(bytes,0,bytes.Length);
                }
                return await RunImage(cmd,temporary,hash,description);
            } finally {if(created)File.Delete(temporary);}
        }

        async Task<object> RunImage(string cmd,string imagePath,string expectedHash,string description)
        {
            if(uiTest!=null || !detected || (cmd!="flash" && cmd!="verify"))
                throw new InvalidOperationException("Detect the connected chip first.");
            // Keep the inspected bytes locked through the confirmation and the entire readback.
            using(var held=new FileStream(imagePath,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(held.Length>Programmer.Capacity)throw new IOException("Reselect this BIN.");
                byte[] image=File.ReadAllBytes(imagePath);
                if(Storage.Hash(image)!=expectedHash)throw new IOException("The image has changed on disk. Rebuild or reselect it.");
                string details=Rom.Inspect(image);
                if(cmd=="flash"){
                    string prompt="Erase the entire connected EF4018 chip and program this image?\n\n"+
                        description+"\n"+details+"\nSHA-256\n"+expectedHash+
                        "\n\nAll previous chip contents will be permanently lost. No automatic backup will be made. "+
                        "Use Save backup first if you need a copy. Confirm the correct chip and 3.3 V setup. "+
                        "Keep USB connected until readback finishes.";
                    if(MessageBox.Show(this,prompt,"Erase, program and verify",MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return null;
                }
                return await Task.Run(()=>Programmer.Run(cmd,imagePath,Report));
            }
        }

        async Task<object> Execute(Request r)
        {
            string path;
            switch(r.action){
                case "start":
                    bool hasGplus=Sp5.FindEncoder()!=null;
                    return new{ffmpeg=Audio.Ffmpeg()!=null,hasGplus=hasGplus,builtin=Sp5.ForceBuiltin||!hasGplus,test=uiTest!=null};
                case "encoder":
                    // This setting only affects the running app and its own children.
                    Environment.SetEnvironmentVariable("DROIDPUB_ENCODER", r.builtin ? "builtin" : null);
                    ClearImage();
                    return Sp5.UseBuiltin;
                case "new":
                    if(!CanDiscard("Start a new project and discard unsaved changes?"))return null;
                    detected=false;
                    projectPath=projectHash=null;
                    dirty=false;
                    ClearImage();
                    return true;
                case "save": case "saveAs":return await SaveProject(r.project,r.action=="saveAs");
                case "portable":return await SavePortable(r.project);
                case "setup":
                    if(uiTest!=null)throw new InvalidOperationException("Setup is disabled during UI checks.");
                    string checker=Path.Combine(Storage.Root,"CheckSetup.exe");
                    if(!File.Exists(checker))throw new FileNotFoundException("Extract CheckSetup.exe from the Windows ZIP.");
                    using(var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(checker){
                        UseShellExecute=false,WorkingDirectory=Storage.Root
                    }))return true;
                case "open":return await OpenProject();
                case "import":return await Import(r.single);
                case "wav": case "sp5":
                    r.project.Validate();path=Save("Export selected sound","Sound-"+(r.id+1),r.action);
                    if(path==null)return null;
                    await Task.Run(()=>Storage.Write(path,r.action=="wav"?r.project.Sound(r.id):
                                  Audio.GetSp5Bytes(r.project,r.id)));
                    return path;
                case "build":
                    r.project.Validate();
                    path=Save("Export GP_SPIFI image",r.project.profile=="R"?"R2-custom":"BB8-custom","bin");
                    if(path==null)return null;
                    ClearImage();
                    var bytes=await Task.Run(()=>r.project.Build(Report));
                    Storage.Write(path,bytes);
                    return SelectImage(path);
                case "bin":
                    path=Open("GP_SPIFI image|*.bin");if(path==null)return null;
                    ClearImage();
                    return SelectImage(path);
                case "detect": case "flash": case "read": case "verify":
                case "flashProject": case "verifyProject":return await ProgramAction(r.action,r.project);
                default:throw new InvalidOperationException("Unknown command.");
            }
        }

        async void Message(object sender,CoreWebView2WebMessageReceivedEventArgs evt)
        {
            if(evt.Source!=Home||busy)return;
            Request r=null;
            try {
                r=Storage.Json().Deserialize<Request>(evt.WebMessageAsJson);
                if(r==null)return;
                if(r.action=="dirty"){dirty=true;ClearImage();return;}
                if(uiTest!=null&&r.action!="start"){
                    if(r.action=="ready"){
                        try {
                            await Task.Delay(300);
                            using(var f=File.Create(Path.Combine(uiTest,"editor.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,f);
                            var testFile=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui-check.js");
                            if(File.Exists(testFile)) {
                                await core.ExecuteScriptAsync("$('editPage').click();");
                                await Task.Delay(180);
                                using(var f=File.Create(Path.Combine(uiTest,"events.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,f);
                                await core.ExecuteScriptAsync("$('soundPage').click(); $('projectMenu').click();");
                                await Task.Delay(180);
                                using(var f=File.Create(Path.Combine(uiTest,"menu.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,f);
                                await core.ExecuteScriptAsync("toggleMenu(false)");
                                string testResult=await core.ExecuteScriptAsync(File.ReadAllText(testFile));
                                // WebView2 returns before decodeAudioData resolves. Wait for the import test.
                                for (int attempt=0; testResult=="\"pending\"" && attempt<100; attempt++){
                                    await Task.Delay(50);
                                    testResult=await core.ExecuteScriptAsync("window.uiCheckResult");
                                }
                                if(testResult!="true"){ Fail("Editor checks failed. "+testResult);return; }
                                await Task.Delay(300);
                                using(var f=File.Create(Path.Combine(uiTest,"program.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,f);
                            }
                            timer.Stop();
                        } catch(Exception error){Fail(error.Message);return;}
                        Close();
                    }
                    return;
                }
                busy=true;
                var result=await Execute(r);
                Send(new{serial=r.serial,result});
            }catch(Exception ex){
                if(r!=null&&(r.action=="detect"||r.action=="flash"||r.action=="verify"||r.action=="read"||
                    r.action=="flashProject"||r.action=="verifyProject"))detected=false;
                Send(new{serial=r==null?0:r.serial,error=ex.Message});
            }finally{busy=false;}
        }
    }
}
