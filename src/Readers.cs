using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Linq;
using Microsoft.VisualBasic.FileIO;

namespace VoltexScope {
    internal static class Readers {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static double Number(string s) {
            double v;
            if (!double.TryParse(s,NumberStyles.Float,Inv,out v) || double.IsNaN(v) || double.IsInfinity(v))
                throw new FormatException("无效数值 " + s);
            return v;
        }
        static int Int(string s) { return int.Parse(s,NumberStyles.Integer,Inv); }
        public static Chart Load(string path) {
            if (new FileInfo(path).Length > 32000000) throw new FormatException("原型支持 32 MB 以内的单曲文件。");
            var ext=Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".csv") using(var stream=File.OpenRead(path))return ReadCsv(stream,Path.GetFileNameWithoutExtension(path),false);
            if (ext == ".vox")using(var file=File.OpenRead(path))using(var sha=SHA256.Create())
            using(var hashed=new CryptoStream(file,sha,CryptoStreamMode.Read))using(var reader=new StreamReader(hashed)){
                var chart=ReadVox(path,reader);
                chart.VoxHash=BitConverter.ToString(sha.Hash).Replace("-","");
                return chart;
            }
            throw new FormatException("请选择 .vox 谱面或逐音符 .csv。");
        }
        internal static Chart ReadCsv(Stream stream,string title,bool privateRecord) {
            var notes = new List<Note>();
            var knobs = new List<KnobSample>();
            var measures=new List<double>();
            var raw=new List<KeyPoint>();var tempos=new List<TempoPoint>();var scroll=new List<TempoPoint>();double reference=0;string speedOrigin="";
            var stage=new List<StageCue>();int background=-1;
            var pitch=new List<LaneCamera.Ramp>();var zoom=new List<LaneCamera.Ramp>();
            var tilt=new List<KeyValuePair<double,int>>();float[] tiltUnits=null,pitchUnits=null;
            var rotZ=new List<LaneCamera.Ramp>();var tiltSequences=new List<KeyValuePair<double,float>[]>();var spins=new List<LaneCamera.Spin>();
            int songId=0,speedMode=-1;string difficulty="",autoTiming="",practiceSound="",voxHash="";double hi=3,fixedLane=0,endOfTake=0,speedValue=3;
            Dictionary<string,int> cols=null;
            bool local=false, readingKnobs=false,gameGrades=false;
            using(var reader = new TextFieldParser(stream)) {
                reader.SetDelimiters(","); reader.HasFieldsEnclosedInQuotes=true;
                while(!reader.EndOfData) {
                    var row=reader.ReadFields();
                    if (row==null || row.Length<2) continue;
                    if(local && row[0]=="KnobTimeSec"){
                        if(!row.SequenceEqual(new[]{"KnobTimeSec","LeftPosition","LeftDirection","RightPosition","RightDirection"}))
                            throw new FormatException("旋钮记录表头无效。");
                        readingKnobs=true;continue;
                    }
                    if(readingKnobs){
                        if(row.Length!=5)throw new FormatException("旋钮采样行不完整。");
                        knobs.Add(new KnobSample{Time=Number(row[0]),State=new Knobs{
                            Left=ReadKnob(row[1],row[2]),Right=ReadKnob(row[3],row[4])}});
                        continue;
                    }
                    if (cols==null) {
                        if(!privateRecord && (row[0]=="ScopeTake" || row[0]=="Keys" || row.Contains("ScopeEstimate")))
                            throw new FormatException("工作台回放请在原电脑上从「我的回放」打开。");
                        if(privateRecord && (row[0]=="StageHud" || row[0]=="StageLane") && row.Length==5){
                            double at=Number(row[1]),until=Number(row[2]),a=Number(row[3]),b=Number(row[4]);
                            if(at>=0 && until>=at && until<=86400 && Math.Abs(a)<=2048 && Math.Abs(b)<=2048 && stage.Count<8192)
                                stage.Add(new StageCue{Time=at,Kind=row[0]=="StageHud"?"HudY":"LaneY",Move=new LaneCamera.Ramp(at,until,(float)a,(float)b)});
                            continue;
                        }
                        if(privateRecord && row[0]=="Stage" && row.Length==5){
                            double at=Number(row[1]);
                            if(at>=0 && at<=86400 && stage.Count<8192 && row.Skip(2).All(StageCue.Valid))
                                stage.Add(new StageCue{Time=at,Kind=row[2],Value=row[3],Channel=row[4]});
                            continue;
                        }
                        if(privateRecord && row[0]=="Background" && row.Length==2){background=Int(row[1]);continue;}
                        if(privateRecord && row[0]=="Measure" && row.Length==2){
                            double time=Number(row[1]);
                            if(time<0 || time>86400 || measures.Count>0 && time<=measures[measures.Count-1])throw new FormatException("小节时间无效。");
                            measures.Add(time);continue;
                        }
                        if(privateRecord && row[0]=="VoxHash" && row.Length==2 && row[1].Length==64 && row[1].All(Uri.IsHexDigit)){voxHash=row[1];continue;}
                        if(privateRecord && (row[0]=="CAM_RotX" || row[0]=="CAM_Radi") && row.Length==5){
                            double start=Number(row[1]),end=Number(row[2]),from=Number(row[3]),to=Number(row[4]);
                            if(start<0 || end<start || Math.Abs(from)>10 || Math.Abs(to)>10)throw new FormatException("镜头时间或位置无效。");
                            (row[0]=="CAM_RotX"?pitch:zoom).Add(new LaneCamera.Ramp(start,end,(float)from,(float)to));
                            continue;
                        }
                        if(privateRecord && row[0]=="TiltMode" && row.Length==3){
                            double start=Number(row[1]);int mode=Int(row[2]);
                            if(start<0 || mode<0 || mode>2)throw new FormatException("轨道倾斜模式无效。");
                            tilt.Add(new KeyValuePair<double,int>(start,mode));continue;
                        }
                        if(privateRecord && row[0]=="TiltUnits" && row.Length==4){
                            tiltUnits=row.Skip(1).Select(s=>(float)Number(s)).ToArray();
                            if(tiltUnits.Any(x=>x<0 || x>1000))throw new FormatException("轨道倾斜幅度无效。");
                            continue;
                        }
                        if(privateRecord && row[0]=="CAM_Pitch" && row.Length==4){
                            pitchUnits=row.Skip(1).Select(s=>(float)Number(s)).ToArray();
                            if(pitchUnits.Any(x=>Math.Abs(x)>10))throw new FormatException("镜头俯仰无效。");
                            continue;
                        }
                        if(privateRecord && row[0]=="CAM_RotZ" && row.Length==5){
                            double start=Number(row[1]),end=Number(row[2]),from=Number(row[3]),to=Number(row[4]);
                            if(start<0 || end<start || Math.Abs(from)>3600 || Math.Abs(to)>3600)throw new FormatException("轨道转角无效。");
                            rotZ.Add(new LaneCamera.Ramp(start,end,(float)from,(float)to));continue;
                        }
                        if(privateRecord && row[0]=="TiltSequence" && row.Length>=3 && row.Length%2==1){
                            var keys=new KeyValuePair<double,float>[row.Length/2];
                            for(int i=0;i<keys.Length;i++){
                                double time=Number(row[1+2*i]),value=Number(row[2+2*i]);
                                if(time<0 || Math.Abs(value)>10 || i>0 && time<keys[i-1].Key)throw new FormatException("轨道倾斜序列无效。");
                                keys[i]=new KeyValuePair<double,float>(time,(float)value);
                            }
                            tiltSequences.Add(keys);continue;
                        }
                        if(privateRecord && row[0]=="CAM_Spin" && row.Length==5){
                            double start=Number(row[1]),length=Number(row[2]);int kind=Int(row[3]),direction=Int(row[4]);
                            if(start<0 || length<=0 || length>600 || kind<1 || kind>7 || Math.Abs(direction)!=1)throw new FormatException("轨道旋转无效。");
                            spins.Add(new LaneCamera.Spin(start,length,kind,direction));continue;
                        }
                        if(privateRecord && row[0]=="GameGrades"){gameGrades=true;continue;}
                        if(privateRecord && row[0]=="AutoTiming" && row.Length==2 && (row[1]=="scene" || row[1]=="matched" || row[1]=="game")){autoTiming=row[1];continue;}
                        if(privateRecord && row[0]=="PracticeSound" && row.Length==2 && System.Text.RegularExpressions.Regex.IsMatch(row[1],@"\A[0-9a-f]{64}\z")){practiceSound=row[1];continue;}
                        if(row[0]=="ScopeTake" && row.Length==7 && row[1]=="2"){
                            songId=Int(row[2]);difficulty=row[3];hi=Number(row[4]);fixedLane=Number(row[5]);endOfTake=Number(row[6]);
                            if(hi<=0 || fixedLane<0 || fixedLane>3000 || endOfTake<0 || endOfTake>86400)
                                throw new FormatException("回放参数无效。");
                            continue;
                        }
                        if(row[0]=="SpeedSetting" && row.Length==3){
                            speedMode=Int(row[1]);speedValue=Number(row[2]);
                            if(speedMode<0 || speedMode>3 || speedValue<=0 || speedValue>3000 || speedMode==3 && (speedValue<1 || speedValue>10))throw new FormatException("流速模式无效。");
                            continue;
                        }
                        if(row[0]=="Tempo" && row.Length==3){tempos.Add(new TempoPoint{Time=Number(row[1]),Bpm=Number(row[2])});continue;}
                        if(privateRecord && row[0]=="SpeedOrigin" && row.Length==2 && (row[1]=="hud" || row[1]=="previous" || row[1]=="profile")){speedOrigin=row[1];continue;}
                        if(privateRecord && row[0]=="ScrollRate" && row.Length==3){scroll.Add(new TempoPoint{Time=Number(row[1]),Bpm=Number(row[2])});continue;}
                        if(privateRecord && row[0]=="ReferenceBpm" && row.Length==2){reference=Number(row[1]);if(reference<=0 || reference>10000)throw new FormatException("基准 BPM 无效。");continue;}
                        if(row[0]=="Keys" && row.Length==4){raw.Add(new KeyPoint{Time=Number(row[1]),Mask=Int(row[2]),Baseline=Int(row[3])==1});continue;}
                        if(!row.Contains("TargetTimeSec") || !row.Contains("OffsetMs")) continue;
                        cols=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
                        for(int i=0;i<row.Length;i++) cols[row[i].Trim()]=i;
                        local=cols.ContainsKey("ScopeEstimate");
                        foreach(string col in local?new[]{"Lane","NoteType","GradeName","JudgeTimeSec","EndSec","X","EndX"}:new[]{"Lane","NoteType","GradeId","GradeName","JudgeTimeSec"})
                            if(!cols.ContainsKey(col)) throw new FormatException("逐音符表缺少 " + col);
                        continue;
                    }
                    if(row.Length<=cols.Values.Max()) throw new FormatException("CSV 判定行不完整。");
                    string name=row[cols["Lane"]].Trim().ToUpperInvariant();
                    int lane=Array.IndexOf(Chart.Lanes,name);
                    if(lane<0) throw new FormatException("无法识别轨道 " + name);
                    double t=Number(row[cols["TargetTimeSec"]]);
                    bool chip=lane<6 && row[cols["NoteType"]].Equals("Chip",StringComparison.OrdinalIgnoreCase);
                    string label=row[cols["GradeName"]].Trim();
                    if(t<0 || t>86400) throw new FormatException("音符时间超出单曲范围。");
                    var n=new Note {Lane=lane,Time=t,End=t,Tick=!chip,Grade=label};
                    if(local){
                        string type=row[cols["NoteType"]];
                        if(cols.ContainsKey("TickIdx"))n.ExportOrder=Int(row[cols["TickIdx"]]);
                        if(cols.ContainsKey("TickBeats")){
                            n.TickBeats=Number(row[cols["TickBeats"]]);
                            if(n.TickBeats!=0 && (n.TickBeats<1.0/100000 || n.TickBeats>int.MaxValue))throw new FormatException("持续判定间隔无效。");
                        }
                        n.End=Number(row[cols["EndSec"]]); n.Segment=type=="Laser"; n.Tick=type=="Tick";
                        n.Wide=n.Segment && cols.ContainsKey("Wide") && row[cols["Wide"]]=="1";
                        if(n.End<t || n.End>86400)throw new FormatException("记录结束时间无效。");
                        n.X=(float)Number(row[cols["X"]]);n.EndX=(float)Number(row[cols["EndX"]]);
                        if(row[cols["JudgeTimeSec"]].Length>0)n.Hit=Number(row[cols["JudgeTimeSec"]]);
                        if(row[cols["OffsetMs"]].Length>0)n.Offset=Number(row[cols["OffsetMs"]]);
                        notes.Add(n);continue;
                    }
                    n.ExportOrder=cols.ContainsKey("TickIdx")?Int(row[cols["TickIdx"]]):notes.Count;
                    int grade=Int(row[cols["GradeId"]]);
                    if(grade!=0) {
                        double hit=Number(row[cols["JudgeTimeSec"]]);
                        if(hit<0 || hit>86400) throw new FormatException("判定时间无效。");
                        n.Hit=hit;
                        if(chip && grade>=1 && grade<=9 && grade!=5) n.Offset=Number(row[cols["OffsetMs"]]);
                    }
                    notes.Add(n);
                }
            }
            if(cols==null) throw new FormatException("找不到 sdvx_accuracy 导出的逐音符表头。");
            var chart=new Chart(title,notes,true){Estimated=local && !gameGrades,VoxHash=voxHash,AutoTiming=autoTiming,PracticeSound=practiceSound,
                Stage=stage.OrderBy(e=>e.Time).ToArray(),Background=background,SongId=songId,Difficulty=difficulty,HiSpeed=hi,FixedLane=fixedLane,EndOfTake=endOfTake,SpeedMode=speedMode,SpeedValue=speedValue};
            if(tempos.Count>0)chart.Tempo=new TempoMap(tempos.ToArray());
            if(scroll.Count>0)chart.Scroll=new TempoMap(true,scroll.ToArray());
            if(tiltUnits!=null || pitchUnits!=null || pitch.Count+zoom.Count+tilt.Count+rotZ.Count+tiltSequences.Count+spins.Count>0)
                chart.Camera=new LaneCamera(pitch,zoom,tilt,tiltUnits,pitchUnits,tiltSequences,spins,rotZ);
            chart.Measures=measures.ToArray();chart.ReferenceBpm=reference;chart.SpeedOrigin=speedOrigin;
            foreach(var k in raw)chart.RecordKeys(k.Time,k.Mask,k.Baseline);
            foreach(var k in knobs)chart.RecordKnobs(k.Time,k.State);
            if(chart.Estimated && raw.Count>0 && endOfTake>0)chart.MarkMisses(endOfTake);
            return chart;
        }
        static KnobState ReadKnob(string pos,string direction){
            if(direction.Length==0 && pos.Length==0)return new KnobState();
            return new KnobState(pos.Length==0?(float?)null:(float)Number(pos),Int(direction));
        }
        static string KnobFields(KnobState k){
            return (k.Position.HasValue?k.Position.Value.ToString("R",Inv):"")+","+(k.Known?k.Direction.ToString(Inv):"");
        }
        static void WriteCamera(StreamWriter writer,string command,IEnumerable<LaneCamera.Ramp> ramps){
            foreach(var r in ramps)writer.WriteLine(string.Join(",",command,r.Start.ToString("R",Inv),r.End.ToString("R",Inv),
                r.From.ToString("R",Inv),r.To.ToString("R",Inv)));
        }
        internal static void WriteRecord(Chart chart,Stream stream) {
            using(var w=new StreamWriter(stream,new System.Text.UTF8Encoding(false),8192,true)){
                if(chart.VoxHash!="")w.WriteLine("VoxHash,"+chart.VoxHash);
                if(chart.Background>=0)w.WriteLine("Background,"+chart.Background.ToString(Inv));
                foreach(var e in chart.Stage){
                    if(e.Kind=="HudY" || e.Kind=="LaneY")WriteCamera(w,e.Kind=="HudY"?"StageHud":"StageLane",new[]{e.Move});
                    else w.WriteLine(string.Join(",","Stage",e.Time.ToString("R",Inv),e.Kind,e.Value,e.Channel));
                }
                var camera=chart.StoredCamera;
                if(camera!=null){
                    WriteCamera(w,"CAM_RotX",camera.PitchChanges);
                    WriteCamera(w,"CAM_Radi",camera.ZoomChanges);
                    foreach(var mode in camera.TiltChanges)w.WriteLine("TiltMode,"+mode.Key.ToString("R",Inv)+","+mode.Value.ToString(Inv));
                    w.WriteLine("TiltUnits,"+string.Join(",",camera.TiltUnits.Select(x=>x.ToString("R",Inv))));
                    w.WriteLine("CAM_Pitch,"+string.Join(",",camera.PitchUnits.Select(x=>x.ToString("R",Inv))));
                    WriteCamera(w,"CAM_RotZ",camera.RotZChanges);
                    foreach(var keys in camera.TiltSequences)
                        w.WriteLine("TiltSequence,"+string.Join(",",keys.Select(k=>k.Key.ToString("R",Inv)+","+k.Value.ToString("R",Inv))));
                    foreach(var s in camera.Spins)w.WriteLine(string.Join(",","CAM_Spin",s.Start.ToString("R",Inv),s.Length.ToString("R",Inv),
                        s.Kind.ToString(Inv),s.Direction.ToString(Inv)));
                }
                if(!chart.Estimated)w.WriteLine("GameGrades,1");
                if(chart.AutoTiming!="")w.WriteLine("AutoTiming,"+chart.AutoTiming);
                if(chart.PracticeSound!="")w.WriteLine("PracticeSound,"+chart.PracticeSound);
                w.WriteLine(string.Join(",",new[]{"ScopeTake","2",chart.SongId.ToString(Inv),chart.Difficulty,
                    chart.HiSpeed.ToString("R",Inv),chart.FixedLane.ToString("R",Inv),chart.EndOfTake.ToString("R",Inv)}));
                if(chart.SpeedMode>=0)w.WriteLine("SpeedSetting,"+chart.SpeedMode.ToString(Inv)+","+chart.SpeedValue.ToString("R",Inv));
                if(chart.SpeedOrigin!="")w.WriteLine("SpeedOrigin,"+chart.SpeedOrigin);
                if(chart.Tempo!=null)foreach(var p in chart.Tempo.Points)w.WriteLine("Tempo,"+p.Time.ToString("R",Inv)+","+p.Bpm.ToString("R",Inv));
                if(chart.ReferenceBpm>0)w.WriteLine("ReferenceBpm,"+chart.ReferenceBpm.ToString("R",Inv));
                if(chart.Scroll!=null)foreach(var p in chart.Scroll.Points)w.WriteLine("ScrollRate,"+p.Time.ToString("R",Inv)+","+p.Bpm.ToString("R",Inv));
                foreach(double t in chart.Measures)w.WriteLine("Measure,"+t.ToString("R",Inv));
                foreach(var k in chart.Keys)w.WriteLine("Keys,"+k.Time.ToString("R",Inv)+","+k.Mask.ToString(Inv)+","+(k.Baseline?"1":"0"));
                w.WriteLine("ScopeEstimate,TargetTimeSec,EndSec,JudgeTimeSec,Lane,NoteType,GradeName,OffsetMs,X,EndX,TickBeats,TickIdx,Wide");
                foreach(var n in chart.Notes)
                    w.WriteLine(string.Join(",",new[]{"1",n.Time.ToString("R",Inv),n.End.ToString("R",Inv),
                        n.Hit.HasValue?n.Hit.Value.ToString("R",Inv):"",Chart.Lanes[n.Lane],
                        n.Segment?"Laser":n.Tick?"Tick":n.Chip?"Chip":"Hold",n.Grade.Replace(","," "),
                        n.Offset.HasValue?n.Offset.Value.ToString("R",Inv):"",n.X.ToString("R",Inv),n.EndX.ToString("R",Inv),n.TickBeats.ToString("R",Inv),n.ExportOrder.ToString(Inv),n.Wide?"1":"0"}));
                if(chart.KnobTrace.Count>0){
                    w.WriteLine("KnobTimeSec,LeftPosition,LeftDirection,RightPosition,RightDirection");
                    foreach(var k in chart.KnobTrace)w.WriteLine(k.Time.ToString("R",Inv)+","+KnobFields(k.State.Left)+","+KnobFields(k.State.Right));
                }
            }
        }

        sealed class Row {
            public string Section; public string[] Fields;
            public int M, Beat, Sub;
        }
        sealed class Tempo { public double Tick, Bpm, Seconds; }
        static double TickBeats(Row row,int column,int resolution){
            int ticks;
            return row.Fields.Length>column && int.TryParse(row.Fields[column],out ticks) && ticks>0?(double)ticks/resolution:0;
        }
        static Chart ReadVox(string path,StreamReader reader) {
            var rows=new List<Row>(); string section=""; int maxMeasure=1, format=0, resolution=48;
            bool constantScroll=false;double referenceBpm=0;var speedChanges=new List<Row>();var cameraRows=new List<Row>();var stageRows=new List<Row>();
            string raw;
            while((raw=reader.ReadLine())!=null) {
                var line=raw.Split(new[]{"//"},2,StringSplitOptions.None)[0].Trim();
                if(line.Length==0) continue;
                if(line[0]=='#') {
                    if(format==2 && section.StartsWith("#TRACK") && (line=="#LINE" || line=="#ITEM" || line=="#SONG"))continue;
                    section=line.ToUpperInvariant();
                    if(format==2 && section.StartsWith("#TRACK") && section.EndsWith(" START"))section=section.Substring(0,section.Length-6);
                    continue;
                }
                if(section=="#FORMAT VERSION") {format=Int(line); continue;}
                if(section=="#END POSITION" || section=="#END POSISION"){
                    var pos=line.Split(',');
                    if(pos.Length==3){
                        int bar=Int(pos[0]),beat=Int(pos[1]),sub=Int(pos[2]);
                        if(bar<1 || bar>10000)throw new FormatException("曲终位置无效。");
                        maxMeasure=Math.Max(maxMeasure,bar-(beat==1 && sub==0?1:0));
                    }
                    continue;
                }
                if(section=="#BPM") {rows.Add(new Row{Section="#BPM INFO",M=1,Beat=1,Fields=new[]{"001,01,00",line}});continue;}
                if(section=="#BEAT RESOLUTION") {
                    resolution=Int(line);if(resolution<1 || resolution>100000)throw new FormatException("节拍精度无效。");
                    continue;
                }
                if(section=="#BPM OPTION"){
                    var option=line.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                    if(option.Length==2 && option[0]=="ConstantScroll")constantScroll=option[1]=="1";
                    if(option.Length==2 && option[0]=="RepresentativeBpm"){referenceBpm=Number(option[1]);if(referenceBpm<=0 || referenceBpm>10000)throw new FormatException("基准 BPM 无效。");}
                    continue;
                }
                bool control=section=="#SPCONTROLER" || section=="#LOCKED_SPCONTROLER",tiltMode=section=="#TILT MODE INFO";
                if(!control && !tiltMode && section!="#BEAT INFO" && section!="#BPM INFO" &&
                    !(section.Length==7 && section.StartsWith("#TRACK") && section[6]>='1' && section[6]<='8')) continue;
                var fields=line.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                bool lens=control && fields.Length>=7 && (fields[1]=="CAM_RotX" || fields[1]=="CAM_Radi" || fields[1]=="Tilt" ||
                    fields[1]=="BIL_RotZ" || fields[1]=="Realize" && (fields[2]=="3" || fields[2]=="4"));
                bool visual=control && fields.Length>=5 && (fields[1]=="BAROFF" || (fields[1]=="HudY" || fields[1]=="LaneY") && fields.Length>=6 || fields[1]=="SpecialN" && fields.Length>=7);
                if(control && !visual && !lens && (fields.Length<5 || fields[1]!="ManualSpeed" || fields[2]!="0" || fields[3]!="0"))continue;
                if(tiltMode && fields.Length<2)continue;
                var ts=fields[0].Split(',');
                if(lens || tiltMode || visual){
                    // camera rows are optional; one with an unusable position is dropped rather than refusing the chart
                    int m,beat,sub;
                    if(ts.Length==3 && int.TryParse(ts[0],NumberStyles.Integer,Inv,out m) && int.TryParse(ts[1],NumberStyles.Integer,Inv,out beat) &&
                        int.TryParse(ts[2],NumberStyles.Integer,Inv,out sub) && m>=1 && m<=10000 && beat>=1 && beat<=192 && sub>=0 && sub<=100000)
                        (visual?stageRows:cameraRows).Add(new Row{Section=section,Fields=fields,M=m,Beat=beat,Sub=sub});
                    continue;
                }
                if(ts.Length!=3 || fields.Length<2) throw new FormatException("VOX 行格式错误 " + line);
                var row=new Row {Section=section,Fields=fields,M=Int(ts[0]),Beat=Int(ts[1]),Sub=Int(ts[2])};
                if(row.M<1 || row.M>10000 || row.Beat<1 || row.Beat>192 || row.Sub<0 || row.Sub>100000)
                    throw new FormatException("VOX 节拍位置无效。");
                if(control)speedChanges.Add(row);else rows.Add(row);maxMeasure=Math.Max(maxMeasure,row.M);
            }
            var starts=new double[maxMeasure+2]; var beatTicks=new double[maxMeasure+2];
            var meters=rows.Where(r=>r.Section=="#BEAT INFO").ToLookup(r=>r.M);
            int top=4,bottom=4;
            for(int m=1;m<=maxMeasure;m++) {
                foreach(var r in meters[m]) {if(r.Fields.Length<3)throw new FormatException("拍号缺少分母。");
                    top=Int(r.Fields[1]); bottom=Int(r.Fields[2]);}
                if(top<1 || top>192 || bottom<1 || bottom>192) throw new FormatException("VOX 拍号无效。");
                beatTicks[m]=4.0*resolution/bottom; starts[m+1]=starts[m]+top*beatTicks[m];
            }
            Func<Row,double> tick=r=>starts[r.M]+(r.Beat-1)*beatTicks[r.M]+r.Sub;
            var tempos=rows.Where(r=>r.Section=="#BPM INFO").Select(r=>new Tempo{Tick=tick(r),Bpm=Number(r.Fields[1])})
                .OrderBy(b=>b.Tick).ToList();
            if(tempos.Count==0 || tempos[0].Tick!=0)throw new FormatException("谱面缺少起始 BPM。");
            for(int i=0;i<tempos.Count;i++) {
                if(tempos[i].Bpm<=0 || tempos[i].Bpm>10000)throw new FormatException("BPM 超出范围。");
                if(i>0)tempos[i].Seconds=tempos[i-1].Seconds+(tempos[i].Tick-tempos[i-1].Tick)*60/(resolution*tempos[i-1].Bpm);
            }
            Func<double,double> seconds=t=>{
                int lo=0,hi=tempos.Count;
                while(lo+1<hi){int mid=(lo+hi)/2;if(tempos[mid].Tick<=t)lo=mid;else hi=mid;}
                var b=tempos[lo];return b.Seconds+(t-b.Tick)*60/(resolution*b.Bpm);
            };
            int[] lanes={6,4,0,1,2,3,5,7}; var notes=new List<Note>();var spins=new List<LaneCamera.Spin>();
            foreach(var group in rows.Where(r=>r.Section.StartsWith("#TRACK")).GroupBy(r=>r.Section[6]-'1')) {
                int lane=lanes[group.Key]; Row prev=null; float prevX=0; bool prevWide=false;
                bool normalized=format>=12 || group.Any(r=>r.Fields[1].Contains(".") && Number(r.Fields[1])<=1)
                    && group.All(r=>Number(r.Fields[1])<=1);
                foreach(var r in group.OrderBy(tick)) {
                    double at=tick(r),t=seconds(at);
                    if(lane<6) {
                        double len=Number(r.Fields[1]);
                        if(len<0 || len>1000000)throw new FormatException("长条长度无效。");
                        notes.Add(new Note {Lane=lane,Time=t,End=seconds(at+len),TickBeats=TickBeats(r,3,resolution)});
                    } else {
                        if(r.Fields.Length<3)throw new FormatException("激光节点缺少类型。");
                        int flag=Int(r.Fields[2]); float x=(float)(Number(r.Fields[1])/(normalized?1:127));
                        if(prev!=null && flag!=1)notes.Add(new Note{Lane=lane,Time=seconds(tick(prev)),End=t,
                            X=prevX,EndX=x,Segment=true,Wide=prevWide,TickBeats=TickBeats(prev,format>=13?10:9,resolution)});
                        // A slam's first row may carry a lane animation: its fourth field is the kind (1-7) and a later
                        // field its length in beats (tenths for kinds 6 and 7), 0 meaning the kind's default.
                        int spin;
                        if(prev!=null && tick(prev)==at && x!=prevX && prev.Fields.Length>3 && int.TryParse(prev.Fields[3],NumberStyles.Integer,Inv,out spin) &&
                            spin>=1 && spin<=7){
                            int column=format>=13?9:8;double count;
                            if(!(prev.Fields.Length>column && double.TryParse(prev.Fields[column],NumberStyles.Float,Inv,out count) && count>0 && count<=1000))
                                count=LaneCamera.SpinBeats[spin]/LaneCamera.SpinUnit(spin);
                            double length=seconds(at+count*LaneCamera.SpinUnit(spin)*resolution)-t;
                            if(length>0)spins.Add(new LaneCamera.Spin(t,length,spin,x>prevX?1:-1));
                        }
                        prev=(flag==2)?null:r; prevX=x; prevWide=r.Fields.Length>5 && r.Fields[5]=="2";
                    }
                }
            }
            var timing=new TempoMap(tempos.Select(p=>new TempoPoint{Time=p.Seconds,Bpm=p.Bpm}).ToArray());
            if(referenceBpm==0)referenceBpm=timing.DominantBpm(seconds(starts[maxMeasure+1]));
            var chart=new Chart(Path.GetFileNameWithoutExtension(path),notes,false){Tempo=timing,ReferenceBpm=referenceBpm,
                Measures=Enumerable.Range(1,maxMeasure+1).Select(m=>seconds(starts[m])).ToArray()};
            if(constantScroll || speedChanges.Count>0){
                var factors=new SortedDictionary<double,double>();
                foreach(var r in speedChanges){
                    double factor=Number(r.Fields[4].TrimStart('f','F'));
                    if(factor<0 || factor>10000)throw new FormatException("谱面滚速无效。");
                    factors[seconds(tick(r))]=factor;
                }
                var rates=new List<TempoPoint>();double multiplier=1;
                foreach(double time in timing.Points.Select(p=>p.Time).Union(factors.Keys).OrderBy(t=>t)){
                    if(factors.ContainsKey(time))multiplier=factors[time];
                    double rate=(constantScroll?referenceBpm:timing.BpmAt(time))*multiplier;
                    if(rates.Count==0 || rates[rates.Count-1].Bpm!=rate)rates.Add(new TempoPoint{Time=time,Bpm=rate});
                }
                chart.Scroll=new TempoMap(true,rates.ToArray());
            }
            chart.Stage=stageRows.Where(r=>r.M<=maxMeasure).Select(r=>{
                var a=r.Fields;bool bar=a[1]=="BAROFF";
                if(a[1]=="HudY" || a[1]=="LaneY"){
                    double duration,from,to;
                    if(!double.TryParse(a[3],NumberStyles.Float,Inv,out duration) || !(duration>=0 && duration<=1000000) ||
                        !double.TryParse(a[4],NumberStyles.Float,Inv,out from) || !(Math.Abs(from)<=2048) ||
                        !double.TryParse(a[5],NumberStyles.Float,Inv,out to) || !(Math.Abs(to)<=2048))return new StageCue();
                    double start=seconds(tick(r));
                    return new StageCue{Time=start,Kind=a[1],Move=new LaneCamera.Ramp(start,seconds(tick(r)+duration),(float)from,(float)to)};
                }
                return new StageCue{Time=seconds(tick(r)),Kind=bar?"BAROFF":a[4],Value=bar?a[4]:a[5],Channel=bar?"0":a[6]};
            }).Where(e=>e.Kind=="HudY" || e.Kind=="LaneY" || StageCue.Valid(e.Kind) && StageCue.Valid(e.Value) && StageCue.Valid(e.Channel))
                .OrderBy(e=>e.Time).Take(8192).ToArray();
            chart.Camera=ReadCamera(cameraRows.Where(r=>r.M<=maxMeasure),tick,seconds,spins);
            return chart;
        }
        // The lane camera only changes how the play screen looks, so a malformed row is skipped instead of
        // refusing the chart.
        static LaneCamera ReadCamera(IEnumerable<Row> rows,Func<Row,double> tick,Func<double,double> seconds,IEnumerable<LaneCamera.Spin> spins){
            var pitch=new List<LaneCamera.Ramp>();var zoom=new List<LaneCamera.Ramp>();var rotZ=new List<LaneCamera.Ramp>();
            var modes=new List<KeyValuePair<double,int>>();float[] amplitudes=null,angles=null;
            var tiltRows=new List<Row>();
            Func<string,double,double,double?> read=(s,low,high)=>{
                double v;
                return double.TryParse(s,NumberStyles.Float,Inv,out v) && v>=low && v<=high?v:(double?)null;
            };
            foreach(var r in rows){
                double at=tick(r);
                if(r.Section=="#TILT MODE INFO"){
                    var mode=read(r.Fields[1],0,2);
                    if(mode.HasValue && mode.Value==Math.Floor(mode.Value))modes.Add(new KeyValuePair<double,int>(seconds(at),(int)mode.Value));
                    continue;
                }
                if(r.Fields[1]=="Realize"){
                    bool distance=r.Fields[2]=="3";
                    var values=r.Fields.Skip(4).Take(3).Select(s=>distance?read(s,0,1000):read(s,-10,10)).ToArray();
                    if(values.Length==3 && values.All(v=>v.HasValue)){
                        var units=values.Select(v=>(float)v.Value).ToArray();
                        if(distance)amplitudes=units;else angles=units;
                    }
                    continue;
                }
                if(r.Fields[1]=="Tilt"){tiltRows.Add(r);continue;}
                // BIL_RotZ values are degrees, written with a d prefix.
                bool degrees=r.Fields[1]=="BIL_RotZ";
                double limit=degrees?3600:10;
                var length=read(r.Fields[3],0,1000000);
                var from=read(degrees?r.Fields[4].TrimStart('d'):r.Fields[4],-limit,limit);
                var to=read(degrees?r.Fields[5].TrimStart('d'):r.Fields[5],-limit,limit);
                if(!length.HasValue || !from.HasValue || !to.HasValue)continue;
                var ramp=new LaneCamera.Ramp(seconds(at),seconds(at+length.Value),(float)from.Value,(float)to.Value);
                (degrees?rotZ:r.Fields[1]=="CAM_RotX"?pitch:zoom).Add(ramp);
            }
            return new LaneCamera(pitch,zoom,modes,amplitudes,angles,TiltSequences(tiltRows.OrderBy(tick).ToList(),tick,seconds,read),spins,rotZ);
        }
        // Tilt rows form sequences by their seventh field: 2 opens one, 0 continues it, 3 closes it and 1 is a sequence of
        // its own. Each row keys its start value at its time; a closing row, or a single one, also keys its end value at
        // its end. Values within 0.01 of zero count as zero.
        static List<KeyValuePair<double,float>[]> TiltSequences(List<Row> rows,Func<Row,double> tick,Func<double,double> seconds,
            Func<string,double,double,double?> read){
            var sequences=new List<KeyValuePair<double,float>[]>();
            List<KeyValuePair<double,float>> open=null;
            Func<double,float> clean=v=>Math.Abs(v)<=.01?0:(float)v;
            Action close=()=>{if(open!=null && open.Count>0)sequences.Add(open.ToArray());open=null;};
            foreach(var r in rows){
                if(r.Fields.Length<7)continue;
                var length=read(r.Fields[3],0,1000000);var from=read(r.Fields[4],-10,10);var to=read(r.Fields[5],-10,10);var kind=read(r.Fields[6],0,3);
                if(!length.HasValue || !from.HasValue || !to.HasValue || !kind.HasValue)continue;
                double at=tick(r),start=seconds(at),end=seconds(at+length.Value);
                int type=(int)kind.Value;
                if(type==1 || type==2)close();
                if(open==null)open=new List<KeyValuePair<double,float>>();
                open.Add(new KeyValuePair<double,float>(start,clean(from.Value)));
                if(type==1 || type==3){open.Add(new KeyValuePair<double,float>(end,clean(to.Value)));close();}
            }
            close();
            return sequences;
        }
    }
}
