using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using System.Xml;

namespace VoltexScope {
    public static class Maintenance {
        static string DataFolder {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoltexStudio");}}
        static bool Same(string a,string b){return string.Equals(Path.GetFullPath(a).TrimEnd('\\'),Path.GetFullPath(b).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);}
        internal static void Preflight(){
            if(!Same(LocalTakes.Root,DataFolder))throw new IOException("请从正式工作台执行维护，当前使用的是独立测试资料夹。");
            using(var game=GameRecorder.FindGame())if(game!=null)throw new IOException("请先退出 SDVX，再卸载或恢复出厂设置，以便释放游戏联动文件。");
            foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Application.ExecutablePath)))using(p){
                if(p.Id!=Process.GetCurrentProcess().Id && p.MainWindowHandle!=IntPtr.Zero && Same(p.MainModule.FileName,Application.ExecutablePath))
                    throw new IOException("请先关闭另一个工作台窗口。");
            }
        }
        internal static void Launch(bool uninstall,bool keep){
            string eventName=@"Local\VoltexStudio.Maintain."+Guid.NewGuid().ToString("N");
            var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)};
            // Load into memory so the installation can be removed after its UI exits.
            start.Arguments="-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop';try{"+
                "$dir=$env:VST_MAINT_DIR;[void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes([IO.Path]::Combine($dir,'NAudio.dll')));"+
                "[void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes([IO.Path]::Combine($dir,'VoltexStudio.exe')));"+
                "[VoltexScope.Maintenance]::Finish($dir,[int]$env:VST_MAINT_PID,$env:VST_MAINT_EVENT,$env:VST_MAINT_KIND -eq 'remove',$env:VST_MAINT_KEEP -eq '1')"+
                "}catch{Add-Type -AssemblyName System.Windows.Forms;[void][Windows.Forms.MessageBox]::Show($_.Exception.GetBaseException().Message,'工作台维护未完成');exit 1}\"";
            start.EnvironmentVariables["VST_MAINT_DIR"]=Application.StartupPath;
            start.EnvironmentVariables["VST_MAINT_PID"]=Process.GetCurrentProcess().Id.ToString();
            start.EnvironmentVariables["VST_MAINT_EVENT"]=eventName;start.EnvironmentVariables["VST_MAINT_KIND"]=uninstall?"remove":"reset";start.EnvironmentVariables["VST_MAINT_KEEP"]=keep?"1":"0";
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,eventName))
            using(var child=Process.Start(start)){
                if(!ready.WaitOne(8000))throw new IOException("维护程序未能就绪，工作台仍然打开。");
            }
        }
        public static void Finish(string dir,int parentId,string eventName,bool uninstall,bool keep){
            string exe=Path.Combine(dir,"VoltexStudio.exe");
            using(var parent=Process.GetProcessById(parentId))
            using(var ready=EventWaitHandle.OpenExisting(eventName)){
                if(!Same(exe,parent.MainModule.FileName))throw new IOException("工作台路径已改变。");
                ready.Set();if(!parent.WaitForExit(20000))throw new IOException("工作台仍在运行，请重新执行维护。");
            }
            var limit=DateTime.UtcNow.AddSeconds(18);
            for(;;){
                bool found=false;
                foreach(var p in Process.GetProcessesByName("VoltexStudio"))using(p){
                    try{if(!p.HasExited && Same(exe,p.MainModule.FileName))found=true;}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                }
                if(!found)break;
                if(DateTime.UtcNow>=limit)throw new IOException("另一个工作台进程仍在使用文件，请关闭后重试。");
                Thread.Sleep(120);
            }
            if(Directory.Exists(DataFolder))ClearProfile(DataFolder,keep);
            if(uninstall)RemovePackage(dir);
            else Process.Start(new ProcessStartInfo(exe){WorkingDirectory=dir,UseShellExecute=true});
        }
        static bool Link(string path){return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;}
        static void RemoveEntry(string path){
            if(!Directory.Exists(path)){File.Delete(path);return;}
            if(!Link(path))foreach(string item in Directory.GetFileSystemEntries(path))RemoveEntry(item);
            Directory.Delete(path);
        }
        internal static void ClearProfile(string root,bool keep){
            if(Link(root))throw new IOException("资料夹是目录链接，已停止清理。");
            foreach(string path in Directory.GetFileSystemEntries(root)){
                string name=Path.GetFileName(path);
                if(keep && new[]{"Replays","PracticeAudio","last-take.csv"}.Contains(name,StringComparer.OrdinalIgnoreCase))continue;
                RemoveEntry(path);
            }
            if(!Directory.EnumerateFileSystemEntries(root).Any())Directory.Delete(root);
        }
        static string Hash(string file){
            using(var stream=File.OpenRead(file))using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
        }
        internal static void RemovePackage(string root){
            root=Path.GetFullPath(root).TrimEnd('\\');
            if(root.Length<=3 || Link(root))throw new IOException("安装目录无效。");
            string studio=Path.Combine(root,"VoltexStudio.exe");
            if(Assembly.ReflectionOnlyLoad(File.ReadAllBytes(studio)).ManifestModule.ModuleVersionId!=typeof(Maintenance).Assembly.ManifestModule.ModuleVersionId)throw new IOException("程序已被替换，请从新版本重新执行卸载。");
            bool checkout=Directory.Exists(Path.Combine(root,".git")) || File.Exists(Path.Combine(root,".git"));
            var folders=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using(var input=new StreamReader(typeof(Maintenance).Assembly.GetManifestResourceStream("VoltexStudio.Files"))){
                string line;while((line=input.ReadLine())!=null){
                    if(line.Length<66)continue;
                    string rel=line.Substring(65),path=Path.GetFullPath(Path.Combine(root,rel));
                    if(checkout && rel!="VoltexOverlay.exe" && rel!="NAudio.dll")continue;
                    if(!path.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase) || !File.Exists(path) || Link(path))continue;
                    bool safe=true;var ancestors=new System.Collections.Generic.List<string>();
                    for(string parent=Path.GetDirectoryName(path);!Same(parent,root);parent=Path.GetDirectoryName(parent)){
                        if(Link(parent)){safe=false;break;}ancestors.Add(parent);
                    }
                    if(safe && Hash(path)==line.Substring(0,64)){File.Delete(path);foreach(string parent in ancestors)folders.Add(parent);}
                }
            }
            File.Delete(studio);
            foreach(string path in folders.OrderByDescending(p=>p.Length))
                if(Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path);
            if(!Directory.EnumerateFileSystemEntries(root).Any())Directory.Delete(root);
        }
        static XmlDocument Document(string path){var doc=new XmlDocument{XmlResolver=null,PreserveWhitespace=true};doc.Load(path);return doc;}
        const string Options="//game[@name='Sound Voltex']/options";
        static string Value(XmlNode options,string name){
            var n=options.SelectSingleNode("option[@name='"+name+"']/@value");return n==null?"":n.Value;
        }
        static string FilterReceipt {get{return Path.Combine(DataFolder,"api-filter-removal.txt");}}
        internal static bool PendingFilters {get{return File.Exists(FilterReceipt);}}
        internal static void RemoveFilters(){
            if(!PendingFilters)return;
            string game=Library.ConfiguredRoot()??Library.DefaultRoot(),cfg=ControllerBindings.FindFile(game);int port;
            if(game==null || !Library.IsRoot(game) || cfg==null || !int.TryParse(File.ReadAllText(FilterReceipt),out port))throw new IOException("无法核对原游戏的联动端口。");
            if(Value(Document(cfg).SelectSingleNode(Options),"api")==port.ToString())throw new IOException("原联动端口仍启用，已保留它的访问限制。");
            game=Installation.Nearby(Path.GetDirectoryName(cfg))??game;
            foreach(string name in new[]{"spice64.exe","spice.exe"})VoltexLoopbackFilter.Remove(Path.Combine(game,name),port);
        }
        static void RemoveNativeWorkbench(){
            string receipt=Path.Combine(DataFolder,"native-workbench-install.txt");
            if(!File.Exists(receipt))return;
            var installed=File.ReadAllLines(receipt);
            if(installed.Length!=3 || !string.Equals(Path.GetFileName(installed[1]),"VoltexNativeWorkbench.dll",StringComparison.OrdinalIgnoreCase))
                throw new IOException("原生工作台安装记录无效。");
            if(File.Exists(installed[0])){
                var original=Hash(installed[0]);var doc=Document(installed[0]);
                var entry=doc.SelectSingleNode(Options+"/option[@name='k']/@value");
                if(entry!=null){
                    string name=Path.GetFileName(installed[1]);
                    var words=entry.Value.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                    if(words.Contains(name,StringComparer.OrdinalIgnoreCase)){
                        entry.Value=string.Join(" ",words.Where(w=>!w.Equals(name,StringComparison.OrdinalIgnoreCase)));
                        string tmp=installed[0]+"."+Guid.NewGuid().ToString("N")+".tmp";
                        try{doc.Save(tmp);if(Hash(installed[0])!=original)throw new IOException("游戏配置已变更，请重试。");File.Replace(tmp,installed[0],null);}
                        finally{if(File.Exists(tmp))File.Delete(tmp);}
                    }
                }
            }
            if(File.Exists(installed[1]) && Hash(installed[1])==installed[2])File.Delete(installed[1]);
            File.Delete(receipt);
        }
        internal static void RestoreGameOptions(){
            RemoveNativeWorkbench();
            string game=Library.ConfiguredRoot()??Library.DefaultRoot(),cfg=ControllerBindings.FindFile(game);
            if(cfg==null || !File.Exists(cfg))return;
            game=Installation.Nearby(Path.GetDirectoryName(cfg))??game;
            string initialHash=Hash(cfg);var doc=Document(cfg);var current=doc.SelectSingleNode(Options);if(current==null)return;
            var backups=Directory.Exists(DataFolder)?Directory.GetFiles(DataFolder,"spice-before-windowed-*.xml").OrderBy(p=>p,StringComparer.Ordinal).ToArray():new string[0];
            string port=Value(current,"api");bool changed=false;
            if(backups.Length!=0){
                var old=Document(backups[0]).SelectSingleNode(Options);
                var last=Directory.GetFiles(DataFolder,"spice-*.xml").OrderByDescending(File.GetLastWriteTimeUtc)
                    .Select(p=>Document(p).SelectSingleNode(Options)).FirstOrDefault(o=>o!=null && Value(o,"api")==port && Value(o,"apipass")==Value(current,"apipass"));
                if(old!=null)foreach(var pair in new[]{new[]{"w","/ENABLED"},new[]{"sp2x-windowborder","1"},new[]{"api",port},new[]{"apipass",Value(current,"apipass")}}){
                    if((pair[0]=="api" || pair[0]=="apipass") && (last==null || Value(old,"api")!=""))continue;
                    var node=current.SelectSingleNode("option[@name='"+pair[0]+"']");
                    if(node==null || Value(current,pair[0])!=pair[1] || Value(current,pair[0])==Value(old,pair[0]))continue;
                    node.Attributes["value"].Value=Value(old,pair[0]);changed=true;
                }
            }
            var gradeBackups=Directory.GetFiles(Path.GetDirectoryName(cfg),Path.GetFileName(cfg)+".before-grades-*.bak")
                .Where(p=>{Guid id;string name=Path.GetFileNameWithoutExtension(p);return Guid.TryParseExact(name.Substring(name.LastIndexOf('-')+1),"N",out id);}).ToArray();
            var dll=current.SelectSingleNode("option[@name='k']/@value");bool provider=false;
            if(dll!=null && gradeBackups.Length!=0){
                var words=dll.Value.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                provider=words.Contains("VoltexGradeProvider.dll",StringComparer.OrdinalIgnoreCase);
                if(provider){dll.Value=string.Join(" ",words.Where(x=>!x.Equals("VoltexGradeProvider.dll",StringComparison.OrdinalIgnoreCase)));changed=true;}
            }
            int originalPort;
            if(game!=null && int.TryParse(port,out originalPort) && originalPort>0 && originalPort<=65533 && Value(current,"api")!=port)
                File.WriteAllText(FilterReceipt,port);
            if(changed){string tmp=cfg+"."+Guid.NewGuid().ToString("N")+".tmp";try{doc.Save(tmp);if(Hash(cfg)!=initialHash)throw new IOException("游戏配置已变更，请重试。");File.Replace(tmp,cfg,null);}finally{File.Delete(tmp);}}
            if(game!=null && Library.IsRoot(game)){
                if(provider)File.Delete(Path.Combine(game,"VoltexGradeProvider.dll"));
                string practice=Path.Combine(game,"data_mods",PracticeSlot.Layer);
                if(Directory.Exists(practice) && !Link(Path.GetDirectoryName(practice)) && !Link(practice) && File.Exists(Path.Combine(practice,".voltex-practice-v1")))RemoveEntry(practice);
            }
            foreach(string path in gradeBackups)File.Delete(path);
        }
    }
}
