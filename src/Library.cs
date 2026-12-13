using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;

namespace VoltexScope {
    internal sealed class SongChart {
        public string Kind, Path, Jacket, Audio, Preview;
        public decimal Level;
        public int MaxExScore;
        public override string ToString(){return Kind+"  "+(Level>0?Level.ToString("0.#",CultureInfo.InvariantCulture):"—");}
        public bool Matches(string kind,int level){return (kind==null || Kind==kind) && (level==0 || (int)Level==level);}
    }
    internal sealed class Song {
        public int Id;
        internal int Background=-1;
        public string Title,Artist,Bpm,SearchKey;
        public readonly List<SongChart> Charts=new List<SongChart>();
        public override string ToString(){return Title;}
    }
    internal static class Library {
        static readonly string[] Codes={"1n","2a","3e","4i","5m","6u"};
        static readonly string[] Nodes={"novice","advanced","exhaust","infinite","maximum","ultimate"};
        static readonly string[] Labels={"NOV","ADV","EXH","INF","MXM","ULT"};
        static readonly string[] Specials={"INF","INF","INF","GRV","HVN","VVD","XCD","NBL"};
        static readonly string Settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoltexStudio","library.txt");
        static string AutoSettings {get{return Path.Combine(Path.GetDirectoryName(Settings),"library-auto.txt");}}
        static string ReadPath(string file){
            try{return File.Exists(file)?File.ReadAllText(file).Trim():null;}catch(IOException){}catch(UnauthorizedAccessException){}
            return null;
        }
        internal static string ConfiguredRoot(){
            return new[]{ReadPath(Settings),Environment.GetEnvironmentVariable("SDVX_CONTENTS")}.FirstOrDefault(IsRoot);
        }
        public static string DefaultRoot(){
            string root=ConfiguredRoot();
            if(root!=null)return root;
            using(var game=GameRecorder.FindGame()){if(game!=null){root=GameRecorder.GameRoot(game);if(root!=null)return root;}}
            string cached=ReadPath(AutoSettings);
            if(Installation.IsSdvx(cached))return cached;
            string binding=ReadPath(Path.Combine(LocalTakes.Root,"bindings-path.txt"));
            return Installation.Nearby(AppDomain.CurrentDomain.BaseDirectory) ??
                (File.Exists(binding)?Installation.Nearby(Path.GetDirectoryName(binding)):null);
        }
        internal static string DiscoverRoot(CancellationToken token){
            token.ThrowIfCancellationRequested();
            string dir=DefaultRoot()??Installation.SearchLocalDisks(token);
            token.ThrowIfCancellationRequested();
            if(dir!=null && !string.Equals(dir,ReadPath(AutoSettings),StringComparison.OrdinalIgnoreCase)){
                try{Directory.CreateDirectory(Path.GetDirectoryName(AutoSettings));File.WriteAllText(AutoSettings,dir);}
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return dir;
        }
        public static bool IsRoot(string dir){return !string.IsNullOrEmpty(dir) && Directory.Exists(Path.Combine(dir,"data","music"));}
        public static void Remember(string dir){Directory.CreateDirectory(Path.GetDirectoryName(Settings));File.WriteAllText(Settings,dir);}
        public static string SearchText(string s){return (s??"").Normalize(NormalizationForm.FormKC).ToUpperInvariant();}
        internal static Song[] FindSongs(IEnumerable<Song> songs,string query,string category,int grade){
            var words=SearchText(query).Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            string phrase=string.Join(" ",words);
            var matches=songs.Where(s=>s.Charts.Any(c=>c.Matches(category,grade)) && words.All(w=>s.SearchKey.Contains(w)));
            if(words.Length==0)return matches.ToArray();
            return matches.OrderBy(s=>{
                string title=SearchText(s.Title).Trim();
                if(title==phrase)return 0;
                if(title.StartsWith(phrase,StringComparison.Ordinal))return 1;
                if(title.Contains(phrase))return 2;
                return words.All(w=>title.Contains(w))?3:4;
            }).ThenBy(s=>s.Id).ToArray();
        }
        static string Value(XmlNode node,string path){var x=node==null?null:node.SelectSingleNode(path);return x==null?"":x.InnerText.Trim();}
        static int Number(string value){int n;return int.TryParse(value,out n)?n:0;}
        static void ReadDatabase(string file,Dictionary<int,XmlNode> metadata){
            if(!File.Exists(file))return;
            var doc=new XmlDocument{XmlResolver=null};
            using(var r=XmlReader.Create(file,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit}))doc.Load(r);
            foreach(XmlElement song in doc.SelectNodes("/mdb/music"))metadata[Number(song.GetAttribute("id"))]=song;
        }
        static string Asset(Dictionary<string,string> files, params string[] candidates){
            foreach(var name in candidates){string p;if(files.TryGetValue(name,out p))return p;}return null;
        }
        static string Music(Dictionary<string,string> files,params string[] stems){
            return Asset(files,stems.SelectMany(s=>new[]{s+".s3v",s+".2dx",s+".wav",s+".mp3"}).ToArray());
        }
        // Dragging a VOX out of the installed library should use the same stage as picking it
        // from the song list. Do not attach a local song to an arbitrary external file by name.
        internal static void MatchInstalledVox(string root,string path,Chart chart){
            if(string.IsNullOrEmpty(root) || !string.Equals(Path.GetExtension(path),".vox",StringComparison.OrdinalIgnoreCase))return;
            string music=Path.GetFullPath(Path.Combine(root,"data","music"))+Path.DirectorySeparatorChar;
            string full=Path.GetFullPath(path);
            if(!full.StartsWith(music,StringComparison.OrdinalIgnoreCase) || Path.GetFileNameWithoutExtension(full).Length<4)return;
            try{Identify(root,full,chart);}
            catch(IOException){}catch(UnauthorizedAccessException){}catch(XmlException){}
        }
        internal static string Identify(string root,string path,Chart chart){
            string stem=Path.GetFileNameWithoutExtension(path);
            int id,slot=Array.IndexOf(Codes,stem.Substring(stem.Length-2).ToLowerInvariant());
            if(slot<0 || !int.TryParse(stem.Split('_')[0],out id))throw new IOException("游戏谱面的曲目或难度编号无法识别。");
            chart.SongId=id;chart.Difficulty=Labels[slot];string title=stem;
            var layers=new List<string>{Path.Combine(root,"data")};string mods=Path.Combine(root,"data_mods");
            if(Directory.Exists(mods))layers.AddRange(Directory.GetDirectories(mods).Where(p=>!Path.GetFileName(p).StartsWith("_")).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase));
            foreach(var layer in layers)foreach(var name in new[]{"music_db.xml","music_db.merged.xml"}){
                string file=Path.Combine(layer,"others",name);if(!File.Exists(file))continue;
                using(var xml=XmlReader.Create(file,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit})){
                    while(xml.ReadToFollowing("music")){
                        if(Number(xml.GetAttribute("id"))!=id)continue;
                        var node=new XmlDocument{XmlResolver=null}.ReadNode(xml);
                        string t=Value(node,"info/title_name");if(t.Length>0)title=t;
                        int bg;if(int.TryParse(Value(node,"info/bg_no"),out bg) && bg>=0)chart.Background=bg;
                        int ver=Number(Value(node,"info/inf_ver"));if(slot==3 && ver>=0 && ver<Specials.Length)chart.Difficulty=Specials[ver];
                        break;
                    }
                }
            }
            return title+" · "+chart.Difficulty;
        }
        static string[] Entries(string folder,bool files,Action<string> issue){
            try{return files?Directory.GetFiles(folder):Directory.GetDirectories(folder);}
            catch(IOException){if(issue!=null)issue(folder);}catch(UnauthorizedAccessException){if(issue!=null)issue(folder);}
            return new string[0];
        }
        public static List<Song> Read(string root,CancellationToken token=default(CancellationToken),Action<string> issue=null,int? songId=null){
            if(!IsRoot(root))throw new DirectoryNotFoundException("请选择包含 data/music 的游戏 contents 目录。");
            var layers=new List<string>{Path.Combine(root,"data")};
            string mods=Path.Combine(root,"data_mods");
            if(Directory.Exists(mods))layers.AddRange(Entries(mods,false,issue).Where(p=>!Path.GetFileName(p).StartsWith("_") &&
                !Path.GetFileName(p).Equals(PracticeSlot.Layer,StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase));
            var metadata=new Dictionary<int,XmlNode>();
            var folders=new Dictionary<int,List<string>>();
            foreach(var layer in layers){
                token.ThrowIfCancellationRequested();
                foreach(var name in new[]{"music_db.xml","music_db.merged.xml"}){
                    string file=Path.Combine(layer,"others",name);
                    try{ReadDatabase(file,metadata);}
                    catch(XmlException){if(issue!=null)issue(file);}catch(IOException){if(issue!=null)issue(file);}
                    catch(UnauthorizedAccessException){if(issue!=null)issue(file);}
                }
                var music=Path.Combine(layer,"music");if(!Directory.Exists(music))continue;
                foreach(string path in Entries(music,false,issue)){
                    int id;if(!int.TryParse(Path.GetFileName(path).Split('_')[0],out id))continue;
                    if(songId.HasValue && id!=songId.Value)continue;
                    List<string> group;if(!folders.TryGetValue(id,out group))folders[id]=group=new List<string>();
                    group.Add(path);
                }
            }
            bool tenths=metadata.Values.Any(n=>Number(Value(n,"difficulty/exhaust/difnum"))>20);
            var songs=new List<Song>();
            foreach(var group in folders.OrderBy(p=>p.Key)){
                token.ThrowIfCancellationRequested();
                var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach(var folder in group.Value)foreach(var f in Entries(folder,true,issue))files[Path.GetFileName(f)]=f;
                XmlNode meta;metadata.TryGetValue(group.Key,out meta);
                string stem=Path.GetFileName(group.Value.Last()),idText=stem.Split('_')[0];
                var song=new Song{Id=group.Key,Title=Value(meta,"info/title_name"),Artist=Value(meta,"info/artist_name")};
                int bg;
                if(int.TryParse(Value(meta,"info/bg_no"),out bg) && bg>=0)song.Background=bg;
                if(song.Title.Length==0)song.Title=stem;
                int min=Number(Value(meta,"info/bpm_min")),max=Number(Value(meta,"info/bpm_max"));
                if(max>0)song.Bpm=(min>0 && min!=max?(min/100m).ToString("0.##")+"–":"")+(max/100m).ToString("0.##");
                song.SearchKey=SearchText(string.Join(" ",song.Title,song.Artist,stem,Value(meta,"info/title_yomigana"),Value(meta,"info/artist_yomigana")));
                for(int i=0;i<Codes.Length;i++){
                    var suffix="_"+Codes[i]+".vox";
                    string vox=Asset(files,stem+suffix)??files.Values.FirstOrDefault(f=>f.EndsWith(suffix,StringComparison.OrdinalIgnoreCase));
                    if(vox==null)continue;
                    string chartStem=Path.GetFileNameWithoutExtension(vox),baseStem=chartStem.Substring(0,chartStem.Length-3);
                    int ver=Number(Value(meta,"info/inf_ver"));
                    string jk="jk_"+idText+"_";
                    string jacket=Asset(files,jk+(i+1)+".png",jk+(i+1)+"_b.png",jk+(i+1)+"_s.png",
                        jk+"1.png",jk+"1_b.png",jk+"1_s.png")??files.Values.FirstOrDefault(f=>Path.GetExtension(f).Equals(".png",StringComparison.OrdinalIgnoreCase));
                    song.Charts.Add(new SongChart{Kind=i==3 && ver>=0 && ver<Specials.Length?Specials[ver]:Labels[i],
                        Level=Number(Value(meta,"difficulty/"+Nodes[i]+"/difnum"))/(tenths?10m:1m),
                        MaxExScore=Number(Value(meta,"difficulty/"+Nodes[i]+"/max_exscore")),
                        Path=vox,Jacket=jacket,Audio=Music(files,chartStem,baseStem),
                        Preview=Music(files,baseStem+"_pre_"+Codes[i],chartStem+"_pre",baseStem+"_pre")});
                }
                if(song.Charts.Count>0)songs.Add(song);
            }
            return songs;
        }
    }
}
