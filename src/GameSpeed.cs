using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Web.Script.Serialization;

namespace VoltexScope {
    internal static class GameSpeed {
        static string LastFile {get{return Path.Combine(LocalTakes.Root,"last-game-speed.txt");}}
        internal static double? Last(string root){
            try{
                if(!File.Exists(LastFile))return null;
                var lines=File.ReadAllLines(LastFile);double n;
                if(lines.Length==2 && string.Equals(lines[0],root,StringComparison.OrdinalIgnoreCase) &&
                    double.TryParse(lines[1],NumberStyles.Number,CultureInfo.InvariantCulture,out n) && n>=1 && n<=10)return n;
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return null;
        }
        internal static void Remember(string root,double lane){
            string temp=LastFile+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                Directory.CreateDirectory(LocalTakes.Root);File.WriteAllLines(temp,new[]{root,lane.ToString("0.00",CultureInfo.InvariantCulture)});
                if(File.Exists(LastFile))File.Replace(temp,LastFile,null);else File.Move(temp,LastFile);
            }catch(IOException){}catch(UnauthorizedAccessException){}finally{try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        internal static double? Probe(Process game,string path){
            try{
                var chart=Readers.Load(path);
                // A displayed value inside a chart slowdown is not the player's base setting.
                // Refresh the base on unambiguous charts. Other charts use the last confirmed base.
                if(chart.Tempo.Points.Any(p=>Math.Abs(p.Bpm-chart.ReferenceBpm)>.001) ||
                    chart.Scroll!=null && chart.Scroll.Points.Any(p=>Math.Abs(p.Bpm-chart.ReferenceBpm)>.001))return null;
                for(int attempt=0;attempt<2;attempt++){
                    if(attempt>0)Thread.Sleep(2500);
                    double? first=LaneSpeedHud.Sample(game);
                    if(first.HasValue){Thread.Sleep(400);if(first==LaneSpeedHud.Sample(game))return first;}
                }
            }catch(Exception){/* Capture or Windows OCR can be unavailable on this installation. */}
            return null;
        }
        // Asphyxia's SDVX profile stores lanespeed as an unsigned integer.
        // Only accept an unambiguous local profile and a value in cabinet units.
        internal static double? Read(string contents){
            if(string.IsNullOrEmpty(contents))return null;
            var parent=Directory.GetParent(contents);
            if(parent==null)return null;
            string path=Path.Combine(parent.FullName,"asphyxia","savedata","sdvx@asphyxia.db");
            try{
                var file=new FileInfo(path);
                if(!file.Exists || file.Length>32*1024*1024)return null;
                using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(fs)){
                    var profiles=new Dictionary<string,int>();
                    var json=new JavaScriptSerializer();
                    string line;
                    while((line=reader.ReadLine())!=null){
                        if(line.IndexOf("\"profile\"",StringComparison.Ordinal)<0 && line.IndexOf("\"$$deleted\"",StringComparison.Ordinal)<0)continue;
                        var row=json.Deserialize<Dictionary<string,object>>(line);
                        object id,kind,value,ver,deleted;
                        if(row==null || !row.TryGetValue("_id",out id) || !(id is string))continue;
                        if(row.TryGetValue("$$deleted",out deleted) && Equals(deleted,true)){profiles.Remove((string)id);continue;}
                        if(!row.TryGetValue("collection",out kind) || !Equals(kind,"profile") || !row.TryGetValue("version",out ver) ||
                            !Equals(ver,6) && !Equals(ver,7))continue;
                        int n;
                        profiles[(string)id]=row.TryGetValue("laneSpeed",out value) &&
                            int.TryParse(Convert.ToString(value,CultureInfo.InvariantCulture),out n)?n:0;
                    }
                    if(profiles.Count==1){int n=profiles.Values.First();if(n>=100 && n<=1000)return n/100.0;}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
            return null;
        }
    }
}
