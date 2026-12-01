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
        public readonly List<KnobSample> KnobTrace=new List<KnobSample>();
        public void RecordKnobs(double time,Knobs state) {
            if(!(time>=0 && time<=86400))throw new FormatException("旋钮记录时间无效。");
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
                Segment=n.Segment,Tick=n.Tick}).ToList(),false){Estimated=true};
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
        public static string Clock(double sec) { return TimeSpan.FromSeconds(Math.Max(0,sec)).ToString(@"mm\:ss\.f"); }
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
            var chart=new Chart("示例谱面",notes,true);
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
