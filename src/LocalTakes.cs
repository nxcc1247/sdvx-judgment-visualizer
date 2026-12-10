using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace VoltexScope {
    internal static class LocalTakes {
        internal static string Root {get{return Environment.GetEnvironmentVariable("VOLTEX_REPLAY_DIR")??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoltexStudio");}}
        static string Folder {get{return Path.Combine(Root,"Replays");}}
        internal static string PracticeAudioPath(string hash){return Path.Combine(Root,"PracticeAudio",hash+".2dx");}
        internal static string CacheSound(string file){
            using(var source=File.OpenRead(file))using(var sha=SHA256.Create()){
                string hash=BitConverter.ToString(sha.ComputeHash(source)).Replace("-","").ToLowerInvariant();
                string dest=PracticeAudioPath(hash);if(File.Exists(dest))return hash;
                Directory.CreateDirectory(Path.GetDirectoryName(dest));string temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{source.Position=0;using(var output=File.Create(temp))source.CopyTo(output);
                    try{File.Move(temp,dest);}catch(IOException){if(!File.Exists(dest))throw;}
                }finally{if(File.Exists(temp))File.Delete(temp);}
                return hash;
            }
        }
        static byte[] MachineEntropy(){
            using(var key=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography")){
                var id=key==null?null:key.GetValue("MachineGuid") as string;
                if(string.IsNullOrWhiteSpace(id))throw new IOException("无法识别本机，回放未保存。");
                return Encoding.UTF8.GetBytes("VoltexStudio/take/1/"+id);
            }
        }
        internal static string[] List(){
            return Directory.Exists(Folder)?Directory.GetFiles(Folder,"*.take").OrderByDescending(Path.GetFileName,StringComparer.Ordinal).ToArray():new string[0];
        }
        internal static string Sanitize(string text){
            return string.IsNullOrEmpty(text)?"":new string(text.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();
        }
        internal static string Save(Chart chart,string title){
            string label=new string(title.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)).Take(64).ToArray()).Trim();
            string name=DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss fff")+"  "+label+"  "+Guid.NewGuid().ToString("N").Substring(0,8);
            string path=Path.Combine(Folder,name+".take");
            Write(chart,path);TrimToLimit();return path;
        }
        internal static void TrimToLimit(){
            using(var gate=new System.Threading.Mutex(false,@"Local\VoltexStudio.ReplayRetention")){
                try{gate.WaitOne();}catch(System.Threading.AbandonedMutexException){}
                try{
                    int limit=SoftwareOptions.Load().ReplayLimit;
                    if(limit==0 || !Directory.Exists(Folder))return;
                    if((File.GetAttributes(Folder)&FileAttributes.ReparsePoint)!=0)throw new IOException("回放目录是链接，已停止清理。");
                    foreach(var old in List().Skip(limit))File.Delete(old);
                }finally{gate.ReleaseMutex();}
            }
        }
        static void Write(Chart chart,string path){
            byte[] encrypted;
            using(var stream=new MemoryStream()){
                Readers.WriteRecord(chart,stream);
                if(stream.Length>32000000)throw new IOException("本局记录超过 32 MB。");
                encrypted=ProtectedData.Protect(stream.ToArray(),MachineEntropy(),DataProtectionScope.CurrentUser);
            }
            Directory.CreateDirectory(Folder);
            string temp=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
            try{
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    output.Write(encrypted,0,encrypted.Length);output.Flush(true);
                }
                File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal static Chart Open(string path){
            if(!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Path.GetFullPath(Folder),StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetExtension(path),".take",StringComparison.OrdinalIgnoreCase))
                throw new IOException("请从「我的回放」选择记录。");
            if(new FileInfo(path).Length>33000000)throw new InvalidDataException("回放过大。");
            byte[] bytes;
            try{bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),MachineEntropy(),DataProtectionScope.CurrentUser);}
            catch(CryptographicException){throw new InvalidDataException("回放已损坏，或属于其他电脑或 Windows 账户。");}
            using(var stream=new MemoryStream(bytes))return Readers.ReadCsv(stream,DisplayName(path),true);
        }
        internal static string DisplayName(string path){
            string name=Path.GetFileNameWithoutExtension(path);
            int end=name.LastIndexOf("  ",StringComparison.Ordinal);
            return end>0?name.Substring(0,end):name;
        }
        internal static void MigrateLast(){
            string old=Path.Combine(Root,"last-take.csv");
            if(!File.Exists(old))return;
            using(var gate=new System.Threading.Mutex(false,@"Local\VoltexStudioReplayMigration")){
                bool locked;
                try{locked=gate.WaitOne(0);}catch(System.Threading.AbandonedMutexException){locked=true;}
                if(!locked)return;
                try{
                    if(!File.Exists(old))return;
                    using(var source=new FileStream(old,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                        if(source.Length>32000000)throw new InvalidDataException("旧回放过大。");
                        string hash;
                        using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(source),0,8).Replace("-","");
                        source.Position=0;
                        var chart=Readers.ReadCsv(source,"旧版上一局",true);
                        string name=File.GetLastWriteTime(old).ToString("yyyy-MM-dd HH-mm-ss")+"  旧版上一局  "+hash+".take";
                        string path=Path.Combine(Folder,name);
                        if(!File.Exists(path))Write(chart,path);
                        Open(path); // Retire the managed plaintext only after validating its encrypted replacement.
                    }
                    File.Delete(old);TrimToLimit();
                }finally{gate.ReleaseMutex();}
            }
        }
    }
}
