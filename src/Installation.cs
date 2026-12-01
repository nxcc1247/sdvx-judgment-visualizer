using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;

namespace VoltexScope {
    internal static class Installation {
        static readonly HashSet<string> skip=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
            "$Recycle.Bin","System Volume Information","WindowsApps","WinSxS",".git","node_modules","INetCache"};
        static readonly string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        static bool Unreadable(Exception e){return e is IOException || e is UnauthorizedAccessException || e is SecurityException;}
        internal static bool IsSdvx(string dir){
            if(!Library.IsRoot(dir))return false;
            if(!File.Exists(Path.Combine(dir,"modules","soundvoltex.dll")) && !File.Exists(Path.Combine(dir,"soundvoltex.dll")) &&
                !File.Exists(Path.Combine(dir,"data","others","music_db.xml")))return false;
            try{
                foreach(var song in Directory.EnumerateDirectories(Path.Combine(dir,"data","music")))
                    try{if(Directory.EnumerateFiles(song,"*.vox").Any())return true;}catch(Exception e){if(!Unreadable(e))throw;}
            }catch(Exception e){if(!Unreadable(e))throw;}
            return false;
        }
        internal static string Nearby(string path){
            if(string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))return null;
            var dir=new DirectoryInfo(path);
            for(int depth=0;dir!=null && depth<4;depth++,dir=dir.Parent){
                if(IsSdvx(dir.FullName))return dir.FullName;
                string contents=Path.Combine(dir.FullName,"contents");
                if(IsSdvx(contents))return contents;
            }
            return null;
        }
        static int Priority(string name){
            string key=name.ToUpperInvariant();
            return key=="CONTENTS" || key.Contains("SDVX") || key.Contains("KFC") || key.Contains("VOLTEX") || key.Contains("GAME") || key.Contains("BEMANI")?0:1;
        }
        internal static string SearchDisk(IEnumerable<string> roots,CancellationToken token){
            var todo=new Queue<string>(roots);
            while(todo.Count>0){
                token.ThrowIfCancellationRequested();string dir=todo.Dequeue();
                if(IsSdvx(dir))return dir;
                try{
                    foreach(var child in new DirectoryInfo(dir).GetDirectories().OrderBy(d=>Priority(d.Name)).ThenBy(d=>d.Name,StringComparer.OrdinalIgnoreCase)){
                        if(skip.Contains(child.Name) || string.Equals(child.FullName,windows,StringComparison.OrdinalIgnoreCase) ||
                           (child.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)continue;
                        todo.Enqueue(child.FullName);
                    }
                }catch(Exception e){if(!Unreadable(e))throw;}
            }
            return null;
        }
        internal static string SearchLocalDisks(CancellationToken token){
            var system=Path.GetPathRoot(windows);
            var roots=DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed || d.DriveType==DriveType.Removable)
                .Where(d=>d.IsReady).Select(d=>d.RootDirectory.FullName).OrderBy(p=>string.Equals(p,system,StringComparison.OrdinalIgnoreCase));
            return SearchDisk(roots,token);
        }
    }
}
