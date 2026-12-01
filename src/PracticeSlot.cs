using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;

namespace VoltexScope {
    internal static class PracticeSlot {
        internal const string Layer="VoltexStudioPractice",Title="!! WORKBENCH PRACTICE";
        internal const string SelectHint="选曲页按 FX-L → LEVEL 1，选择 "+Title+"（A/B 封面），用手台按 START 确认。";
        const string Marker=".voltex-practice-v1";
        internal static bool? InMergedIndex(string root){
            string mods=Path.Combine(root,"data_mods");
            try{
                string id=File.ReadAllText(Path.Combine(mods,Layer,Marker)).Trim();
                using(var file=new FileStream(Path.Combine(mods,"_cache","others","music_db.xml"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=XmlReader.Create(file,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit})){
                    while(reader.ReadToFollowing("music")){
                        if(reader.GetAttribute("id")!=id)continue;
                        using(var sub=reader.ReadSubtree())
                            return sub.ReadToFollowing("ascii") && sub.ReadElementContentAsString()=="studio_practice";
                    }
                    return false;
                }
            }catch(IOException){}catch(XmlException){}catch(UnauthorizedAccessException){}
            return null;
        }
        static void CheckOwned(string folder,int id){
            string stem=id+"_studio_practice";
            var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Marker,"section.txt",@"others\music_db.merged.xml"};
            string prefix=@"music\"+stem+"\\";
            foreach(string ext in new[]{"_1n.vox","_2a.vox","_3e.vox",".2dx","_pre.2dx"})files.Add(prefix+stem+ext);
            foreach(int d in new[]{1,2,3})foreach(string size in new[]{"","_b","_s"})files.Add(prefix+"jk_"+id+"_"+d+size+".png");
            foreach(string relative in new[]{"","others","music",Path.Combine("music",stem)}){
                string dir=Path.Combine(folder,relative);
                if(!Directory.Exists(dir) || (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("练习目录结构异常。");
                foreach(string file in Directory.GetFiles(dir))
                    if(!files.Contains(Path.Combine(relative,Path.GetFileName(file))) || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)
                        throw new IOException("练习目录包含其他文件，已保留原样。");
                foreach(string sub in Directory.GetDirectories(dir)){
                    string name=Path.GetFileName(sub);
                    if(!(relative=="" && (name=="music" || name=="others") || relative=="music" && name==stem))
                        throw new IOException("练习目录包含其他目录，已保留原样。");
                }
            }
        }
        static IEnumerable<string> Databases(string root){
            yield return Path.Combine(root,"data","others","music_db.xml");
            string mods=Path.Combine(root,"data_mods");
            if(Directory.Exists(mods))foreach(string dir in Directory.GetDirectories(mods).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase)){
                var name=Path.GetFileName(dir);if(name.StartsWith("_") || name.Equals(Layer,StringComparison.OrdinalIgnoreCase))continue;
                yield return Path.Combine(dir,"others","music_db.xml");yield return Path.Combine(dir,"others","music_db.merged.xml");
            }
        }
        static int Metadata(string root,string live,Song song,out XmlElement template){
            template=null;var ids=new HashSet<int>();
            foreach(var file in Databases(root).Where(File.Exists))
            using(var reader=XmlReader.Create(file,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit})){
                while(reader.ReadToFollowing("music")){
                    int id;if(!int.TryParse(reader.GetAttribute("id"),out id))continue;
                    ids.Add(id);
                    if(id==song.Id){using(var sub=reader.ReadSubtree()){var doc=new XmlDocument{XmlResolver=null};doc.Load(sub);template=doc.DocumentElement;}}
                }
            }
            if(template==null)throw new IOException("已安装的曲库缺少这首歌的元数据。");
            int ceiling=ids.Where(n=>n>=1000 && n<=9999).DefaultIfEmpty(0).Max();
            var folders=new List<string>{Path.Combine(root,"data","music")};
            string mods=Path.Combine(root,"data_mods");
            if(Directory.Exists(mods))folders.AddRange(Directory.GetDirectories(mods)
                .Where(dir=>!Path.GetFileName(dir).StartsWith("_") && !Path.GetFileName(dir).Equals(Layer,StringComparison.OrdinalIgnoreCase))
                .Select(dir=>Path.Combine(dir,"music")));
            foreach(string folder in folders.Where(Directory.Exists))foreach(string dir in Directory.GetDirectories(folder)){
                int id;if(int.TryParse(Path.GetFileName(dir).Split('_')[0],out id))ids.Add(id);
            }
            if(Directory.Exists(live)){
                string marker=Path.Combine(live,Marker);int saved;
                if(!File.Exists(marker) || !int.TryParse(File.ReadAllText(marker),out saved) || saved<1000 || saved>=ceiling)
                    throw new IOException("练习目录已被其他内容占用。");
                if(ids.Contains(saved))throw new IOException("练习编号已被新版曲库占用，请先移走旧练习目录。");
                CheckOwned(live,saved);
                return saved;
            }
            for(int id=ceiling-1;id>=1000;id--)if(!ids.Contains(id))return id;
            throw new IOException("已安装曲库的编号范围内没有空闲练习位置。");
        }
        static void Jacket(string folder,int id){
            foreach(var variant in new[]{"","_b","_s"}){
                int size=variant=="_s"?128:variant=="_b"?768:512;
                using(var image=new Bitmap(size,size))using(var g=Graphics.FromImage(image))
                using(var title=new Font("Arial",size*.17f,FontStyle.Bold,GraphicsUnit.Pixel))
                using(var sub=new Font("Arial",size*.065f,FontStyle.Bold,GraphicsUnit.Pixel)){
                    g.Clear(Color.FromArgb(20,24,36));g.FillRectangle(Brushes.DeepSkyBlue,0,0,size/2,size/30);
                    g.FillRectangle(Brushes.DeepPink,size/2,0,size/2,size/30);
                    g.DrawString("A / B",title,Brushes.White,size*.08f,size*.30f);
                    g.DrawString("PRACTICE",sub,Brushes.Orange,size*.09f,size*.58f);
                    string src=Path.Combine(folder,"jk_"+id+"_1"+variant+".png");image.Save(src,ImageFormat.Png);
                    foreach(int d in new[]{2,3})File.Copy(src,Path.Combine(folder,"jk_"+id+"_"+d+variant+".png"));
                }
            }
        }
        static void Database(string folder,int id,XmlElement template){
            var xml=new XmlDocument{XmlResolver=null};
            var db=xml.CreateElement("mdb");xml.AppendChild(db);
            var entry=(XmlElement)xml.ImportNode(template,true);db.AppendChild(entry);entry.SetAttribute("id",id.ToString(CultureInfo.InvariantCulture));
            Action<XmlNode,string,string> set=(node,path,text)=>{var field=node.SelectSingleNode(path);if(field!=null)field.InnerText=text;};
            set(entry,"info/ascii","studio_practice");set(entry,"info/title_name",Title);set(entry,"info/title_yomigana","ワークベンチ");
            set(entry,"info/artist_name","Voltex Studio");set(entry,"info/artist_yomigana","ワークベンチ");set(entry,"info/is_fixed","1");set(entry,"info/inf_ver","0");
            foreach(XmlElement d in entry.SelectNodes("difficulty/*")){
                bool present=d.Name=="novice" || d.Name=="advanced" || d.Name=="exhaust";
                set(d,"difnum",present?"10":"0");set(d,"limited",present?"3":"1");set(d,"price","-1");
            }
            using(var w=XmlWriter.Create(Path.Combine(folder,"music_db.merged.xml"),new XmlWriterSettings{Encoding=Encoding.GetEncoding(932),Indent=true}))xml.Save(w);
        }
        static void RemoveOwned(string dir,string root){
            if(!Directory.Exists(dir))return;
            if(!string.Equals(Path.GetDirectoryName(Path.GetFullPath(dir)),Path.GetFullPath(root),StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(dir).StartsWith(".voltex-practice-",StringComparison.Ordinal) || !File.Exists(Path.Combine(dir,Marker)))return;
            DeleteTree(dir);
        }
        static void DeleteTree(string dir){
            if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("练习目录含有链接，已保留。");
            foreach(string child in Directory.GetDirectories(dir))DeleteTree(child);
            foreach(string file in Directory.GetFiles(dir))File.Delete(file);
            Directory.Delete(dir);
        }
        internal static bool Apply(string root,Song song,SongChart selection,Chart chart,int first,int last,Action<string> progress=null){
            if(!Library.IsRoot(root) || !File.Exists(Path.Combine(root,"modules","ifs_hook.dll")))
                throw new IOException("此安装未检测到支持 data_mods 的 LayeredFS。");
            using(var gate=new Mutex(false,@"Local\VoltexStudio.PracticePublish")){
                bool owner;try{owner=gate.WaitOne(0);}catch(AbandonedMutexException){owner=true;}
                if(!owner)throw new IOException("当前练习仍在游玩或写入中，请回到选曲页后重试。");
                try{return Publish(root,song,selection,chart,first,last,progress);}finally{gate.ReleaseMutex();}
            }
        }
        static bool Publish(string root,Song song,SongChart selection,Chart chart,int first,int last,Action<string> progress){
            string mods=Path.Combine(root,"data_mods"),live=Path.Combine(mods,Layer);
            string old=Path.Combine(root,".voltex-practice-previous");
            if(Directory.Exists(old)){
                int previous;
                if(!int.TryParse(File.ReadAllText(Path.Combine(old,Marker)),out previous))throw new IOException("发现未知的练习备份目录。");
                CheckOwned(old,previous);
                if(!Directory.Exists(live))Directory.Move(old,live);else RemoveOwned(old,root);
            }
            XmlElement template;int id=Metadata(root,live,song,out template);
            var slice=new PracticeChart(selection.Path,chart,first,last);
            string token=Guid.NewGuid().ToString("N"),staging=Path.Combine(root,".voltex-practice-"+token),scratch=staging+"-sound";
            bool initial=!Directory.Exists(live);
            Directory.CreateDirectory(staging);File.WriteAllText(Path.Combine(staging,Marker),id.ToString());
            try{
                Directory.CreateDirectory(scratch);File.WriteAllText(Path.Combine(scratch,Marker),id.ToString());
                string stem=id+"_studio_practice",folder=Path.Combine(staging,"music",stem),meta=Path.Combine(staging,"others");
                Directory.CreateDirectory(folder);Directory.CreateDirectory(meta);
                string vox=Path.Combine(folder,stem+"_1n.vox");slice.Write(vox);
                Readers.Load(vox);
                foreach(string suffix in new[]{"2a","3e"})File.Copy(vox,Path.Combine(folder,stem+"_"+suffix+".vox"));
                string audio=Path.Combine(folder,stem+".2dx");
                if(progress!=null)progress("正在转换片段音频…");
                PracticeAudio.Write(selection.Audio,audio,chart.Measures[first-1],chart.Measures[last]-chart.Measures[first-1],slice.Lead,scratch);
                if(progress!=null)progress("正在写入游戏曲库…");
                File.Copy(audio,Path.Combine(folder,stem+"_pre.2dx"));Jacket(folder,id);Database(meta,id,template);
                File.WriteAllText(Path.Combine(staging,"section.txt"),song.Title+" · "+selection+" · "+first+"–"+last);
                Directory.CreateDirectory(mods);
                if(!initial)Directory.Move(live,old);
                try{Directory.Move(staging,live);}catch{if(!initial)Directory.Move(old,live);throw;}
                RemoveOwned(old,root);return initial;
            }finally{RemoveOwned(staging,root);RemoveOwned(scratch,root);}
        }
    }
}
