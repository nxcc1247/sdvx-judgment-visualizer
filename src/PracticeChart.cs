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
            public int Bar,Beat,Sub;public string[] Values;public string Tail;
            public string At(string pos){return pos+"\t"+string.Join("\t",Values);}
        }
        sealed class Section {
            public string Header,Key;public readonly List<string> Lines=new List<string>();
            public Row[] Rows;
        }
        readonly List<Section> sections=new List<Section>();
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
            if(m<1 || m>10000 || k<1 || s<0)throw new InvalidDataException("无效的 VOX 时间坐标："+data[0]);
            return new Row{Bar=m,Beat=k,Sub=s,Values=data.Skip(1).ToArray(),Tail=line.TrimStart().Substring(data[0].Length)};
        }
        public PracticeChart(string path,Chart chart,int first,int last){
            if(first<1 || last<first || last>=chart.Measures.Length)throw new ArgumentOutOfRangeException("练习范围");
            this.first=first;this.last=last;
            Section current=null;
            foreach(string line in File.ReadLines(path,Bytes)){
                string tag=line.Trim();
                if(tag.Equals("#END",StringComparison.OrdinalIgnoreCase)){current=null;continue;}
                bool trackMarker=current!=null && current.Key.StartsWith("#TRACK") && (tag=="#LINE" || tag=="#ITEM" || tag=="#SONG");
                if(!trackMarker && tag.Length>1 && tag[0]=='#' && char.IsLetter(tag[1])){
                    current=new Section{Header=tag,Key=tag.ToUpperInvariant()};sections.Add(current);continue;
                }
                if(current!=null)current.Lines.Add(line);
            }
            var byName=sections.ToLookup(s=>s.Key);
            if(!byName.Contains("#BEAT INFO") || !(byName.Contains("#BPM INFO") || byName.Contains("#BPM")))throw new InvalidDataException("谱面缺少节拍或 BPM 表。");
            Func<string,int,int> number=(name,fallback)=>byName.Contains(name)?int.Parse(byName[name].First().Lines.First(s=>s.Trim().Length>0),Inv):fallback;
            normalizedLaser=number("#FORMAT VERSION",0)>=12;resolution=number("#BEAT RESOLUTION",48);
            foreach(var section in sections)section.Rows=section.Lines.Select(Parse).ToArray();
            int lastRow=sections.SelectMany(section=>section.Rows).Where(row=>row!=null).Select(row=>row.Bar).DefaultIfEmpty(last).Max();
            starts=new double[Math.Max(chart.Measures.Length+1,lastRow+2)];beatTicks=new double[starts.Length];
            var meters=byName["#BEAT INFO"].SelectMany(s=>s.Rows).Where(r=>r!=null).ToLookup(r=>r.Bar);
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
        // EXMC_LABEL sets a persistent value independently for each label ID.
        // One-shot effects, such as sound cues, must not be replayed from before A.
        static string StateChannel(Row r){
            var v=r.Values;
            if(v.Length>=6 && v[0]=="SpecialN" && v[3]=="EXMC_LABEL")return "label "+v[4];
            // Each Live2D slot keeps its visibility and its last motion independently. Some charts
            // start the motion while the layer is still hidden and enable it several bars later.
            if(v.Length>=6 && v[0]=="SpecialN" && v[3]=="LIVE2D"){
                bool visibility=v[4]=="LIVE2D_ON" || v[4]=="LIVE2D_OFF" || v[4]=="i0" || v[4]=="i1";
                return "LIVE2D "+v[5].TrimStart('i')+(visibility?" visible":" motion");
            }
            if(v.Length>=4 && v[0]=="SpecialN" && (v[3]=="FRAME" || v[3]=="LANECOL" || v[3]=="LANECLEARCOL"))return v[3];
            if(v.Length>=3 && (v[0]=="ManualSpeed" || v[0]=="BAROFF") && v[2]=="0")return v[0];
            return null;
        }
        void WriteEvents(Section section,List<string> output){
            bool control=section.Key.EndsWith("SPCONTROLER",StringComparison.Ordinal);
            if(control){
                var before=section.Rows.Where(r=>r!=null && Tick(r)<a).OrderBy(Tick).ToList();
                var lastByChannel=new HashSet<Row>(before.Where(r=>StateChannel(r)!=null).GroupBy(StateChannel).Select(g=>g.Last()));
                var state=before.Where(lastByChannel.Contains);
                foreach(var r in before.Where(r=>Tick(r)==0 && StateChannel(r)==null &&
                    !(r.Values.Length>3 && r.Values[0]=="SpecialN" && (r.Values[3]=="SE" || r.Values[3]=="SE2"))).Concat(state).OrderBy(Tick))
                    output.Add(Intro+r.Tail);
            }
            for(int i=0;i<section.Rows.Length;i++){
                var r=section.Rows[i];
                if(r==null)output.Add(section.Lines[i]);
                else if(Tick(r)>=a && Tick(r)<b)output.Add(Position(r)+r.Tail);
            }
        }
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
            foreach(var section in sections){
                string key=section.Key;
                if(key.StartsWith("#TRACK") && key.EndsWith(" START"))key=key.Substring(0,key.Length-6);
                output.Add(section.Header);var rows=section.Rows.Where(r=>r!=null);
                if(key=="#END POSITION" || key=="#END POSISION")output.Add(End);
                else if(key=="#BEAT INFO" || key=="#BPM INFO" || key=="#TILT MODE INFO"){
                    var initial=rows.LastOrDefault(r=>r.Bar<=first && Tick(r)<=a);
                    if(initial!=null)output.Add(initial.At(Intro));
                    foreach(var r in rows.Where(r=>r.Bar<=last && Tick(r)>a))output.Add(r.At(Position(r)));
                }else if(key=="#TRACK1" || key=="#TRACK8" || key=="#TRACK ORIGINAL L" || key=="#TRACK ORIGINAL R"){
                    var group=new List<Row>();
                    for(int i=0;i<section.Rows.Length;i++){
                        var r=section.Rows[i];
                        if(r==null){if(section.Lines[i].StartsWith("#")){Laser(output,group);group.Clear();output.Add(section.Lines[i]);}continue;}
                        if(r.Values[1]=="1"){Laser(output,group);group.Clear();}
                        group.Add(r);if(r.Values[1]=="2"){Laser(output,group);group.Clear();}
                    }
                    Laser(output,group);
                }else if(Regex.IsMatch(key,@"^#TRACK[2-7]$")){
                    for(int i=0;i<section.Rows.Length;i++){
                        var r=section.Rows[i];if(r==null){output.Add(section.Lines[i]);continue;}
                        double t=Tick(r),duration=double.Parse(r.Values[0],Inv);
                        if(t>=b || t<a && t+duration<=a)continue;
                        var values=(string[])r.Values.Clone();
                        values[0]=Math.Max(0,Math.Min(b,t+duration)-Math.Max(a,t)).ToString("0",Inv);
                        output.Add((t<a?Start:Position(r))+"\t"+string.Join("\t",values));
                    }
                }else WriteEvents(section,output);
                output.Add("#END");output.Add("");
            }
            File.WriteAllLines(path,output,Bytes);
        }
    }
}
