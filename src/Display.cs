using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace VoltexScope {
    internal enum InputSide { Right, Left, Hidden }
    internal enum TimingRange { Off, Near, Critical, All }
    internal enum TimingPosition { Lower, Standard, Upper, UpperPlus }
    internal sealed class Frame {
        public double Time;
        public int Mask, TapMask, Corner, Monitor;
        public float ScrollSpeed=1;
        public Knobs Knobs;
        public TempoMap Tempo;
        public TempoMap Scroll;
        public double HiSpeed,FixedLane;
        public long Stamp;
        public double ClockRate=1;
        public bool Moving, Strict, KnobTargets, Review, Perspective;
        internal bool HideReplayLabels,ExScoreMain=false;
        internal TimingRange TimingWord=TimingRange.Off,TimingMs=TimingRange.Off;
        internal TimingPosition TimingPlace=TimingPosition.Standard;
        internal Note TimingAt(double now,out bool word,out bool ms){
            word=ms=false;
            if(!Review || (TimingWord==TimingRange.Off && TimingMs==TimingRange.Off))return null;
            Note latest=null;
            foreach(var n in Notes){
                if(!n.Chip || !n.Offset.HasValue || !n.Hit.HasValue || n.Hit>now || n.Hit<=now-.5)continue;
                if(latest!=null && (n.Hit<latest.Hit || n.Hit==latest.Hit && n.ExportOrder<latest.ExportOrder))continue;
                string grade=n.DisplayGrade(true);
                TimingRange range;
                if(grade=="NEAR" || grade=="ERROR")range=TimingRange.Near;
                else if(grade=="CRITICAL")range=TimingRange.Critical;
                else if(grade=="S-CRITICAL")range=TimingRange.All;
                else continue;
                bool showWord=TimingWord>=range && (n.Offset.Value!=0 || n.Grade.Contains("EARLY") || n.Grade.Contains("LATE"));
                bool showMs=TimingMs>=range;
                if(!showWord && !showMs)continue;
                latest=n;word=showWord;ms=showMs;
            }
            return latest;
        }
        // In-process playback can sample the recorded hand state on the display
        // clock, between the less frequent chart-window/IPC snapshots.
        public Chart ReplayChart {get;set;}
        internal Chart PreviewChart {get;set;}
        internal int ButtonMaskAt(double at){return ReplayChart!=null?ReplayChart.MaskAt(at):PreviewChart!=null?PreviewChart.PreviewMaskAt(at):Mask;}
        internal PreviewChain PreviewChain {get;set;}
        internal ChainTally? ChainAt(double at){
            if(Review)return ReplayChart==null?null:ReplayChart.ReplayChain.RecordedChainAt(at);
            if(PreviewChain==null)return null;
            int chain=PreviewChain.At(at);
            return new ChainTally{Chain=chain,MaxChain=chain};
        }
        public KeySpan[] Presses=new KeySpan[0];
        public KeyAction[] InputEdges=new KeyAction[0];
        public LaserMiss[] LaserMisses=new LaserMiss[0];
        internal Note[] SideLasers=new Note[0];
        internal Note[] MissedButtons=new Note[0];
        public LaserOutcome[] LaserOutcomes=new LaserOutcome[0];
        public readonly HashSet<Note> MissedHeads=new HashSet<Note>();
        public double CaptureStart,CaptureEnd;
        public bool HasKeys,Recording;
        public InputSide Side;
        public void ReadInputTrack(Chart chart,bool recording){
            Recording=recording;HasKeys=chart.Keys.Count>0;
            if(HasKeys){
                CaptureStart=chart.Keys[0].Time;
                CaptureEnd=recording?Time:chart.EndOfTake>0?chart.EndOfTake:chart.Keys[chart.Keys.Count-1].Time;
            }
            double begin=Time-Math.Max(1.5,Behind)-.15,end=Time+Ahead+.15;
            if(Review && !recording){
                if(Side!=InputSide.Hidden){
                    var lasers=chart.ReplayChain.SideLasers;
                    SideLasers=lasers.Between(begin,end).ToArray();
                    MissedButtons=Notes.Where(n=>chart.MissedButton(n,CaptureEnd)).ToArray();
                }
                LaserOutcomes=chart.ReplayChain.LasersBetween(begin,end).ToArray();
                LaserMisses=LaserOutcomes.Where(o=>!o.Hit).Select(o=>new LaserMiss{Lane=o.Lane,Time=o.Target,X=o.X,Wide=o.Wide}).ToArray();
            }else if(recording)LaserMisses=chart.LaserMisses(begin,end,Time).ToArray();
            if(!HasKeys)return;
            double from=Time-Behind-.15,to=Math.Min(CaptureEnd,Time+Ahead+.15);
            Presses=chart.PressesBetween(from,to);
            InputEdges=chart.ActionsBetween(from,to).ToArray();
            foreach(var n in Notes)if(chart.MissedHead(n,CaptureEnd))MissedHeads.Add(n);
        }
        public double ScreenTime {get{return Time+(Moving?ClockRate*Math.Min(.16,Math.Max(0,(Stopwatch.GetTimestamp()-Stamp)/(double)Stopwatch.Frequency)):0);}}
        // The straight highway, input track and overlay show eight scroll units.
        internal const double LaneUnits=8;
        // The game camera crosses the lane in 4.4 seconds divided by LANE-SPEED.
        internal const double GameLaneUnits=4.4*100/60;
        public double Units(double t,double laneUnits=LaneUnits){return FixedLane>0?t*FixedLane/60:Tempo==null?t*ScrollSpeed*laneUnits/2.6:(Scroll??Tempo).BeatAt(t)*HiSpeed;}
        public float ScrollDepth(double time,double originUnits,double laneUnits=LaneUnits){return (float)(1-(Units(time,laneUnits)-originUnits)/laneUnits);}
        internal double TimeAt(double u,double laneUnits=LaneUnits){return FixedLane>0?u*60/FixedLane:Tempo==null?u*2.6/(laneUnits*ScrollSpeed):(Scroll??Tempo).TimeAt(u/HiSpeed);}
        internal double AheadFor(double laneUnits){return TimeAt(Units(Time,laneUnits)+laneUnits,laneUnits)-Time;}
        public double Ahead {get{return AheadFor(LaneUnits);}}
        public double Behind {get{return Time-TimeAt(Units(Time)-LaneUnits*.55/2.6);}}
        public string Source="", Latest="";
        public bool LatestIsNear;
        public List<Note> Notes=new List<Note>();
        Note[] objects,lasers;
        public Note[] Objects {get{return objects??(objects=Notes.Where(n=>!n.Segment).OrderBy(n=>n.Lane==4 || n.Lane==5?0:1).ToArray());}}
        public Note[] Lasers {get{return lasers??(lasers=Notes.Where(n=>n.Segment).ToArray());}}
        public KeyAction[] KeyActions=new KeyAction[0];
        public byte[] Encode() {
            using(var ms=new MemoryStream()) using(var b=new BinaryWriter(ms)) {
                b.Write(1); b.Write(Time); b.Write(Mask); b.Write(Corner); b.Write(Monitor); b.Write(Source); b.Write(Latest);
                b.Write(Notes.Count);
                foreach(var n in Notes) {
                    b.Write(n.Lane); b.Write(n.Time); b.Write(n.End); b.Write(n.X); b.Write(n.EndX);
                    b.Write(n.Segment); b.Write(n.Tick); b.Write(n.Hit ?? double.NaN);
                    b.Write(n.Offset ?? double.NaN); b.Write(n.Grade);
                }
                // Append the display options so the original overlay can still read the note list.
                b.Write(ScrollSpeed);WriteKnob(b,Knobs.Left);WriteKnob(b,Knobs.Right);
                b.Write(Stamp);b.Write(Moving);b.Write(HiSpeed);b.Write(FixedLane);
                b.Write(Tempo==null?0:Tempo.Points.Length);
                if(Tempo!=null)foreach(var p in Tempo.Points){b.Write(p.Time);b.Write(p.Bpm);}
                b.Write(KeyActions.Length);foreach(var a in KeyActions){b.Write(a.Time);b.Write((byte)a.Lane);b.Write(a.Down);b.Write(a.Problem);}
                b.Write(Strict);b.Write(KnobTargets);b.Write(Review);b.Write(Presses.Length);
                foreach(var k in Presses){b.Write((byte)k.Lane);b.Write(k.Start);b.Write(k.End);b.Write(k.Press);b.Write(k.Release);}
                b.Write(TapMask);
                b.Write(HasKeys);b.Write(Recording);b.Write(CaptureStart);b.Write(CaptureEnd);
                foreach(var n in Notes)b.Write(MissedHeads.Contains(n));
                b.Write(InputEdges.Length);
                foreach(var a in InputEdges){
                    b.Write(a.Time);b.Write((byte)a.Lane);b.Write(a.Down);b.Write(a.Problem);
                    b.Write(a.TargetTime??double.NaN);b.Write(a.Marker??"");
                }
                b.Write((byte)Side);
                b.Write(LaserMisses.Length);
                foreach(var m in LaserMisses){b.Write((byte)m.Lane);b.Write(m.Time);b.Write(m.X);}
                foreach(var a in InputEdges)b.Write(a.TimingOffset??double.NaN);
                b.Write(Perspective);b.Write(ClockRate);
                // Legacy readers expect a positive scroll map before any optional trailing data.
                if(Scroll==null && LaserOutcomes.Length==0 && !HideReplayLabels && !LatestIsNear)return ms.ToArray();
                var rates=Scroll!=null?Scroll.Points:Tempo!=null?Tempo.Points:new[]{new TempoPoint{Bpm=120}};
                b.Write(rates.Length);
                foreach(var p in rates){b.Write(p.Time);b.Write(p.Bpm);}
                b.Write(Scroll!=null);
                b.Write(LaserOutcomes.Length);
                foreach(var o in LaserOutcomes){b.Write((byte)o.Lane);b.Write(o.Time);b.Write(o.Hit);}
                b.Write(HideReplayLabels);
                if(LatestIsNear)b.Write(true);
                return ms.ToArray();
            }
        }
        public static Frame Decode(byte[] bytes) {
            using(var b=new BinaryReader(new MemoryStream(bytes))) {
                if(b.ReadInt32()!=1)throw new InvalidDataException();
                var f=new Frame {Time=b.ReadDouble(),Mask=b.ReadInt32(),Corner=b.ReadInt32(),Monitor=b.ReadInt32(),
                                 Source=b.ReadString(),Latest=b.ReadString()};
                int count=b.ReadInt32(); if(count<0 || count>4096)throw new InvalidDataException();
                for(int i=0;i<count;i++){
                    var n=new Note{Lane=b.ReadInt32(),Time=b.ReadDouble(),End=b.ReadDouble(),X=b.ReadSingle(),EndX=b.ReadSingle(),
                                   Segment=b.ReadBoolean(),Tick=b.ReadBoolean()};
                    double h=b.ReadDouble(),d=b.ReadDouble(); n.Grade=b.ReadString();
                    if(!double.IsNaN(h))n.Hit=h; if(!double.IsNaN(d))n.Offset=d; f.Notes.Add(n);
                }
                if(b.BaseStream.Position<b.BaseStream.Length){
                    f.ScrollSpeed=b.ReadSingle();
                    if(!(f.ScrollSpeed>=.5f && f.ScrollSpeed<=4))throw new InvalidDataException();
                    f.Knobs=new Knobs{Left=ReadKnob(b),Right=ReadKnob(b)};
                    if(b.BaseStream.Position<b.BaseStream.Length){
                        f.Stamp=b.ReadInt64();f.Moving=b.ReadBoolean();f.HiSpeed=b.ReadDouble();f.FixedLane=b.ReadDouble();
                        int size=b.ReadInt32();if(size<0 || size>30000)throw new InvalidDataException();
                        if(size>0){var pts=new TempoPoint[size];for(int i=0;i<size;i++)pts[i]=new TempoPoint{Time=b.ReadDouble(),Bpm=b.ReadDouble()};f.Tempo=new TempoMap(pts);}
                        if(b.BaseStream.Position<b.BaseStream.Length){int events=b.ReadInt32();if(events<0 || events>4096)throw new InvalidDataException();
                            f.KeyActions=new KeyAction[events];for(int i=0;i<events;i++)f.KeyActions[i]=new KeyAction{Time=b.ReadDouble(),Lane=b.ReadByte(),Down=b.ReadBoolean(),Problem=b.ReadBoolean()};}
                    }
                }
                if(b.BaseStream.Position<b.BaseStream.Length){f.Strict=b.ReadBoolean();f.KnobTargets=b.ReadBoolean();}
                if(b.BaseStream.Position<b.BaseStream.Length){
                    f.Review=b.ReadBoolean();int spans=b.ReadInt32();if(spans<0 || spans>(b.BaseStream.Length-b.BaseStream.Position)/19)throw new InvalidDataException();
                    f.Presses=new KeySpan[spans];
                    for(int i=0;i<spans;i++)f.Presses[i]=new KeySpan{Lane=b.ReadByte(),Start=b.ReadDouble(),End=b.ReadDouble(),Press=b.ReadBoolean(),Release=b.ReadBoolean()};
                }
                if(b.BaseStream.Position<b.BaseStream.Length)f.TapMask=b.ReadInt32();
                if(b.BaseStream.Position<b.BaseStream.Length){
                    f.HasKeys=b.ReadBoolean();f.Recording=b.ReadBoolean();f.CaptureStart=b.ReadDouble();f.CaptureEnd=b.ReadDouble();
                    foreach(var n in f.Notes)if(b.ReadBoolean())f.MissedHeads.Add(n);
                    int edges=b.ReadInt32();
                    if(edges<0 || edges>(b.BaseStream.Length-b.BaseStream.Position)/20)throw new InvalidDataException();
                    f.InputEdges=new KeyAction[edges];
                    for(int i=0;i<edges;i++){
                        var a=new KeyAction{Time=b.ReadDouble(),Lane=b.ReadByte(),Down=b.ReadBoolean(),Problem=b.ReadBoolean()};
                        double target=b.ReadDouble();if(!double.IsNaN(target))a.TargetTime=target;
                        string marker=b.ReadString();if(marker.Length>0)a.Marker=marker=="疑似错轨"?"多按":marker;
                        f.InputEdges[i]=a;
                    }
                    if(b.BaseStream.Position<b.BaseStream.Length)f.Side=(InputSide)b.ReadByte();
                    if(b.BaseStream.Position<b.BaseStream.Length){
                        int misses=b.ReadInt32();
                        if(misses<0 || misses>(b.BaseStream.Length-b.BaseStream.Position)/13)throw new InvalidDataException();
                        f.LaserMisses=new LaserMiss[misses];
                        for(int i=0;i<misses;i++)f.LaserMisses[i]=new LaserMiss{Lane=b.ReadByte(),Time=b.ReadDouble(),X=b.ReadSingle()};
                        foreach(var a in f.InputEdges){double ms=b.ReadDouble();if(!double.IsNaN(ms))a.TimingOffset=ms;}
                        if(b.BaseStream.Position<b.BaseStream.Length)f.Perspective=b.ReadBoolean();
                        if(b.BaseStream.Position<b.BaseStream.Length)f.ClockRate=b.ReadDouble();
                        if(b.BaseStream.Position<b.BaseStream.Length){
                            int size=b.ReadInt32();if(size<=0 || size>30000 || size>(b.BaseStream.Length-b.BaseStream.Position)/16)throw new InvalidDataException();
                            var rates=new TempoPoint[size];for(int i=0;i<size;i++)rates[i]=new TempoPoint{Time=b.ReadDouble(),Bpm=b.ReadDouble()};
                            f.Scroll=new TempoMap(true,rates);
                            if(b.BaseStream.Position<b.BaseStream.Length){
                                if(!b.ReadBoolean())f.Scroll=null;
                                int countLasers=b.ReadInt32();
                                if(countLasers<0 || countLasers>(b.BaseStream.Length-b.BaseStream.Position)/10)throw new InvalidDataException();
                                f.LaserOutcomes=new LaserOutcome[countLasers];
                                for(int i=0;i<countLasers;i++){
                                    int lane=b.ReadByte();if(lane!=6 && lane!=7)throw new InvalidDataException();
                                    f.LaserOutcomes[i]=new LaserOutcome{Lane=lane,Time=b.ReadDouble(),Hit=b.ReadBoolean()};
                                }
                                if(b.BaseStream.Position<b.BaseStream.Length)f.HideReplayLabels=b.ReadBoolean();
                                if(b.BaseStream.Position<b.BaseStream.Length)f.LatestIsNear=b.ReadBoolean();
                            }
                        }
                    }
                }
                return f;
            }
        }
        static void WriteKnob(BinaryWriter b,KnobState k){
            b.Write(k.Known);b.Write(k.Position??float.NaN);b.Write((sbyte)k.Direction);
        }
        static KnobState ReadKnob(BinaryReader b){
            bool known=b.ReadBoolean();float p=b.ReadSingle();int dir=b.ReadSByte();
            return known?new KnobState(float.IsNaN(p)?(float?)null:p,dir):new KnobState();
        }
    }
    // One bounded snapshot. A slow or stopped HUD can never block the producer.
    internal sealed class FrameChannel : IDisposable {
        const int Capacity=524288;
        readonly MemoryMappedFile map;
        readonly MemoryMappedViewAccessor view;
        readonly Mutex gate;
        int sequence;
        public FrameChannel(string id,bool create) {
            string name=@"Local\VoltexScope-"+id;
            map=create?MemoryMappedFile.CreateNew(name,Capacity):MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read);
            view=map.CreateViewAccessor(0,Capacity,create?MemoryMappedFileAccess.ReadWrite:MemoryMappedFileAccess.Read);
            gate=create?new Mutex(false,name+"-lock"):Mutex.OpenExisting(name+"-lock");
        }
        bool Enter() { try{return gate.WaitOne(0);} catch(AbandonedMutexException){return true;} }
        public void Write(Frame frame) {
            byte[] bytes=frame.Encode(); if(bytes.Length>Capacity-8 || !Enter())return;
            try{view.WriteArray(8,bytes,0,bytes.Length);view.Write(4,bytes.Length);view.Write(0,++sequence);}
            finally{gate.ReleaseMutex();}
        }
        public Frame Read() {
            if(!Enter())return null; byte[] bytes;
            try{
                int next=view.ReadInt32(0); if(next==sequence)return null;
                int len=view.ReadInt32(4); if(len<=0 || len>Capacity-8)return null;
                bytes=new byte[len]; view.ReadArray(8,bytes,0,len); sequence=next;
            } finally {gate.ReleaseMutex();}
            return Frame.Decode(bytes);
        }
        public void Dispose(){view.Dispose();map.Dispose();gate.Dispose();}
    }
    internal static class Palette {
        public static Color Bg=Color.FromArgb(18,23,29), Panel=Color.FromArgb(26,32,40),
            Edge=Color.FromArgb(53,64,76), Text=Color.FromArgb(230,235,237), Muted=Color.FromArgb(162,177,186),
            Mint=Color.FromArgb(99,227,197), Amber=Color.FromArgb(255,178,106), Blue=Color.FromArgb(88,178,255),
            Pink=Color.FromArgb(237,117,180), TurnLeft=Color.FromArgb(65,229,220), TurnRight=Color.FromArgb(255,211,83), FxOrange=Color.FromArgb(128,232,150,78);
        public static Color HitColor(Note n) {
            if(n.Grade.Contains("MISS") || n.Grade.Contains("ERROR"))return Pink;
            if(!n.Offset.HasValue)return Muted;
            if(Math.Abs(n.Offset.Value)<0.5)return Text;
            return n.Offset.Value<0?Blue:Amber;
        }
    }
    // Each producer has its own deadline. Keep the phase across display ticks (e.g. 144 Hz to 120 fps)
    // and discard missed slots after a stall. This clock never drives audio or recorded input.
    internal struct FrameCadence {
        internal static volatile bool Unlimited=true;
        static readonly long interval=(Stopwatch.Frequency+119)/120;
        long next;
        internal bool Due(long now){
            if(Unlimited){next=0;return true;}
            if(now<next-interval/24)return false; // tolerate sub-millisecond jitter at exactly 120 Hz
            next=(next!=0 && now-next<interval?next:now)+interval;
            return true;
        }
    }
    // Repaints a moving view once per display refresh from a background clock. It waits for the compositor
    // (DwmFlush) and invalidates only after the previous frame was painted, so input and timer messages still
    // reach the window between frames.
    internal sealed class FramePacer : IDisposable {
        readonly AutoResetEvent wake=new AutoResetEvent(false);
        int pending;
        IntPtr paintWindow;
        volatile bool animating,ending;
        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr hwnd,IntPtr rect,bool erase);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        internal FramePacer(Control view){
            view.HandleCreated+=delegate{lock(wake)paintWindow=view.Handle;};
            view.HandleDestroyed+=delegate{lock(wake){paintWindow=IntPtr.Zero;Interlocked.Exchange(ref pending,0);}};
            new Thread(Run){Name="Voltex display clock",IsBackground=true}.Start();
        }
        internal bool Animating {get{return animating;}}
        internal void Update(bool on){if(on==animating || ending)return;animating=on;wake.Set();}
        internal void Painted(){Interlocked.Exchange(ref pending,0);}
        void Run(){
            var cadence=new FrameCadence();
            try{while(!ending){
                if(!animating){wake.WaitOne();continue;}
                long stamp=Stopwatch.GetTimestamp();
                if(DwmFlush()!=0 || Stopwatch.GetTimestamp()-stamp<Stopwatch.Frequency/5000)wake.WaitOne(5);
                if(!animating || ending || Volatile.Read(ref pending)!=0 || !cadence.Due(Stopwatch.GetTimestamp()) || Interlocked.Exchange(ref pending,1)!=0)continue;
                lock(wake){
                    if(paintWindow==IntPtr.Zero || !InvalidateRect(paintWindow,IntPtr.Zero,false))Interlocked.Exchange(ref pending,0);
                }
            }}finally{lock(wake)wake.Dispose();}
        }
        public void Dispose(){if(ending)return;animating=false;lock(wake){ending=true;wake.Set();}}
    }
    internal static class PlaybackLayout {
        internal static Rectangle Fit(Size area,Size design,float limit=float.MaxValue){
            float scale=Math.Min(limit,Math.Min(area.Width/(float)design.Width,area.Height/(float)design.Height));
            int w=(int)Math.Round(design.Width*scale),h=(int)Math.Round(design.Height*scale);
            return new Rectangle((area.Width-w)/2,(area.Height-h)/2,w,h);
        }
        internal static Rectangle FloatingInput(Rectangle main,InputSide side,PointF? dragged){
            if(main.Width<1 || main.Height<1)return Rectangle.Empty;
            int w=Math.Max(1,(int)Math.Round(Math.Min(main.Width*.22,main.Height*.15)));
            int h=Math.Max(1,(int)Math.Round(Math.Min(w*2.25,main.Height*.32)));
            int mx=main.Width-w,my=main.Height-h;
            int gap=Math.Min(mx/2,Math.Max(2,(int)Math.Round(main.Width*.018)));
            int x=side==InputSide.Left?gap:mx-gap,y=Math.Min(my,(int)Math.Round(main.Height*.30));
            if(dragged.HasValue){
                x=(int)Math.Round(mx*Math.Max(0,Math.Min(1,dragged.Value.X)));
                y=(int)Math.Round(my*Math.Max(0,Math.Min(1,dragged.Value.Y)));
            }
            return new Rectangle(main.Left+x,main.Top+y,w,h);
        }
        internal static int InputJudge(int height){return (int)Math.Round(height/1.21);}
    }

    internal class Highway : Control {
        // Normal desktop review is the reference layout. Fit the complete canvas
        // once, so the camera, deck, side track and hit testing scale together.
        static readonly Size designSize=new Size(696,655);
        internal bool WorkbenchCanvas {get;set;}
        internal bool HostPaintsPlayback {get;set;}
        internal bool InputOnly {get;set;}
        internal int InputJudge {get;set;}
        internal bool DetachedInputs {get;set;}
        Size Canvas {get{return WorkbenchCanvas?designSize:ClientSize;}}
        float CanvasScale {get{return WorkbenchCanvas?Math.Min(Width/(float)designSize.Width,Height/(float)designSize.Height):1;}}
        internal static Rectangle WorkbenchBounds(Size area,bool fullscreen=false){
            return PlaybackLayout.Fit(area,designSize,fullscreen?float.MaxValue:1.08f);
        }
        static float KeySize(Size canvas){
            return (float)Math.Floor(Math.Max(19,Math.Min(54,Math.Min((canvas.Width-18)/5.2f,canvas.Height*.064f))));
        }
        static float TrackBottom(int height,float dialRadius,float keySize,float fxHeight){
            return height-(2*dialRadius+keySize+fxHeight+45)-24;
        }
        static float JudgeY(float bottom){return 31+(bottom-31)/(1+.55f/2.6f);}
        internal static float WorkbenchJudgeFraction {
            get {
                float key=KeySize(designSize);
                return JudgeY(TrackBottom(designSize.Height,Math.Max(9,key*.30f),key,Math.Max(14,key*.47f)))/designSize.Height;
            }
        }
        bool CompareInputs {get{return Canvas.Width>=300;}}
        Frame current;
        readonly ToolTip noteTip=new ToolTip{InitialDelay=120,ReshowDelay=50,AutoPopDelay=11000};
        readonly List<KeyValuePair<RectangleF,Note>> noteAreas=new List<KeyValuePair<RectangleF,Note>>();
        readonly List<KeyValuePair<RectangleF,KeyAction>> inputAreas=new List<KeyValuePair<RectangleF,KeyAction>>();
        string hoverText;
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            float scale=CanvasScale;if(scale<=0)return;
            var location=new PointF(e.X/scale,e.Y/scale);
            string text="";
            for(int i=noteAreas.Count-1;i>=0;i--){
                if(!noteAreas[i].Key.Contains(location))continue;
                var n=noteAreas[i].Value;
                string grade=Current.MissedHeads.Contains(n)?"MISS":n.Feedback(Current.Strict);
                text=Chart.Lanes[n.Lane]+"  "+(grade=="NEAR"?n.NearTimingText():grade)+
                    "\n谱面 "+TimeSpan.FromSeconds(n.Time).ToString(@"mm\:ss\.fff");
                break;
            }
            foreach(var area in inputAreas){
                if(!area.Key.Contains(location))continue;
                var a=area.Value;text=a.ToString();
                if(a.TargetTime.HasValue)text+="\n谱面 "+TimeSpan.FromSeconds(a.TargetTime.Value).ToString(@"mm\:ss\.fff");
                break;
            }
            if(text!=hoverText){hoverText=text;noteTip.SetToolTip(this,text);}
        }
        readonly FramePacer pacer;
        bool released;
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Schedule();}
        public Frame Current {get{return current;}set{current=value;Schedule();if(!pacer.Animating && !(HostPaintsPlayback && current!=null && current.Moving))Invalidate();}}
        internal void SuspendPlayback(){pacer.Update(false);}
        void Schedule(){pacer.Update(!HostPaintsPlayback && IsHandleCreated && Visible && current!=null && current.Moving);}
        readonly Font small=new Font("Microsoft YaHei UI",9), mono=new Font("Consolas",10,FontStyle.Bold);
        readonly Dictionary<string,Bitmap> tags=new Dictionary<string,Bitmap>();
        protected override void Dispose(bool disposing){if(disposing && !released){released=true;current=null;pacer.Dispose();small.Dispose();mono.Dispose();noteTip.Dispose();foreach(var tag in tags.Values)tag.Dispose();if(inputLaserSurface!=null)inputLaserSurface.Dispose();if(laserSurface!=null)laserSurface.Dispose();}base.Dispose(disposing);}
        protected override void OnPaintBackground(PaintEventArgs e){} // DrawFrame covers the entire double buffer.
        public Highway(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Palette.Bg;TabStop=false;
            pacer=new FramePacer(this);VisibleChanged+=delegate{Schedule();};}
        protected override void OnPaint(PaintEventArgs e){
            try{DrawFrame(e.Graphics);}finally{pacer.Painted();}
        }
        void DrawFrame(Graphics g){
            noteAreas.Clear();inputAreas.Clear();var f=Current; g.Clear(Palette.Bg);
            if(f==null)return;
            if(InputOnly){
                if(Width<4 || InputJudge<8)return;
                var bounds=new RectangleF(0,0,Width,Height);
                float inset=(float)Math.Ceiling(Width*PreviewHighway.LaserWidthRatio*.7f);
                var track=RectangleF.Inflate(bounds,-inset,0);
                double time=f.ScreenTime,origin=f.Units(time);
                DrawInputTrack(g,track,bounds,f,time,origin,new TrackProjection(0,InputJudge,Height,false));
                return;
            }
            if(Height<100 || Width<140)return;
            float zoom=CanvasScale;if(zoom!=1)g.ScaleTransform(zoom,zoom);
            int canvasWidth=Canvas.Width,canvasHeight=Canvas.Height;
            float mainOffset=WorkbenchCanvas?14:0;
            bool demo=f.KnobTargets && !f.Review;
            g.SmoothingMode=SmoothingMode.None;
            float keySize=KeySize(Canvas);
            float dialRadius=Math.Max(9,keySize*.30f),fxHeight=Math.Max(14,keySize*.47f);
            float top=31,bottom=TrackBottom(canvasHeight,dialRadius,keySize,fxHeight),h=bottom-top;
            if(h<45)return;
            bool sideVisible=!DetachedInputs && CompareInputs && f.Review && f.Side!=InputSide.Hidden;
            float gap=(float)Math.Round(Math.Min(56,canvasWidth*.06f));
            float judge=JudgeY(bottom);
            float footprint=1+PreviewHighway.LaserWidthRatio*1.4f;
            float available=sideVisible?(canvasWidth-20-2*gap)/(2+footprint):(canvasWidth-20)/footprint;
            float w=(float)Math.Floor(Math.Min(available,Math.Min(290,h*.38f))),sideWidth=w;
            float margin=(float)Math.Ceiling((footprint-1)*w/2)+2;
            var camera=new TrackProjection(top,judge,bottom,false);
            float left=(float)Math.Round((canvasWidth-w)/2f-mainOffset),right=left+w;
            var mainClip=new RectangleF(left-margin,top,w+2*margin,h);
            float inputLeft=f.Side==InputSide.Left?Math.Max(4,mainClip.Left-gap-sideWidth):mainClip.Right+gap;
            bool showInput=sideVisible;
            double now=f.ScreenTime,units=f.Units(now);
            int mask=f.ButtonMaskAt(now);
            var knobs=demo?Chart.TargetKnobsAt(f.Lasers,f.Tempo,now):f.ReplayChart==null?f.Knobs:f.ReplayChart.KnobsAt(now);
            float unit=w/4;
            Func<double,float> y=t=>camera.Row(f.ScrollDepth(t,units));
            using(var muted=new SolidBrush(Palette.Muted))
            using(var white=new SolidBrush(Palette.Text)) using(var mint=new Pen(Palette.Mint,2)){
                float infoLeft=Math.Max(6,Math.Min(left,(canvasWidth-276)/2));
                string time=Chart.Clock(now);
                var track=new RectangleF(left,top,w,h);
                if(CompareInputs){
                    g.DrawString("主轨 · 谱面",small,white,left,6);
                    if(showInput)g.DrawString("副轨 · 实际按键",small,white,inputLeft,6);
                    if(w>=145 && !f.Review)g.DrawString(time,mono,muted,right-g.MeasureString(time,mono).Width,7);
                }else{
                    g.DrawString(f.KnobTargets?f.Source+" · 谱面旋钮":f.Source,small,muted,new RectangleF(infoLeft,5,canvasWidth-2*infoLeft-61,22));
                    g.DrawString(time,mono,white,canvasWidth-infoLeft-g.MeasureString(time,mono).Width,7);
                }
                var target=g;var old=target.Save();target.SetClip(mainClip,CombineMode.Intersect);
                LaserLightSurface light=null;
                if(f.Lasers.Length>0){
                    light=GetLaserSurface(ref laserSurface);g=light.Begin(mainClip);g.SetClip(mainClip);
                }
                DrawGrid(g,track,f,now,y);
                if(demo)DrawPreviewHolds(g,f,left,unit,top,judge,y);
                if(light!=null){
                    light.Flush();
                    PreviewHighway.DrawLasers(light,f,f.Lasers,left+w/2,w,units,camera);
                }
                var labels=new List<RectangleF>();
                foreach(var n in f.Objects){
                    if(f.Review && (n.Lane>=6 || n.Tick && (!n.Hit.HasValue || n.Feedback(f.Strict)=="")))continue;
                    float py=y(n.Time);
                    if(py<top-4 || py>bottom+4)continue;
                    var head=n.Lane<6?ButtonHead(left,unit,n.Lane,py):
                        new RectangleF(left+(n.Lane==6?.08f:.92f)*w-.11f*unit,py-2.5f,.22f*unit,5);
                    var c=n.Lane>=6?(n.Lane==6?Palette.Blue:Palette.Pink):n.Lane>=4?Palette.FxOrange:Palette.Text;
                    if(!n.Tick)using(var b=new SolidBrush(c))g.FillRectangle(b,head);
                    if(f.Review && f.HideReplayLabels)continue;
                    string grade=f.MissedHeads.Contains(n)?"MISS":n.Hit.HasValue?n.Feedback(f.Strict):"";
                    if(grade=="")continue;
                    float x=left+w/2+(head.Left-left-w/2)*camera.ScaleAt(py);
                    string caption=grade=="NEAR"?n.NearTimingText():grade=="MISS"?"ERROR":grade;
                    if(caption.Length==0)continue;
                    Color ink=grade=="MISS"?Palette.Pink:grade=="CRITICAL"?Color.PaleGoldenrod:Palette.Blue;
                    var tag=TagBitmap(g,caption,small,ink);
                    float tx=Math.Max(mainClip.Left,Math.Min(mainClip.Right-tag.Width,x));
                    var box=new RectangleF(tx,py+2,tag.Width,tag.Height);
                    if(labels.Exists(box.IntersectsWith))box.Y=py-2-tag.Height;
                    if(box.Top>=top && box.Bottom<=bottom && !labels.Exists(box.IntersectsWith)){
                        labels.Add(box);g.DrawImage(tag,box,new RectangleF(0,0,tag.Width,tag.Height),GraphicsUnit.Pixel);
                    }
                    using(var mark=new SolidBrush(ink))g.FillRectangle(mark,x,py-2,4,4);
                    noteAreas.Add(new KeyValuePair<RectangleF,Note>(new RectangleF(x,py-4,Math.Max(34,head.Width),22),n));
                }
                g.DrawLine(mint,left,judge,right,judge);
                if(demo && light!=null){
                    light.Flush();
                    if(knobs.Left.Position.HasValue)light.Cursor(left+w*knobs.Left.Position.Value,judge,Palette.Blue);
                    if(knobs.Right.Position.HasValue)light.Cursor(left+w*knobs.Right.Position.Value,judge,Palette.Pink);
                }
                if(!f.Review || !f.HideReplayLabels)DrawLaserMisses(g,track,mainClip,f,y,camera);
                if(light!=null){light.Present(target);g=target;}
                g.Restore(old);
                if(showInput){
                    track.X=inputLeft;track.Width=sideWidth;
                    var sideClip=RectangleF.Inflate(track,margin,0);
                    old=g.Save();g.SetClip(sideClip,CombineMode.Intersect);
                    DrawInputTrack(g,track,sideClip,f,now,units,camera);
                    g.Restore(old);
                }
                if(f.Review && CompareInputs && f.ReplayChart!=null){
                    int? score=f.ReplayChart.ReplayChain.ScoreAt(now);
                    string digits=score.HasValue?score.Value.ToString("D8"):"—";
                    float x=right-g.MeasureString(digits,mono).Width;
                    g.DrawString(digits,mono,white,x,7);
                }
                float pitch=keySize*1.26f,deckLeft=(canvasWidth-4*pitch)/2-mainOffset;
                float dialY=bottom+9+dialRadius;
                DrawKnob(g,"VOL-L",knobs.Left,Palette.Blue,deckLeft+pitch,dialY,dialRadius,2*pitch);
                DrawKnob(g,"VOL-R",knobs.Right,Palette.Pink,deckLeft+3*pitch,dialY,dialRadius,2*pitch);
                float keyY=dialY+dialRadius+22,fxY=keyY+keySize+5;
                for(int i=0;i<4;i++){
                    float cx=deckLeft+(i+.5f)*pitch;
                    DrawKey(g,new RectangleF(cx-keySize/2,keyY,keySize,keySize),i,mask,f.TapMask);
                }
                for(int i=0;i<2;i++){
                    float cx=deckLeft+(1+i*2)*pitch;
                    DrawKey(g,new RectangleF(cx-keySize*.73f,fxY,keySize*1.46f,fxHeight),4+i,mask,f.TapMask);
                }
                var tally=f.ChainAt(now);
                string status=f.Review && f.HideReplayLabels?"":f.Latest;
                string prefix=CompareInputs && w<145?time+"  ":"";
                if(tally.HasValue){
                    prefix+="CHAIN  "+tally.Value.Chain;
                    if(f.Review)prefix+="     ";else status="";
                }
                if(f.LatestIsNear && status.Length>0){
                    g.DrawString(prefix,small,white,infoLeft,canvasHeight-20);
                    using(var blue=new SolidBrush(Palette.Blue))
                        g.DrawString(status,small,blue,infoLeft+g.MeasureString(prefix,small,int.MaxValue,withSpaces).Width,canvasHeight-20);
                }else g.DrawString(prefix+status,small,white,infoLeft,canvasHeight-20);
            }
        }
        static void DrawPreviewHolds(Graphics g,Frame frame,float left,float unit,float top,float judge,Func<double,float> y){
            using(var bt=new SolidBrush(Color.FromArgb(157,201,218,242)))
            using(var fx=new SolidBrush(Color.FromArgb(145,255,133,23))){
                foreach(var n in frame.Objects){
                    if(n.Lane>=6 || n.Tick || n.End<=n.Time)continue;
                    float far=Math.Max(top,y(n.End)),near=Math.Min(judge,y(n.Time));
                    if(far>=near)continue;
                    var head=ButtonHead(left,unit,n.Lane,near);
                    g.FillRectangle(n.Lane<4?bt:fx,head.Left,far,head.Width,near-far);
                }
            }
        }
        void DrawLaserMisses(Graphics g,RectangleF track,RectangleF bounds,Frame f,Func<double,float> y,TrackProjection camera){
            float[] previous={float.PositiveInfinity,float.PositiveInfinity};
            foreach(var m in f.LaserMisses){
                float py=y(m.Time);if(py<track.Top || py>track.Bottom)continue;
                int side=m.Lane-6;
                float x=Math.Max(bounds.Left+5,Math.Min(bounds.Right-5,track.Left+track.Width/2+(m.X-.5f)*track.Width*camera.ScaleAt(py)));
                Color color=side==0?Palette.Blue:Palette.Pink;
                using(var outline=new Pen(Palette.Bg,5))using(var mark=new Pen(color,2)){
                    foreach(var pen in new[]{outline,mark}){
                        g.DrawLine(pen,x-4,py-4,x+4,py+4);g.DrawLine(pen,x-4,py+4,x+4,py-4);
                    }
                }
                if(Math.Abs(previous[side]-py)<17)continue;
                DrawTag(g,"MISS",small,color,side==0?x-37:x+6,Math.Max(track.Top,Math.Min(track.Bottom-16,py-8)),bounds.Left,bounds.Right);
                previous[side]=py;
            }
        }
        static void DrawGrid(Graphics g,RectangleF track,Frame f,double now,Func<double,float> y){
            using(var bg=new SolidBrush(Palette.Panel))g.FillRectangle(bg,track);
            using(var grid=new Pen(Palette.Edge)){
                for(int k=0;k<=4;k++){
                    float x=Math.Min(track.Right-1,track.Left+k*track.Width/4);
                    g.DrawLine(grid,x,track.Top,x,track.Bottom);
                }
                double start=now-f.Behind-.15,end=now+f.Ahead+.15;
                if(f.Tempo==null){
                    for(double t=Math.Floor(start*2)/2;t<=end;t+=.5)g.DrawLine(grid,track.Left,y(t),track.Right,y(t));
                }else{
                    double first=Math.Floor(f.Tempo.BeatAt(start)),last=f.Tempo.BeatAt(end);
                    double step=Math.Max(1,Math.Ceiling((last-first)/60));
                    for(double beat=first;beat<=last;beat+=step){
                        float py=y(f.Tempo.TimeAt(beat));g.DrawLine(grid,track.Left,py,track.Right,py);
                    }
                }
            }
        }
        static RectangleF ButtonHead(float left,float unit,int lane,float y){
            bool fx=lane>=4;
            float cx=left+(fx?(lane-4)*2+1:lane+.5f)*unit;
            float width=(fx?1.72f:.78f)*unit,height=fx?9:5;
            return new RectangleF(cx-width/2,y-height/2,width,height);
        }
        readonly int[][] laserProfiles=new int[4][];
        LaserLightSurface laserSurface,inputLaserSurface;

        LaserLightSurface GetLaserSurface(ref LaserLightSurface surface){
            if(laserProfiles[0]==null)SetLaserSkin(null);
            if(surface==null)surface=new LaserLightSurface(laserProfiles);
            return surface;
        }
        internal void SetLaserSkin(Func<string,Bitmap> source){
            for(int i=0;i<laserProfiles.Length;i++){
                bool slam=(i&1)!=0;int lane=6+i/2;
                var image=source==null?null:source(GameLaser.Texture(lane,slam));
                var profile=new int[64];
                for(int p=0;p<profile.Length;p++){
                    Color c;
                    if(image!=null){
                        int sx=slam?image.Width/2:p*(image.Width-1)/63;
                        int sy=slam?p*(image.Height-1)/63:image.Height/2;
                        c=image.GetPixel(sx,sy);
                    }else{
                        var tint=lane==6?Color.DeepSkyBlue:Color.DeepPink;
                        c=p<6 || p>57?Color.FromArgb(230,ControlPaint.Light(tint)):Color.FromArgb(200,tint);
                    }
                    profile[p]=LaserLightSurface.Emission(c);
                }
                laserProfiles[i]=profile;
            }
        }
        void DrawInputTrack(Graphics target,RectangleF track,RectangleF bounds,Frame f,double now,double origin,TrackProjection camera){
            Func<double,float> y=t=>camera.Row(f.ScrollDepth(t,origin));
            LaserLightSurface light=f.Review && f.SideLasers.Length>0?GetLaserSurface(ref inputLaserSurface):null;
            Graphics g=light==null?target:light.Begin(bounds);
            DrawGrid(g,track,f,now,y);
            if(light!=null){
                light.Flush();
                PreviewHighway.DrawLasers(light,f,f.SideLasers,track.Left+track.Width/2,track.Width,origin,camera);
                light.Present(target);
            }
            DrawButtonInputs(target,track,f,now,y);
            float judge=y(now);
            using(var line=new Pen(Palette.Mint,InputOnly?1:2))target.DrawLine(line,track.Left,judge,track.Right,judge);
            if(f.MissedButtons.Length==0)return;
            float unit=track.Width/4;
            if(unit<2)return;
            Color red=Color.FromArgb(255,91,102);
            var tag=TagBitmap(target,"ERR",small,red);
            float tagScale=Math.Min(1,(unit-1)/tag.Width),tagW=tag.Width*tagScale,tagH=tag.Height*tagScale;
            float size=Math.Max(2,Math.Min(18,(float)Math.Round(unit*.4f)));
            float chordRow=float.NegativeInfinity;int btMask=0;
            var saved=target.Save();target.SetClip(track,CombineMode.Intersect);
            using(var fill=new SolidBrush(Color.FromArgb(96,red)))
            using(var edge=new Pen(red){DashStyle=DashStyle.Dash}){
                foreach(var note in f.MissedButtons){
                    float row=y(note.Time);
                    if(row+size/2<track.Top || row-size/2-2*tagH-4>track.Bottom)continue;
                    var head=ButtonHead(track.Left,unit,note.Lane,row);
                    float cx=head.Left+head.Width/2,top=(float)Math.Round(row-size/2);
                    bool fx=note.Lane>=4;
                    float width=fx?(float)Math.Round(size*1.45f):size;
                    var block=new RectangleF((float)Math.Round(cx-width/2),top,width,size);
                    if(Math.Abs(row-chordRow)>1){chordRow=row;btMask=0;}
                    if(!fx)btMask|=1<<note.Lane;
                    // BT heads precede FX at the same chart time. Give overlapping chord captions a second row.
                    float tagY=top-tagH-2;
                    if(fx && (btMask&(3<<((note.Lane-4)*2)))!=0)tagY-=tagH+1;
                    target.DrawImage(tag,new RectangleF((float)Math.Round(cx-tagW/2),tagY,tagW,tagH),
                        new RectangleF(0,0,tag.Width,tag.Height),GraphicsUnit.Pixel);
                    target.FillRectangle(fill,block);
                    target.DrawRectangle(edge,block.X,block.Y,block.Width,block.Height);
                }
            }
            target.Restore(saved);
        }
        void DrawButtonInputs(Graphics g,RectangleF track,Frame f,double now,Func<double,float> y){
            if(!f.HasKeys){
                string hint=f.Recording?"等候手台输入":f.Review?"此记录没有原始按键":"试打时显示实际按键";
                DrawTag(g,hint,small,Palette.Muted,track.Left+4,track.Top+7,track.Left,track.Right);
                return;
            }
            if(!f.Recording){
                float after=Math.Min(track.Bottom,y(f.CaptureEnd)),before=Math.Max(track.Top,y(f.CaptureStart));
                using(var shade=new SolidBrush(Color.FromArgb(120,Palette.Bg))){
                    if(after>track.Top)g.FillRectangle(shade,track.Left,track.Top,track.Width,after-track.Top);
                    if(before<track.Bottom)g.FillRectangle(shade,track.Left,before,track.Width,track.Bottom-before);
                }
                if(after>=track.Bottom || before<=track.Top)
                    DrawTag(g,"录制范围外",small,Palette.Muted,track.Left+4,track.Top+7,track.Left,track.Right);
            }
            float unit=track.Width/4;
            // FX spans two BT lanes. Paint FX first so simultaneous presses stay visible.
            for(int layer=0;layer<2;layer++){
                bool fx=layer==0;
                using(var body=new SolidBrush(fx?Color.FromArgb(60,Palette.FxOrange):Color.FromArgb(48,Palette.Text)))
                using(var edge=new Pen(Color.FromArgb(125,fx?Palette.FxOrange:Palette.Text)))
                using(var cap=new SolidBrush(fx?Palette.FxOrange:Palette.Text))
                using(var release=new Pen(fx?Palette.Amber:Palette.Text)){
                    foreach(var span in f.Presses){
                        if((span.Lane>=4)!=fx)continue;
                        var head=ButtonHead(track.Left,unit,span.Lane,y(span.Start));
                        float start=head.Top+head.Height/2,end=y(span.End);
                        if(f.Recording && !span.Release && span.End==f.Time)end=y(now);
                        if(start>end){
                            g.FillRectangle(body,head.Left,end,head.Width,start-end);
                            g.DrawLine(edge,head.Left,end,head.Left,start);
                            g.DrawLine(edge,head.Right,end,head.Right,start);
                        }
                        if(span.Press)g.FillRectangle(cap,head);
                        if(span.Release)g.DrawLine(release,head.Left+1,end,head.Right-1,end);
                    }
                }
            }
            var lastLabel=new float[]{float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity,
                                     float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity};
            foreach(var a in f.InputEdges){
                float py=y(a.Time);if(py<track.Top || py>track.Bottom)continue;
                var head=ButtonHead(track.Left,unit,a.Lane,py);
                inputAreas.Add(new KeyValuePair<RectangleF,KeyAction>(new RectangleF(head.Left,py-4,head.Width,9),a));
                if(!a.Down && !a.Problem)continue;
                Color ink=a.Problem?Palette.Pink:!a.TimingOffset.HasValue?Palette.Text:a.TimingOffset.Value<0?Palette.Blue:Palette.Amber;
                if(a.TargetTime.HasValue && a.TimingOffset.HasValue){
                    float targetY=y(a.TargetTime.Value);
                    if(Math.Abs(targetY-py)>=3){
                        using(var guide=new Pen(Palette.Muted){DashStyle=DashStyle.Dot})
                            g.DrawLine(guide,head.Right-head.Width*.45f,targetY,head.Right,targetY);
                        using(var stem=new Pen(Color.FromArgb(150,ink)))
                            g.DrawLine(stem,head.Right-1,targetY,head.Right-1,py);
                    }
                }
                using(var pen=new Pen(ink,2))g.DrawLine(pen,head.Left,py,head.Right,py);
                if(lastLabel[a.Lane]-py<17 && !a.Problem)continue;
                string label=a.Marker??(a.TimingOffset.HasValue?Chart.TimingLabel(a.TimingOffset.Value):null);
                if(label==null)continue;
                DrawTag(g,label,small,ink,head.Left,py+3,track.Left,track.Right);
                lastLabel[a.Lane]=py;
            }
        }
        static readonly StringFormat withSpaces=new StringFormat{FormatFlags=StringFormatFlags.MeasureTrailingSpaces};
        Bitmap TagBitmap(Graphics g,string text,Font font,Color color){
            string key=color.ToArgb()+" "+text;Bitmap tag;
            if(!tags.TryGetValue(key,out tag)){
                if(tags.Count>=512){foreach(var old in tags.Values)old.Dispose();tags.Clear();}
                var size=g.MeasureString(text,font,PointF.Empty,StringFormat.GenericTypographic);
                tag=new Bitmap(Math.Max(1,(int)Math.Ceiling(size.Width)+3),Math.Max(1,(int)Math.Ceiling(size.Height)+1));
                tag.SetResolution(g.DpiX,g.DpiY);
                using(var canvas=Graphics.FromImage(tag))using(var ink=new SolidBrush(color)){
                    canvas.Clear(Palette.Bg);canvas.DrawString(text,font,ink,new PointF(1,0),StringFormat.GenericTypographic);
                }
                tags.Add(key,tag);
            }
            return tag;
        }
        void DrawTag(Graphics g,string text,Font font,Color color,float x,float y,float left,float right){
            var tag=TagBitmap(g,text,font,color);
            var box=new RectangleF((float)Math.Max(left,Math.Min(x,right-tag.Width)),y,tag.Width,tag.Height);
            g.DrawImage(tag,box,new RectangleF(0,0,tag.Width,tag.Height),GraphicsUnit.Pixel);
        }
        static readonly StringFormat centeredLabel=new StringFormat{Alignment=StringAlignment.Center,
            LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap};
        void DrawKey(Graphics g,RectangleF box,int lane,int mask,int tapMask){
            bool fx=lane>=4,down=(mask&(1<<lane))!=0;
            Color rim=fx?Color.FromArgb(174,119,76):Color.FromArgb(147,161,172);
            using(var fill=new SolidBrush(down?(fx?Palette.FxOrange:Palette.Text):Palette.Panel))
            using(var border=new Pen(down?(fx?Palette.Amber:Palette.Text):rim,down?2:1)){
                g.FillRectangle(fill,box);g.DrawRectangle(border,box.X,box.Y,box.Width,box.Height);
            }
            string name=fx?Chart.Lanes[lane]:((char)('A'+lane)).ToString();
            using(var ink=new SolidBrush(down && !fx?Palette.Bg:Palette.Text))
                g.DrawString(name,mono,ink,box,centeredLabel);
            if(!down && (tapMask&(1<<lane))!=0)
                using(var pulse=new Pen(Palette.Mint,2))g.DrawLine(pulse,box.Left+2,box.Bottom-2,box.Right-2,box.Bottom-2);
        }
        void DrawKnob(Graphics g,string name,KnobState knob,Color color,float cx,float cy,float radius,float width){
            using(var ring=new Pen(knob.Known?color:Palette.Edge,2)){
                g.DrawEllipse(ring,cx-radius,cy-radius,2*radius,2*radius);
                if(knob.Position.HasValue){
                    double angle=knob.Position.Value*Math.PI*2-Math.PI/2;
                    float dx=(float)Math.Cos(angle),dy=(float)Math.Sin(angle);
                    g.DrawLine(ring,cx+dx*radius*.48f,cy+dy*radius*.48f,cx+dx*radius,cy+dy*radius);
                }
            }
            if(knob.Direction!=0)Arrow(g,cx,cy,knob.Direction,radius*.83f);
            string state=!knob.Known?(Current.KnobTargets?"待机":"无读数"):knob.Direction<0?"左转":knob.Direction>0?"右转":"静止";
            string value=knob.Position.HasValue && width>=100?" "+knob.Position.Value.ToString("0%"):"";
            var bounds=new RectangleF(cx-width/2,cy+radius+1,width,19);
            using(var ink=new SolidBrush(knob.Direction==0?color:knob.Direction<0?Palette.TurnLeft:Palette.TurnRight))
                g.DrawString(name+value+" "+state,small,ink,bounds,centeredLabel);
        }
        static void Arrow(Graphics g,float x,float y,int dir,float size){
            var points=new[]{new PointF(x+dir*size,y),new PointF(x-dir*size*.04f,y-size*.70f),
                new PointF(x-dir*size*.04f,y-size*.24f),new PointF(x-dir*size,y-size*.24f),
                new PointF(x-dir*size,y+size*.24f),new PointF(x-dir*size*.04f,y+size*.24f),
                new PointF(x-dir*size*.04f,y+size*.70f)};
            using(var fill=new SolidBrush(dir<0?Palette.TurnLeft:Palette.TurnRight))
            using(var edge=new Pen(Palette.Bg,2)){g.FillPolygon(fill,points);g.DrawPolygon(edge,points);}
        }
    }
}
