using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace VoltexScope {
    internal struct KnobState {
        public readonly float? Position;
        public readonly int Direction;
        public readonly bool Known;

        public KnobState(float? position,int direction) {
            if(position.HasValue && !(position>=0 && position<=1) || direction < -1 || direction > 1)
                throw new FormatException("旋钮状态超出范围。");
            Position=position;Direction=direction;Known=true;
        }
        public bool Same(KnobState other) {
            return Known==other.Known && Position==other.Position && Direction==other.Direction;
        }
    }

    internal struct Knobs {
        public KnobState Left,Right;
        public bool Same(Knobs other){return Left.Same(other.Left) && Right.Same(other.Right);}
    }

    internal struct KnobSample {
        public double Time;
        public Knobs State;
    }
    internal struct TempoPoint {public double Time,Beat,Bpm;}
    internal sealed class TempoMap {
        public readonly TempoPoint[] Points;
        public TempoMap(params TempoPoint[] points):this(false,points){}
        internal TempoMap(bool visual,TempoPoint[] points){
            if(points.Length==0 || points[0].Time!=0)throw new FormatException("缺少起始 BPM。");
            for(int i=0;i<points.Length;i++){
                if(!(points[i].Bpm>=(visual?0:double.Epsilon) && points[i].Bpm<=(visual?1e8:10000) && points[i].Time>=0 && points[i].Time<=86400) ||
                    i>0 && points[i].Time<points[i-1].Time)throw new FormatException("无效的 BPM 变化。");
                if(i>0)points[i].Beat=points[i-1].Beat+(points[i].Time-points[i-1].Time)*points[i-1].Bpm/60;
            }
            Points=points;
        }
        TempoPoint Find(double value,bool beats){
            int lo=0,hi=Points.Length;
            while(lo+1<hi){int m=(lo+hi)/2;if((beats?Points[m].Beat:Points[m].Time)<=value)lo=m;else hi=m;}
            return Points[lo];
        }
        public double BpmAt(double t){return Find(t,false).Bpm;}
        public double BeatAt(double t){var p=Find(t,false);return p.Beat+(t-p.Time)*p.Bpm/60;}
        internal IEnumerable<double> ChangesBetween(double from,double until){
            int lo=0,hi=Points.Length;
            while(lo<hi){int m=(lo+hi)/2;if(Points[m].Time<=from)lo=m+1;else hi=m;}
            for(int i=lo;i<Points.Length && Points[i].Time<until;i++)yield return Points[i].Time;
        }
        public double TimeAt(double beat){var p=Find(beat,true);return p.Bpm==0?p.Time:p.Time+(beat-p.Beat)*60/p.Bpm;}
        internal double DominantBpm(double end){
            var spans=new Dictionary<double,double>();
            for(int i=0;i<Points.Length && Points[i].Time<end;i++){
                var p=Points[i];double seconds;spans.TryGetValue(p.Bpm,out seconds);
                spans[p.Bpm]=seconds+Math.Min(end,i+1<Points.Length?Points[i+1].Time:end)-p.Time;
            }
            return spans.Count==0?Points[0].Bpm:spans.OrderByDescending(s=>s.Value).First().Key;
        }
    }
    internal struct KeyPoint {public double Time;public int Mask;public bool Baseline;}
    internal struct KeySpan {
        public int Lane; public double Start,End; public bool Press,Release;
    }
    internal sealed class KeyAction {
        public double Time;public int Lane;public bool Down,Problem;public string Label;
        public double? TargetTime, TimingOffset;
        public string Marker;
        public override string ToString(){return (Time<0?"−":"")+TimeSpan.FromSeconds(Math.Abs(Time)).ToString(@"mm\:ss\.fff")+"   "+Chart.Lanes[Lane]+(Down?" ↓   ":" ↑   ")+Label;}
    }
    internal sealed class Note {
        public int Lane;
        public double Time, End;
        public float X, EndX;
        public bool Segment, Tick;
        public double? Hit, Offset;
        public string Grade = "";
        public bool Chip { get { return Lane < 6 && !Tick && !Segment && End == Time; } }
        public string Feedback(bool strict){
            string grade=DisplayGrade(strict);
            if(grade=="NEAR")return "NEAR";
            return grade.StartsWith("ERROR")?"MISS":"";
        }
        public string DisplayGrade(bool strict){
            if(Grade=="估算" && Chip && Offset.HasValue){
                double delta=Math.Abs(Offset.Value);
                if(strict && delta<=1000.0/48)return "S-CRITICAL";
                if(delta<=1000.0/24)return "CRITICAL";
                return delta<=Chart.MatchWindow*1000?"NEAR":"ERROR";
            }
            if(Grade.Contains("MISS"))return "ERROR (MISS)";
            if(Grade.StartsWith("S-CRIT"))return strict?"S-CRITICAL":"CRITICAL";
            if(Grade.StartsWith("CRIT"))return "CRITICAL";
            if(Grade.StartsWith("NEAR"))return "NEAR";
            if(Grade.StartsWith("ERROR"))return "ERROR";
            return Grade;
        }
    }

    internal sealed class Chart {
        public const double MatchWindow = 0.150;
        public static readonly string[] Lanes = { "BT-A","BT-B","BT-C","BT-D","FX-L","FX-R","VOL-L","VOL-R" };
        public readonly List<Note> Notes;
        readonly double[] maxEnd;
        public readonly string Title;
        public readonly double Duration;
        public readonly bool Replay;
        public bool Estimated;
        public string AutoTiming="";
        public string PracticeSound="";
        public TempoMap Tempo;
        public TempoMap Scroll;
        public double ReferenceBpm;
        public double[] Measures=new double[0];
        public int SongId;
        public string Difficulty="";
        public double HiSpeed=3,FixedLane,EndOfTake=0;
        public int SpeedMode=-1;
        public string SpeedOrigin="";
        public double SpeedValue=3;
        public readonly List<KeyPoint> Keys=new List<KeyPoint>();
        public readonly List<KeyAction> Actions=new List<KeyAction>();
        readonly Note[] heldNotes=new Note[6];
        readonly HashSet<Note> consumed=new HashSet<Note>();
        public void RecordKeys(double t,int next,bool baseline,bool judgeChips=false){
            if(!(t>=-86400 && t<=86400) || next<0 || next>63 || Keys.Count>0 && t<Keys[Keys.Count-1].Time)
                throw new FormatException("按键记录时间或状态无效。");
            int old=Keys.Count==0?0:Keys[Keys.Count-1].Mask;
            if(old==next && !baseline)return;
            Keys.Add(new KeyPoint{Time=t,Mask=next,Baseline=baseline});
            if(baseline){Array.Clear(heldNotes,0,6);return;}
            for(int lane=0;lane<6;lane++){
                int bit=1<<lane;if(((old^next)&bit)==0)continue;
                var a=new KeyAction{Time=t,Lane=lane,Down=(next&bit)!=0};
                var hold=heldNotes[lane];
                if(a.Down){
                    if(AutoTiming=="scene"){a.Label="按下";Actions.Add(a);continue;}
                    var near=Visible(t-MatchWindow,t+MatchWindow).Where(n=>n.Lane<6 && !n.Tick && !n.Segment).ToArray();
                    var target=near.Where(n=>n.Lane==lane && !consumed.Contains(n) && Math.Abs(t-n.Time)<=MatchWindow)
                        .OrderBy(n=>Math.Abs(t-n.Time)).FirstOrDefault();
                    if(target!=null){
                        consumed.Add(target);a.TargetTime=target.Time;a.Label=target.Chip?"短键":"长条头";
                        if(judgeChips && target.Chip && t>=0){
                            target.Hit=t;target.Offset=(t-target.Time)*1000;target.Grade="估算";
                        }
                        if(target.Chip && target.Feedback(false)!="" && target.Offset.HasValue){
                            a.TimingOffset=target.Offset;a.Label+=" "+TimingLabel(target.Offset.Value);
                        }
                        if(!target.Chip)heldNotes[lane]=target;
                    }else if((hold=near.FirstOrDefault(n=>n.Lane==lane && n.Time<=t && t<n.End))!=null){
                        a.Label="长条中途按下";a.Marker="中途按下";a.Problem=true;heldNotes[lane]=hold;
                    }else{
                        var other=near.Where(n=>n.Lane!=lane && !consumed.Contains(n) && Math.Abs(t-n.Time)<=MatchWindow)
                            .OrderBy(n=>Math.Abs(t-n.Time)).FirstOrDefault();
                        a.Marker=other==null?"多按":"疑似错轨";
                        a.Label=other==null?"空按 / 多按":"疑似错轨 · 邻近 "+Lanes[other.Lane];a.Problem=true;
                    }
                }else if(hold!=null){
                    double delta=t-hold.End;a.TargetTime=hold.End;a.Problem=delta<-.001;if(a.Problem)a.Marker="早松";
                    a.Label=a.Problem?"长条早松":"长条松开";heldNotes[lane]=null;
                }else a.Label="松开";
                Actions.Add(a);
            }
        }
        int KeysThrough(double t){
            int lo=0,hi=Keys.Count;while(lo<hi){int m=(lo+hi)/2;if(Keys[m].Time<=t)lo=m+1;else hi=m;}
            return lo;
        }
        public bool MissedHead(Note n,double recordedThrough){
            return !n.Hit.HasValue && AutoTiming!="scene" && Keys.Count>0 && n.Lane<6 && !n.Tick && !n.Segment && n.Time>=Keys[0].Time &&
                n.Time+MatchWindow<=recordedThrough && !consumed.Contains(n);
        }
        public int MaskAt(double t){
            int index=KeysThrough(t);
            return index==0 || EndOfTake>0 && t>EndOfTake?0:Keys[index-1].Mask;
        }
        public KeySpan[] PressesBetween(double start,double end){
            if(Keys.Count==0 || end<start)return new KeySpan[0];
            if(EndOfTake>0)end=Math.Min(end,EndOfTake);
            if(start>end)return new KeySpan[0];
            int first=KeysThrough(start-0.0000001);
            int mask=first==0?0:Keys[first-1].Mask;
            var starts=Enumerable.Repeat(start,6).ToArray();
            var pressed=new bool[6];var spans=new List<KeySpan>();
            for(int index=first;index<Keys.Count && Keys[index].Time<=end;index++){
                var k=Keys[index];
                for(int lane=0;lane<6;lane++){
                    int bit=1<<lane;
                    if(!k.Baseline && ((mask^k.Mask)&bit)==0)continue;
                    if((mask&bit)!=0)spans.Add(new KeySpan{Lane=lane,Start=starts[lane],End=k.Time,Press=pressed[lane],Release=!k.Baseline});
                    starts[lane]=k.Time;pressed[lane]=!k.Baseline;
                }
                mask=k.Mask;
            }
            for(int lane=0;lane<6;lane++)if((mask&(1<<lane))!=0)
                spans.Add(new KeySpan{Lane=lane,Start=starts[lane],End=end,Press=pressed[lane]});
            return spans.ToArray();
        }
        public IEnumerable<KeyAction> ActionsBetween(double start,double end){
            int lo=0,hi=Actions.Count;while(lo<hi){int m=(lo+hi)/2;if(Actions[m].Time<start)lo=m+1;else hi=m;}
            for(int i=lo;i<Actions.Count && Actions[i].Time<=end;i++)yield return Actions[i];
        }
        public KeyAction[] RecentActions(double t,int limit){
            int lo=0,hi=Actions.Count;while(lo<hi){int m=(lo+hi)/2;if(Actions[m].Time<=t)lo=m+1;else hi=m;}
            var items=new List<KeyAction>();for(int i=lo-1;i>=0 && items.Count<limit && Actions[i].Time>=t-1.5;i--)items.Add(Actions[i]);
            return items.ToArray();
        }
        public readonly List<KnobSample> KnobTrace=new List<KnobSample>();
        public void RecordKnobs(double time,Knobs state) {
            if(!(time>=-86400 && time<=86400))throw new FormatException("旋钮记录时间无效。");
            int count=KnobTrace.Count;
            if(count>0){
                if(time<KnobTrace[count-1].Time)throw new FormatException("旋钮记录的时间顺序无效。");
                if(KnobTrace[count-1].State.Same(state))return;
            }
            KnobTrace.Add(new KnobSample{Time=time,State=state});
        }
        internal int KnobsThrough(double time) {
            int lo=0,hi=KnobTrace.Count;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(KnobTrace[mid].Time<=time)lo=mid+1;else hi=mid;}
            return lo;
        }
        public Knobs KnobsAt(double time) {
            int i=KnobsThrough(time);return i==0?new Knobs():KnobTrace[i-1].State;
        }
        LaserJudgment laserJudgment;
        public IEnumerable<LaserMiss> LaserMisses(double start,double end,double through){
            if(AutoTiming=="scene")return Enumerable.Empty<LaserMiss>();
            if(laserJudgment==null)laserJudgment=new LaserJudgment(this);
            return laserJudgment.Misses(start,end,through);
        }
        public double KnobRecordingEnd {get{return EndOfTake>0?EndOfTake:KnobTrace.Count==0?0:KnobTrace[KnobTrace.Count-1].Time;}}
        public Chart(string title, List<Note> notes, bool replay) {
            if (notes.Count == 0) throw new FormatException("文件中没有可显示的音符。");
            if(notes.Any(n=>!(n.Time>=0 && n.End>=n.Time && n.End<=86400)
                || (n.Hit.HasValue && !(n.Hit>=0 && n.Hit<=86400))
                || (n.Offset.HasValue && !(Math.Abs(n.Offset.Value)<=60000))
                || !(Math.Abs(n.X)<=10 && Math.Abs(n.EndX)<=10) || n.Grade.Length>128))
                throw new FormatException("记录中的时间、位置或判定值超出范围。");
            Title = title; Replay = replay;
            Notes = notes.OrderBy(n => n.Time).ThenBy(n => n.Lane).ToList();
            maxEnd = new double[Notes.Count];
            for (int i = 0; i < Notes.Count; i++) maxEnd[i] = Math.Max(i == 0 ? 0 : maxEnd[i-1], Notes[i].End);
            Duration = Notes.Max(n => Math.Max(n.End, n.Hit.GetValueOrDefault())) + 1.2;
        }
        public IEnumerable<Note> Visible(double start, double end) {
            int lo = 0, hi = Notes.Count;
            while (lo < hi) { int m = (lo + hi) / 2; if (maxEnd[m] < start) lo = m+1; else hi = m; }
            for (int i = lo; i < Notes.Count && Notes[i].Time <= end; i++)
                if (Notes[i].End >= start) yield return Notes[i];
        }
        public double ReviewStart {get{
            var down=Actions.FirstOrDefault(a=>a.Down);
            var turn=KnobTrace.FirstOrDefault(k=>k.State.Left.Direction!=0 || k.State.Right.Direction!=0);
            var hit=Notes.FirstOrDefault(n=>n.Hit.HasValue);
            double first=down!=null?down.Time:hit!=null?hit.Time:0;
            if(turn.State.Left.Direction!=0 || turn.State.Right.Direction!=0)first=down==null && hit==null?turn.Time:Math.Min(first,turn.Time);
            return Math.Max(Keys.Count==0?0:Math.Min(0,Keys[0].Time),first-.25);
        }}
        public Chart CopyForInput() {
            return new Chart(Title,Notes.Select(n=>new Note{Lane=n.Lane,Time=n.Time,End=n.End,X=n.X,EndX=n.EndX,
                Segment=n.Segment,Tick=n.Tick}).ToList(),false){Estimated=true,Tempo=Tempo,Scroll=Scroll,ReferenceBpm=ReferenceBpm,SongId=SongId,Difficulty=Difficulty,HiSpeed=HiSpeed,FixedLane=FixedLane,SpeedMode=SpeedMode,SpeedValue=SpeedValue};
        }
        int missCursor;
        public void MarkMisses(double now){
            if(AutoTiming=="scene")return;
            while(missCursor<Notes.Count && Notes[missCursor].Time+MatchWindow<now){
                var n=Notes[missCursor++];
                if(n.Chip && !n.Hit.HasValue){n.Hit=n.Time+MatchWindow;n.Grade="ERROR (MISS)";}
            }
        }
        public Knobs TargetKnobsAt(double now){
            var knobs=new Knobs();
            foreach(var n in Visible(now-.12,now)){
                if(!n.Segment || n.End>n.Time && n.End<now)continue;
                double part=n.End==n.Time?1:Math.Min(1,(now-n.Time)/(n.End-n.Time));
                var state=new KnobState((float)Math.Max(0,Math.Min(1,n.X+(n.EndX-n.X)*part)),Math.Sign(n.EndX-n.X));
                if(n.Lane==6)knobs.Left=state;else knobs.Right=state;
            }
            return knobs;
        }
        public static string TimingLabel(double ms){
            if(Math.Abs(ms)<.5)return "0ms";
            return (ms<0?"早":"晚")+Math.Abs(ms).ToString("0",CultureInfo.InvariantCulture)+"ms";
        }
        public static string Clock(double sec) { return (sec<0?"−":"")+TimeSpan.FromSeconds(Math.Abs(sec)).ToString(@"mm\:ss\.f"); }
        public static Chart Demo() {
            var notes = new List<Note>();
            int[] order = {0,2,4,1,3,5,2,0,1,5,3,4,1,2,0,3};
            int[] offsets = {-9,13,-27,7,34,-4,2,-17,0,19,-8,5,14,-48,9,25};
            for (int i=0;i<80;i++) {
                double t = 0.9 + i*0.27; int d=offsets[i%offsets.Length]; bool miss = i==5 || i%29==18;
                var n=new Note {Lane=order[i%order.Length],Time=t,End=t,Hit=miss?t+0.14:t+d/1000.0,
                    Offset=miss?(double?)null:d,Grade=miss?"MISS":Math.Abs(d)>1000.0/24?"NEAR":Math.Abs(d)>1000.0/48?"CRIT":"S-CRIT"};
                notes.Add(n);
                if(i%16==4) notes.Add(new Note {Lane=0,Time=t+0.01,End=t+0.76});
                if(i%8==1) notes.Add(new Note {Lane=(i%16==1?6:7),Time=t,End=t+0.91,Segment=true,
                    X=(i%16==1?0.08f:0.92f),EndX=(i%16==1?0.63f:0.37f)});
            }
            var chart=new Chart("示例谱面",notes,true){Tempo=new TempoMap(new TempoPoint{Bpm=60/.54})};
            var edges=new List<KeyAction>();
            edges.Add(new KeyAction{Lane=3,Time=1.55,Down=true});
            edges.Add(new KeyAction{Lane=3,Time=1.61});
            foreach(var n in chart.Notes.Where(n=>n.Lane<6 && (n.Offset.HasValue || n.End>n.Time))){
                double down=n.Hit??n.Time;
                edges.Add(new KeyAction{Lane=n.Lane,Time=down,Down=true});
                edges.Add(new KeyAction{Lane=n.Lane,Time=n.End>n.Time?n.End:down+.07});
            }
            chart.RecordKeys(0,0,true);int mask=0;
            foreach(var e in edges.OrderBy(e=>e.Time)){
                mask=e.Down?mask|(1<<e.Lane):mask&~(1<<e.Lane);
                chart.RecordKeys(e.Time,mask,false);
            }
            chart.EndOfTake=chart.Duration;
            var knobs=new Knobs{Left=new KnobState(.08f,0),Right=new KnobState(.92f,0)};
            chart.RecordKnobs(0,knobs);
            bool lateTurn=true;
            foreach(var slide in chart.Notes.Where(n=>n.Segment)){
                for(int step=0;step<=36;step++){
                    if(lateTurn && step<12)continue;
                    float progress=step/36f;
                    var state=new KnobState(slide.X+(slide.EndX-slide.X)*progress,step==36?0:Math.Sign(slide.EndX-slide.X));
                    if(slide.Lane==6)knobs.Left=state;else knobs.Right=state;
                    chart.RecordKnobs(slide.Time+(slide.End-slide.Time)*progress,knobs);
                }
                lateTurn=false;
            }
            return chart;
        }
    }
}
