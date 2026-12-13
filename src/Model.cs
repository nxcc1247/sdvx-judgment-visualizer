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
        internal int ExportOrder=-1;
        public double TickBeats {get;set;} // Optional VOX judgement spacing for a chart preview.
        public float X, EndX;
        public bool Segment, Tick;
        public bool Wide; // a VOX laser drawn across twice the usual range
        public double? Hit, Offset;
        public string Grade = "";
        public bool Chip { get { return Lane < 6 && !Tick && !Segment && End == Time; } }
        internal string NearTimingText(bool word=true,bool milliseconds=true){
            if(!Offset.HasValue || double.IsNaN(Offset.Value) || double.IsInfinity(Offset.Value))return "";
            double ms=Offset.Value;
            string direction="";
            if(word){
                if(ms<0 || ms==0 && Grade.Contains("EARLY"))direction="EARLY";
                else if(ms>0 || ms==0 && Grade.Contains("LATE"))direction="LATE";
            }
            if(!milliseconds)return direction;
            string sign=ms<0?"-":ms>0?"+":"";
            return (direction.Length>0?direction+" ":"")+sign+Math.Abs(ms).ToString("0",CultureInfo.InvariantCulture)+"ms";
        }
        public string Feedback(bool strict){
            string grade=DisplayGrade(strict);
            if(grade=="NEAR")return "NEAR";
            if(strict && Chip && grade=="CRITICAL")return grade;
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

    // The game timestamps these in the same tick domain as the chart, independent of visual scroll speed.
    internal struct StageCue {
        public double Time {get;set;}
        public string Kind {get;set;}
        public string Value {get;set;}
        public string Channel {get;set;}
        internal LaneCamera.Ramp Move {get;set;}
        internal static bool Valid(string s){
            return !string.IsNullOrEmpty(s) && s.Length<=64 && s.All(c=>c=='_' || c=='-' || c>='0' && c<='9' ||
                c>='A' && c<='Z' || c>='a' && c<='z');
        }
    }
    internal sealed class Chart {
        internal StageCue[] Stage=new StageCue[0];
        internal int Background=-1;
        public const double MatchWindow = 0.150;
        public static readonly string[] Lanes = { "BT-A","BT-B","BT-C","BT-D","FX-L","FX-R","VOL-L","VOL-R" };
        public readonly List<Note> Notes;
        readonly double[] maxEnd;
        public readonly string Title;
        public readonly double Duration;
        public readonly bool Replay;
        public bool Estimated;
        // Notes are sorted by chart time and include hold and laser heads as well as chips.
        internal double PlaybackStart {get{return (Replay || Estimated) && Notes.Count>0?Notes[0].Time-4:0;}}
        public string AutoTiming="",VoxHash="";
        public string PracticeSound="";
        public TempoMap Tempo;
        public TempoMap Scroll;
        public double ReferenceBpm;
        public double[] Measures=new double[0];
        internal int? CatalogChain {get;set;}
        ReplayChain replayChain;
        internal ReplayChain ReplayChain {get{return replayChain??(replayChain=new ReplayChain(this));}}
        PreviewChain previewChain;
        internal PreviewChain PreviewChain {get{return previewChain??(previewChain=new PreviewChain(this));}}
        LaneCamera camera;
        internal LaneCamera StoredCamera {get{return camera;}}
        // VOX charts carry their own camera; any other chart still rolls with its lasers.
        internal LaneCamera Camera {
            get{
                if(camera==null)camera=new LaneCamera();
                camera.EnsureRoll(Notes,Tempo);
                return camera;
            }
            set{camera=value;}
        }
        public int SongId;
        public string Difficulty="";
        public double HiSpeed=3,FixedLane,EndOfTake=0;
        public int SpeedMode=-1;
        public string SpeedOrigin="";
        public double SpeedValue=3;
        // Holds that meet end to end on a button lane are one hold in the game; the rows only change its effect. Each group
        // lists the parts of one physical hold in order.
        internal IEnumerable<Note[]> PhysicalHolds(){
            foreach(var lane in Notes.Where(n=>n.Lane<6 && !n.Segment && !n.Tick && !n.Chip).GroupBy(n=>n.Lane)){
                var holds=lane.ToArray();
                for(int first=0;first<holds.Length;){
                    int end=first+1;
                    while(end<holds.Length && holds[end].Time==holds[end-1].End)end++;
                    var group=new Note[end-first];Array.Copy(holds,first,group,0,group.Length);
                    yield return group;
                    first=end;
                }
            }
        }
        Dictionary<Note,Note[]> holdGroups;
        // The physical hold that a hold part belongs to; any other note stands alone.
        internal Note[] PhysicalHold(Note n){
            if(holdGroups==null){
                holdGroups=new Dictionary<Note,Note[]>();
                foreach(var group in PhysicalHolds())foreach(var part in group)holdGroups[part]=group;
            }
            Note[] found;return holdGroups.TryGetValue(n,out found)?found:new[]{n};
        }
        // A later part of a physical hold: it has no head of its own to press or to miss.
        internal bool ContinuesHold(Note n){var group=PhysicalHold(n);return group.Length>1 && group[0]!=n;}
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
                    // A later part of a physical hold has no head; pressing near it resumes the hold below.
                    var target=near.Where(n=>n.Lane==lane && !consumed.Contains(n) && !ContinuesHold(n) && Math.Abs(t-n.Time)<=MatchWindow)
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
                        var other=near.Where(n=>n.Lane!=lane && !consumed.Contains(n) && !ContinuesHold(n) && Math.Abs(t-n.Time)<=MatchWindow)
                            .OrderBy(n=>Math.Abs(t-n.Time)).FirstOrDefault();
                        a.Marker="多按";a.Problem=true;
                        a.Label=other==null?"空按 / 多按":"多按 · 邻近 "+Lanes[other.Lane];
                    }
                }else if(hold!=null){
                    // The game judges a hold by its ticks and leaves the last one or two of a long hold unjudged, so letting
                    // go after the last judged tick misses nothing. The target stays the end of the whole physical hold.
                    var whole=PhysicalHold(hold);
                    double? last=PreviewChain.LastJudgedTick(this,whole);
                    a.TargetTime=whole[whole.Length-1].End;a.Problem=last.HasValue && t<last.Value-.001;if(a.Problem)a.Marker="早松";
                    a.Label=a.Problem?"长条早松":"长条松开";heldNotes[lane]=null;
                }else a.Label="松开";
                Actions.Add(a);
            }
        }
        int KeysThrough(double t){
            int lo=0,hi=Keys.Count;while(lo<hi){int m=(lo+hi)/2;if(Keys[m].Time<=t)lo=m+1;else hi=m;}
            return lo;
        }
        // Only a chip or the first part of a physical hold has a head that can be missed.
        public bool MissedHead(Note n,double recordedThrough){
            return !n.Hit.HasValue && AutoTiming!="game" && AutoTiming!="scene" && Keys.Count>0 && n.Lane<6 && !n.Tick && !n.Segment && n.Time>=Keys[0].Time &&
                n.Time+MatchWindow<=recordedThrough && !consumed.Contains(n) && !ContinuesHold(n);
        }
        internal bool MissedButton(Note n,double recordedThrough){
            if(n.Lane>=6 || n.Tick || n.Segment || ContinuesHold(n))return false;
            if(Replay && !Estimated){
                if(n.Chip)return n.Hit.HasValue && n.DisplayGrade(false)=="ERROR (MISS)";
                // VOX hold geometry uses doubles; the game's tick timestamps are floats.
                // A later dropped tick is not a missed press at the head.
                return Visible(n.Time-.001,n.Time+.001).Any(t=>t.Tick && t.Lane==n.Lane &&
                    Math.Abs(t.Time-n.Time)<=.001 && t.Hit.HasValue && t.DisplayGrade(false)=="ERROR (MISS)");
            }
            if(AutoTiming=="scene" || Keys.Count==0 || n.Time<Keys[0].Time || n.Time+MatchWindow>recordedThrough ||
                consumed.Contains(n) || (!n.Chip && (MaskAt(n.Time)&(1<<n.Lane))!=0))return false;
            return !n.Hit.HasValue || n.DisplayGrade(false)=="ERROR (MISS)";
        }
        double[][] previewKeyEdges;
        // Alternating press/release times for the visual controller. Shorten a chip
        // flash before the next head on its lane so rapid repeats remain distinct.
        double[][] BuildPreviewKeyEdges(){
            var edges=new double[6][];
            foreach(var lane in Notes.Where(n=>n.Lane>=0 && n.Lane<6 && !n.Segment && !n.Tick).GroupBy(n=>n.Lane)){
                var heads=lane.GroupBy(n=>n.Time).Select(g=>new {Start=g.Key,End=g.Max(n=>n.End)}).ToArray();
                var times=new List<double>();
                for(int i=0;i<heads.Length;i++){
                    double start=heads[i].Start,end=heads[i].End;
                    if(end==start){
                        double pulse=i+1<heads.Length?Math.Min(.06,(heads[i+1].Start-start)*.6):.06;
                        end=start+pulse;
                    }
                    int last=times.Count-1;
                    if(last>=0 && times[last]>=start)times[last]=Math.Max(times[last],end);
                    else{times.Add(start);times.Add(end);}
                }
                edges[lane.Key]=times.ToArray();
            }
            return edges;
        }
        internal int PreviewMaskAt(double time){
            if(previewKeyEdges==null)previewKeyEdges=BuildPreviewKeyEdges();
            int mask=0;
            for(int lane=0;lane<previewKeyEdges.Length;lane++){
                var edges=previewKeyEdges[lane];if(edges==null)continue;
                int i=Array.BinarySearch(edges,time);
                int through=i<0?~i:i+1;
                if((through&1)!=0)mask|=1<<lane;
            }
            return mask;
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
        internal LaserJudgment LaserJudge {get{return laserJudgment??(laserJudgment=new LaserJudgment(this));}}
        public IEnumerable<LaserMiss> LaserMisses(double start,double end,double through){
            if(AutoTiming=="scene")return Enumerable.Empty<LaserMiss>();
            return LaserJudge.Misses(start,end,through);
        }
        public double KnobRecordingEnd {get{return EndOfTake>0?EndOfTake:KnobTrace.Count==0?0:KnobTrace[KnobTrace.Count-1].Time;}}
        internal static readonly Chart Empty=new Chart();
        private Chart(){Title="尚未选择谱面";Notes=new List<Note>();maxEnd=new double[0];}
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
        internal bool RestoreCameraFrom(Chart source){
            if(VoxHash!=""){
                if(!string.Equals(VoxHash,source.VoxHash,StringComparison.OrdinalIgnoreCase))return false;
            }else{
                // Older takes lack a VOX fingerprint. Match the recorded lanes, endpoints and times
                // before borrowing camera settings. Game judgement ticks are independent of the geometry.
                var recorded=Notes.Where(n=>!n.Tick).OrderBy(n=>n.Lane).ToArray();
                var installed=source.Notes.Where(n=>!n.Tick).OrderBy(n=>n.Lane).ToArray();
                if(recorded.Length==0 || recorded.Length!=installed.Length)return false;
                for(int i=0;i<recorded.Length;i++){
                    var a=recorded[i];var b=installed[i];
                    if(a.Lane!=b.Lane || a.Chip!=b.Chip || a.Segment!=b.Segment ||
                        Math.Abs(a.Time-b.Time)>.002 || Math.Abs(a.End-b.End)>.002 ||
                        a.X!=b.X || a.EndX!=b.EndX)return false;
                }
                for(int i=0;i<recorded.Length;i++)recorded[i].Wide=installed[i].Wide;
            }
            Camera=source.Camera;Stage=source.Stage;
            return true;
        }
        public Chart CopyForInput() {
            return new Chart(Title,Notes.Select(n=>new Note{Lane=n.Lane,Time=n.Time,End=n.End,X=n.X,EndX=n.EndX,
                Segment=n.Segment,Tick=n.Tick,Wide=n.Wide,TickBeats=n.TickBeats}).ToList(),false){Estimated=true,camera=camera,Stage=Stage,Background=Background,VoxHash=VoxHash,Measures=Measures,CatalogChain=CatalogChain,Tempo=Tempo,Scroll=Scroll,ReferenceBpm=ReferenceBpm,SongId=SongId,Difficulty=Difficulty,HiSpeed=HiSpeed,FixedLane=FixedLane,SpeedMode=SpeedMode,SpeedValue=SpeedValue};
        }
        int missCursor;
        public void MarkMisses(double now){
            if(AutoTiming=="scene")return;
            while(missCursor<Notes.Count && Notes[missCursor].Time+MatchWindow<now){
                var n=Notes[missCursor++];
                if(n.Chip && !n.Hit.HasValue){n.Hit=n.Time+MatchWindow;n.Grade="ERROR (MISS)";}
            }
        }
        public Knobs TargetKnobsAt(double now){return TargetKnobsAt(Visible(now-.12,now),Tempo,now);}
        internal static Knobs TargetKnobsAt(IEnumerable<Note> notes,TempoMap tempo,double now){
            Note left,right;ActiveLasers(notes,now,out left,out right);
            return new Knobs{Left=TargetKnob(left,tempo,now),Right=TargetKnob(right,tempo,now)};
        }
        // The laser segment each knob follows at now; a slam stays current for 0.12 s so its cursor is seen.
        internal static void ActiveLasers(IEnumerable<Note> notes,double now,out Note left,out Note right){
            left=right=null;
            foreach(var n in notes){
                if(!n.Segment || n.Time>now || (n.Time==n.End?n.End<now-.12:n.End<now))continue;
                if(n.Lane==6)left=n;else right=n;
            }
        }
        static KnobState TargetKnob(Note n,TempoMap tempo,double now){
            if(n==null)return new KnobState();
            float x=PreviewHighway.PositionAt(tempo,n,now,n.EndX);
            return new KnobState(Math.Max(0,Math.Min(1,x)),Math.Sign(n.EndX-n.X));
        }
        public static string TimingLabel(double ms){
            if(Math.Abs(ms)<.5)return "0ms";
            return (ms<0?"早":"晚")+Math.Abs(ms).ToString("0",CultureInfo.InvariantCulture)+"ms";
        }
        public static string Clock(double sec) { return (sec<0?"−":"")+TimeSpan.FromSeconds(Math.Abs(sec)).ToString(@"mm\:ss\.f"); }
    }
}
