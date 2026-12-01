using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VoltexScope {
    internal sealed class PracticeChart {
        // VOX control names and positions are ASCII. Round-trip all other bytes unchanged.
        static readonly Encoding Bytes=Encoding.GetEncoding(28591);
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        sealed class Row {
            public int Bar,Beat,Sub;public string[] Values;
            public string At(string pos){return pos+"\t"+string.Join("\t",Values);}
        }
        readonly Dictionary<string,List<string>> sections=new Dictionary<string,List<string>>();
        readonly List<string> order=new List<string>();
        readonly double[] starts,beatTicks;
        readonly int first,last,resolution;
        readonly bool normalizedLaser;
        readonly double a,b;
        public readonly double Lead;
        static Row Parse(string line){
            var data=line.Split(new[]{"//"},2,StringSplitOptions.None)[0].Trim().Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            if(data.Length==0)return null;
            var v=data[0].Split(',');int m,k,s;
            if(v.Length!=3 || !int.TryParse(v[0],out m) || !int.TryParse(v[1],out k) || !int.TryParse(v[2],out s))return null;
            return new Row{Bar=m,Beat=k,Sub=s,Values=data.Skip(1).ToArray()};
        }
        public PracticeChart(string path,Chart chart,int first,int last){
            if(first<1 || last<first || last>=chart.Measures.Length)throw new ArgumentOutOfRangeException("练习范围");
            this.first=first;this.last=last;
            string key=null;
            foreach(string line in File.ReadLines(path,Bytes)){
                string tag=line.Trim();
                if(tag=="#END"){key=null;continue;}
                if(tag.StartsWith("#")){
                    key=tag;if(sections.ContainsKey(key))throw new InvalidDataException("当前 VOX 分段格式不支持截取："+key);
                    order.Add(key);sections[key]=new List<string>();continue;
                }
                if(key!=null)sections[key].Add(line);
            }
            if(!sections.ContainsKey("#BEAT INFO") || !sections.ContainsKey("#BPM INFO"))throw new InvalidDataException("这份旧版 VOX 缺少可截取的节拍或 BPM 表。");
            normalizedLaser=sections.ContainsKey("#FORMAT VERSION") && int.Parse(sections["#FORMAT VERSION"].First(s=>s.Trim().Length>0),Inv)>=12;
            resolution=sections.ContainsKey("#BEAT RESOLUTION")?int.Parse(sections["#BEAT RESOLUTION"].First(s=>s.Trim().Length>0),Inv):48;
            int lastRow=sections.Values.SelectMany(lines=>lines).Select(Parse).Where(row=>row!=null).Select(row=>row.Bar).DefaultIfEmpty(last).Max();
            if(lastRow>10000)throw new InvalidDataException("小节编号超出范围。");
            starts=new double[Math.Max(chart.Measures.Length+1,lastRow+2)];beatTicks=new double[starts.Length];
            var meters=sections["#BEAT INFO"].Select(Parse).Where(r=>r!=null).ToLookup(r=>r.Bar);
            int top=4,bottom=4;
            for(int i=1;i<starts.Length-1;i++){
                foreach(var meter in meters[i]){top=int.Parse(meter.Values[0],Inv);bottom=int.Parse(meter.Values[1],Inv);}
                beatTicks[i]=4.0*resolution/bottom;starts[i+1]=starts[i]+top*beatTicks[i];
            }
            a=starts[first];b=starts[last+1];
            Lead=(starts[first+1]-a)/resolution*60/chart.Tempo.BpmAt(chart.Measures[first-1]);
        }
        double Tick(Row r){return starts[r.Bar]+(r.Beat-1)*beatTicks[r.Bar]+r.Sub;}
        string Position(Row r){return (r.Bar-first+2).ToString("000") + ","+r.Beat.ToString("00")+","+r.Sub.ToString("00");}
        string End {get{return (last-first+3).ToString("000")+",01,00";}}
        const string Start="002,01,00",Intro="001,01,00";
        void Laser(List<string> output,List<Row> group){
            if(group.Count==0)return;
            var clipped=new List<KeyValuePair<string,string[]>>();
            for(int j=0;j<group.Count;j++){
                Row r=group[j];double t=Tick(r);
                if(j>0){
                    Row prev=group[j-1];double p=Tick(prev);
                    foreach(double edge in new[]{a,b}){
                        if(p>=edge || t<=edge)continue;
                        var fields=(string[])prev.Values.Clone();
                        double x=double.Parse(prev.Values[0],Inv),v=double.Parse(r.Values[0],Inv);
                        double interp=x+(v-x)*(edge-p)/(t-p);
                        string format=(normalizedLaser || prev.Values[0].Contains(".") || r.Values[0].Contains("."))?"0.000000":"0";
                        fields[0]=interp.ToString(format,Inv);
                        clipped.Add(new KeyValuePair<string,string[]>(edge==a?Start:End,fields));
                    }
                }
                if(t>=a && t<=b)clipped.Add(new KeyValuePair<string,string[]>(Position(r),(string[])r.Values.Clone()));
            }
            if(clipped.Count<2 || clipped[0].Key==End)return;
            clipped[0].Value[1]="1";clipped[clipped.Count-1].Value[1]="2";
            foreach(var pair in clipped)output.Add(pair.Key+"\t"+string.Join("\t",pair.Value));
        }
        public void Write(string path){
            var output=new List<string>();
            foreach(string key in order){
                output.Add(key);var rows=sections[key].Select(Parse).Where(r=>r!=null).ToList();
                if(key=="#END POSITION")output.Add(End);
                else if(key=="#BEAT INFO" || key=="#BPM INFO" || key=="#TILT MODE INFO"){
                    var initial=rows.LastOrDefault(r=>r.Bar<=first && Tick(r)<=a);
                    if(initial!=null)output.Add(initial.At(Intro));
                    foreach(var r in rows.Where(r=>r.Bar<=last && Tick(r)>a))output.Add(r.At(Position(r)));
                }else if(key=="#TRACK1" || key=="#TRACK8" || key=="#TRACK ORIGINAL L" || key=="#TRACK ORIGINAL R"){
                    var group=new List<Row>();
                    foreach(var r in rows){
                        if(r.Values[1]=="1"){Laser(output,group);group.Clear();}
                        group.Add(r);if(r.Values[1]=="2"){Laser(output,group);group.Clear();}
                    }
                    Laser(output,group);
                }else if(Regex.IsMatch(key,@"^#TRACK[2-7]$")){
                    foreach(var r in rows){
                        double t=Tick(r),duration=double.Parse(r.Values[0],Inv);
                        if(t>=b || t<a && t+duration<=a)continue;
                        r.Values[0]=Math.Max(0,Math.Min(b,t+duration)-Math.Max(a,t)).ToString("0",Inv);
                        output.Add(r.At(t<a?Start:Position(r)));
                    }
                }else if(key.StartsWith("#TRACK") || key=="#SPCONTROLER" || key=="#LYRIC INFO"){
                    if(key=="#SPCONTROLER")foreach(var r in rows.Where(r=>r.Bar==1 && r.Beat==1 && r.Sub==0))output.Add(r.At(Intro));
                    foreach(var r in rows.Where(r=>r.Bar>=first && r.Bar<=last))output.Add(r.At(Position(r)));
                }else if(rows.Count>0){
                    throw new InvalidDataException("此版本含尚未支持的时间段："+key);
                }else output.AddRange(sections[key]);
                output.Add("#END");output.Add("");
            }
            File.WriteAllLines(path,output,Bytes);
        }
    }
}
