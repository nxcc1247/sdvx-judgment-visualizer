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
        public TempoMap(params TempoPoint[] points){
            if(points.Length==0 || points[0].Time!=0)throw new FormatException("缺少起始 BPM。");
            for(int i=0;i<points.Length;i++){
                if(!(points[i].Bpm>0 && points[i].Bpm<=10000 && points[i].Time>=0 && points[i].Time<=86400) ||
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
        public double TimeAt(double beat){var p=Find(beat,true);return p.Time+(beat-p.Beat)*60/p.Bpm;}
    }
    internal struct KeyPoint {public double Time;public int Mask;public bool Baseline;}
    internal sealed class KeyAction {
        public double Time;public int Lane;public bool Down,Problem;public string Label;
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
        public string ShortGrade { get { return Grade.Replace(" (EARLY)","").Replace(" (LATE)","").Replace(" (HOLD/LASER)","")
            .Replace("ERROR (MISS)","MISS").Replace("CRITICAL","CRIT"); } }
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
        public TempoMap Tempo;
        public int SongId;
        public string Difficulty="";
        public double HiSpeed=3,FixedLane,EndOfTake=0;
        public int SpeedMode=-1;
        public double SpeedValue=3;
        public readonly List<KeyPoint> Keys=new List<KeyPoint>();
        public readonly List<KeyAction> Actions=new List<KeyAction>();
        readonly Note[] heldNotes=new Note[6];
        readonly HashSet<Note> consumed=new HashSet<Note>();
        public void RecordKeys(double t,int next,bool baseline){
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
                    var near=Visible(t-MatchWindow,t+MatchWindow).Where(n=>n.Lane<6 && !n.Tick && !n.Segment).ToArray();
                    var target=near.Where(n=>n.Lane==lane && !consumed.Contains(n) && Math.Abs(t-n.Time)<=MatchWindow)
                        .OrderBy(n=>Math.Abs(t-n.Time)).FirstOrDefault();
                    if(target!=null){
                        consumed.Add(target);a.Label=(target.Chip?"短键 ":"长条头 ")+Ms((t-target.Time)*1000);
                        if(!target.Chip)heldNotes[lane]=target;
                    }else if((hold=near.FirstOrDefault(n=>n.Lane==lane && n.Time<=t && t<n.End))!=null){
                        a.Label="长条中途按下";a.Problem=true;heldNotes[lane]=hold;
                    }else{
                        var other=near.Where(n=>n.Lane!=lane && !consumed.Contains(n) && Math.Abs(t-n.Time)<=MatchWindow)
                            .OrderBy(n=>Math.Abs(t-n.Time)).FirstOrDefault();
                        a.Label=other==null?"空按 / 多按":"疑似错轨 · 邻近 "+Lanes[other.Lane];a.Problem=true;
                    }
                }else if(hold!=null){
                    double delta=t-hold.End;a.Problem=delta<-.001;
                    a.Label=(a.Problem?"长条早松 ":"长条松开 ")+Ms(delta*1000);heldNotes[lane]=null;
                }else a.Label="松开";
                Actions.Add(a);
            }
        }
        public int MaskAt(double t){
            if(EndOfTake>0 && t>EndOfTake)return 0;
            int lo=0,hi=Keys.Count;while(lo<hi){int m=(lo+hi)/2;if(Keys[m].Time<=t)lo=m+1;else hi=m;}
            return lo==0?0:Keys[lo-1].Mask;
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
        public Knobs KnobsAt(double time) {
            int lo=0,hi=KnobTrace.Count;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(KnobTrace[mid].Time<=time)lo=mid+1;else hi=mid;}
            return lo==0?new Knobs():KnobTrace[lo-1].State;
        }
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
        public Chart CopyForInput() {
            return new Chart(Title,Notes.Select(n=>new Note{Lane=n.Lane,Time=n.Time,End=n.End,X=n.X,EndX=n.EndX,
                Segment=n.Segment,Tick=n.Tick}).ToList(),false){Estimated=true,Tempo=Tempo,SongId=SongId,Difficulty=Difficulty,HiSpeed=HiSpeed,FixedLane=FixedLane};
        }
        public Note Match(int lane, double time) {
            var note = Visible(time - MatchWindow, time + MatchWindow)
                .Where(n => n.Chip && n.Lane == lane && !n.Hit.HasValue)
                .OrderBy(n => Math.Abs(n.Time-time)).FirstOrDefault();
            if (note != null) {
                note.Hit = time; note.Offset = (time-note.Time)*1000;
                note.Grade = "估算";
            }
            return note;
        }
        public static string Ms(double value) { return value.ToString("+0;-0;0",CultureInfo.InvariantCulture) + " ms"; }
        public static string Clock(double sec) { return (sec<0?"−":"")+TimeSpan.FromSeconds(Math.Abs(sec)).ToString(@"mm\:ss\.f"); }
        public static Chart Demo() {
            var notes = new List<Note>();
            int[] order = {0,2,4,1,3,5,2,0,1,5,3,4,1,2,0,3};
            int[] offsets = {-9,13,-27,7,34,-4,2,-17,0,19,-8,5,14,-48,9,25};
            for (int i=0;i<80;i++) {
                double t = 0.9 + i*0.27; int d=offsets[i%offsets.Length]; bool miss = i%29==18;
                var n=new Note {Lane=order[i%order.Length],Time=t,End=t,Hit=miss?t+0.14:t+d/1000.0,
                    Offset=miss?(double?)null:d,Grade=miss?"MISS":Math.Abs(d)>33?"NEAR":Math.Abs(d)>16?"CRIT":"S-CRIT"};
                notes.Add(n);
                if(i%16==4) notes.Add(new Note {Lane=0,Time=t+0.01,End=t+0.76});
                if(i%8==1) notes.Add(new Note {Lane=(i%16==1?6:7),Time=t,End=t+0.91,Segment=true,
                    X=(i%16==1?0.08f:0.92f),EndX=(i%16==1?0.63f:0.37f)});
            }
            var chart=new Chart("示例谱面",notes,true){Tempo=new TempoMap(new TempoPoint{Bpm=60/.54})};
            var knobs=new Knobs{Left=new KnobState(.08f,0),Right=new KnobState(.92f,0)};
            chart.RecordKnobs(0,knobs);
            foreach(var slide in chart.Notes.Where(n=>n.Segment)){
                for(int step=0;step<=36;step++){
                    float progress=step/36f;
                    var state=new KnobState(slide.X+(slide.EndX-slide.X)*progress,step==36?0:Math.Sign(slide.EndX-slide.X));
                    if(slide.Lane==6)knobs.Left=state;else knobs.Right=state;
                    chart.RecordKnobs(slide.Time+(slide.End-slide.Time)*progress,knobs);
                }
            }
            return chart;
        }
    }
}
