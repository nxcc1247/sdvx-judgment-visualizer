using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Globalization;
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
        internal bool HideReplayLabels,ExScoreMain=false,ShowChain=true;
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
            if(Review)return ReplayChart==null?null:ReplayChart.ReplayChain.DisplayChainAt(at);
            if(PreviewChain==null)return null;
            int chain=PreviewChain.At(at);
            return new ChainTally{Chain=chain,MaxChain=chain};
        }
        internal ChainTally? ScoreTallyAt(double at){
            if(Review)return ReplayChart==null?null:ReplayChart.ReplayChain.RecordedChainAt(at);
            return ChainAt(at);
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
        // Below the track: the two knob rails right under the lanes, where they read against the lasers, then the two knob
        // dials, BT and FX lamps under their lanes, and two text rows.
        const float TrackTop=31,RailTop=8,RailGap=9,KnobTop=RailTop+RailGap+9,KnobSize=24,LampTop=KnobTop+KnobSize+6,BtLamp=14,FxLamp=8,
            LampGap=3,TextTop=LampTop+BtLamp+LampGap+FxLamp+10,TextRow=17,DeckSpace=TextTop+2*TextRow+4;
        static float TrackBottom(int height){return height-DeckSpace;}
        static float SideGap(int width){return (float)Math.Round(Math.Min(56,width*.06f));}
        // The BT lanes of the main track in canvas units: a narrow column like a chart editor's, leaving room for the
        // laser margins, the bar numbers on the left and, when it is drawn here, the input track beside it.
        static RectangleF MainTrack(Size canvas,bool sideVisible,float offset){
            float bottom=TrackBottom(canvas.Height),h=bottom-TrackTop,gap=SideGap(canvas.Width);
            // Lasers reach past the lanes on either side (LaserMargin). The main track stays centred, so with the input
            // track beside it the canvas holds three lane widths and four margins.
            float edge=LaserExtent/4;
            float available=sideVisible?(canvas.Width-28-2*gap)/(3+4*edge):(canvas.Width-56)/(1+2*edge);
            float w=(float)Math.Floor(Math.Min(available,Math.Min(220,h*.2f)));
            return new RectangleF((float)Math.Round((canvas.Width-w)/2f-offset),TrackTop,w,h);
        }
        internal static RectangleF WorkbenchTrack {get{return MainTrack(designSize,false,14);}}
        static float JudgeY(float bottom){return TrackTop+(bottom-TrackTop)/(1+.55f/2.6f);}
        internal static float WorkbenchJudgeFraction {get{return JudgeY(TrackBottom(designSize.Height))/designSize.Height;}}
        const int CompareWidth=300; // narrower hosts show only the main track and no labels above it
        bool CompareInputs {get{return Canvas.Width>=CompareWidth;}}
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
        // The workbench canvas is scaled as a whole, so its text is sized in canvas pixels and scales with it; point sizes
        // would be enlarged a second time by the system DPI. Other hosts draw at device pixels and keep point sizes.
        Font small,mono;bool canvasFonts;
        void EnsureFonts(){
            if(small!=null && canvasFonts==WorkbenchCanvas)return;
            DisposeFonts();canvasFonts=WorkbenchCanvas;
            small=canvasFonts?new Font("Microsoft YaHei UI",12f,GraphicsUnit.Pixel):new Font("Microsoft YaHei UI",9);
            mono=canvasFonts?new Font("Consolas",13f,FontStyle.Bold,GraphicsUnit.Pixel):new Font("Consolas",10,FontStyle.Bold);
        }
        void DisposeFonts(){
            if(small==null)return;
            small.Dispose();mono.Dispose();small=mono=null;
            foreach(var tag in tags.Values)tag.Dispose();tags.Clear();
        }
        readonly Dictionary<string,Bitmap> tags=new Dictionary<string,Bitmap>();
        protected override void Dispose(bool disposing){if(disposing && !released){released=true;current=null;pacer.Dispose();DisposeFonts();noteTip.Dispose();if(inputLaserSurface!=null)inputLaserSurface.Dispose();if(laserSurface!=null)laserSurface.Dispose();}base.Dispose(disposing);}
        protected override void OnPaintBackground(PaintEventArgs e){} // DrawFrame covers the entire double buffer.
        public Highway(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Palette.Bg;TabStop=false;
            pacer=new FramePacer(this);VisibleChanged+=delegate{Schedule();};StyleTip(noteTip);}
        // The note and input details on hover: a dark panel with a cyan edge in place of the system's light tip. The
        // first line (lane and grade, or the input) is bold; the chart time below it is muted.
        static readonly Color TipEdge=Color.FromArgb(80,215,255);
        static void StyleTip(ToolTip tip){
            tip.OwnerDraw=true;
            Func<Font> regular=()=>new Font("Microsoft YaHei UI",10f),bold=()=>new Font("Microsoft YaHei UI",10f,FontStyle.Bold);
            tip.Popup+=(s,e)=>{
                string[] lines=(tip.GetToolTip(e.AssociatedControl)??"").Split('\n');
                int w=0,h=0;
                using(var head=bold())using(var rest=regular())
                    for(int i=0;i<lines.Length;i++){var size=TextRenderer.MeasureText(lines[i],i==0?head:rest);w=Math.Max(w,size.Width);h+=size.Height;}
                e.ToolTipSize=new Size(w+30,h+16);
            };
            tip.Draw+=(s,e)=>{
                var g=e.Graphics;var r=e.Bounds;
                using(var b=new SolidBrush(Color.FromArgb(8,14,20)))g.FillRectangle(b,r);
                using(var b=new SolidBrush(TipEdge))g.FillRectangle(b,r.X,r.Y,3,r.Height);
                using(var p=new Pen(Color.FromArgb(150,TipEdge)))g.DrawRectangle(p,r.X,r.Y,r.Width-1,r.Height-1);
                string[] lines=(e.ToolTipText??"").Split('\n');int y=r.Y+8;
                using(var head=bold())using(var rest=regular())
                    for(int i=0;i<lines.Length;i++){
                        var font=i==0?head:rest;
                        TextRenderer.DrawText(g,lines[i],font,new Point(r.X+16,y),i==0?Color.FromArgb(236,240,244):Palette.Muted,TextFormatFlags.NoPrefix);
                        y+=TextRenderer.MeasureText(lines[i],font).Height;
                    }
            };
        }
        protected override void OnPaint(PaintEventArgs e){
            try{DrawFrame(e.Graphics);}finally{pacer.Painted();}
        }
        void DrawFrame(Graphics g){
            noteAreas.Clear();inputAreas.Clear();var f=Current; g.Clear(Palette.Bg);
            if(f==null)return;
            EnsureFonts();
            if(InputOnly){
                if(Width<4 || InputJudge<8)return;
                var bounds=new RectangleF(0,0,Width,Height);
                float inset=(float)Math.Ceiling(Width*LaserExtent/(4+2*LaserExtent));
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
            float top=TrackTop,bottom=TrackBottom(canvasHeight),h=bottom-top;
            if(h<45)return;
            // Room for the input track is kept whenever this host can show it, so live play, demos, replays and moving or
            // hiding the input track all leave the chart where it is.
            bool sideRoom=SideRoom(Canvas,DetachedInputs),sideVisible=sideRoom && f.Review && f.Side!=InputSide.Hidden;
            float gap=SideGap(canvasWidth),judge=JudgeY(bottom);
            var lanes=MainTrack(Canvas,sideRoom,mainOffset);
            float w=lanes.Width,sideWidth=w,left=lanes.Left;
            float margin=LaserMargin(w);
            var camera=new TrackProjection(top,judge,bottom,false);
            var mainClip=new RectangleF(left-margin,top,w+2*margin,h);
            float inputLeft=f.Side==InputSide.Left?Math.Max(4,mainClip.Left-gap-sideWidth):mainClip.Right+gap;
            bool showInput=sideVisible;
            double now=f.ScreenTime,units=f.Units(now);
            int mask=f.ButtonMaskAt(now);
            var knobs=demo?Chart.TargetKnobsAt(f.Lasers,f.Tempo,now):f.ReplayChart==null?f.Knobs:f.ReplayChart.KnobsAt(now);
            float unit=w/4;
            Func<double,float> y=t=>camera.Row(f.ScrollDepth(t,units));
            using(var muted=new SolidBrush(Palette.Muted))
            using(var white=new SolidBrush(Palette.Text)){
                string time=Chart.Clock(now);
                var track=new RectangleF(left,top,w,h);
                int? score=f.Review && f.ReplayChart!=null?f.ReplayChart.ReplayChain.ScoreAt(now):null;
                DrawHeader(g,mainClip,time,score);
                if(showInput)g.DrawString("实际按键",small,muted,inputLeft-margin,8);
                // A wide laser covers twice the range and runs up to one and a half lane widths past the laser lanes. It
                // lights the free canvas beside the track, short of the input track where that is drawn.
                var laserClip=mainClip;
                if(Array.Exists(f.Lasers,n=>n.Wide)){
                    float from=showInput && f.Side==InputSide.Left?inputLeft+sideWidth+margin:0;
                    float to=showInput && f.Side!=InputSide.Left?inputLeft-margin:canvasWidth;
                    laserClip=RectangleF.FromLTRB(Math.Min(mainClip.Left,from),top,Math.Max(mainClip.Right,to),bottom);
                }
                var target=g;var old=target.Save();target.SetClip(laserClip,CombineMode.Intersect);
                LaserLightSurface light=null;
                if(f.Lasers.Length>0){
                    light=GetLaserSurface(ref laserSurface);g=light.Begin(laserClip);g.SetClip(mainClip);
                }
                DrawGrid(g,track,LaneMargin(w),f,now,y);
                DrawJudgeGlow(g,mainClip.Left,mainClip.Right,judge);
                DrawHolds(g,f,left,unit,top,bottom,demo?judge:bottom,y);
                if(light!=null){
                    light.Flush();
                    PreviewHighway.DrawLasers(light,f,f.Lasers,left+w/2,PreviewHighway.LaserRange(w),units,camera);
                }
                var labels=new List<RectangleF>();
                foreach(var n in f.Objects){
                    if(n.Lane>=6 || f.Review && n.Tick && (!n.Hit.HasValue || n.Feedback(f.Strict)==""))continue;
                    float py=y(n.Time);
                    if(py<top-4 || py>bottom+4)continue;
                    // a demo hits every chip at the line, as it consumes holds there; a replay keeps passed chips under
                    // the line, where their grades are read
                    if(demo && py>judge)continue;
                    var head=ButtonHead(left,unit,n.Lane,py);
                    if(!n.Tick)using(var b=new SolidBrush(n.Lane>=4?Ink.FxChip:Ink.BtChip))g.FillRectangle(b,head);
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
                DrawJudgeLine(g,mainClip.Left,mainClip.Right,judge);
                if(demo && light!=null){
                    light.Flush();
                    // the cursor sits on the laser it follows, which a wide laser places across twice the range
                    Note followLeft,followRight;Chart.ActiveLasers(f.Lasers,now,out followLeft,out followRight);
                    if(knobs.Left.Position.HasValue)
                        light.Cursor(KnobX(left,w,knobs.Left.Position.Value,followLeft!=null && followLeft.Wide),judge,Palette.Blue);
                    if(knobs.Right.Position.HasValue)
                        light.Cursor(KnobX(left,w,knobs.Right.Position.Value,followRight!=null && followRight.Wide),judge,Palette.Pink);
                }
                if(!f.Review || !f.HideReplayLabels){
                    g.SetClip(laserClip);DrawLaserMisses(g,track,laserClip,f,y,camera);g.SetClip(mainClip);
                }
                if(light!=null){light.Present(target);g=target;}
                g.Restore(old);
                DrawMeasureNumbers(g,mainClip,f,now,y);
                if(showInput){
                    track.X=inputLeft;track.Width=sideWidth;
                    var sideClip=RectangleF.Inflate(track,margin,0);
                    // the input track's wide lasers run out to the canvas edge away from the main track
                    var sideLasers=!Array.Exists(f.SideLasers,n=>n.Wide)?sideClip:f.Side==InputSide.Left?
                        RectangleF.FromLTRB(0,sideClip.Top,sideClip.Right,sideClip.Bottom):
                        RectangleF.FromLTRB(sideClip.Left,sideClip.Top,Math.Max(sideClip.Right,canvasWidth),sideClip.Bottom);
                    old=g.Save();g.SetClip(sideLasers,CombineMode.Intersect);
                    DrawInputTrack(g,track,sideClip,f,now,units,camera,sideLasers);
                    g.Restore(old);
                }
                DrawKnobDial(g,lanes,0,knobs.Left,Palette.Blue);DrawKnobDial(g,lanes,1,knobs.Right,Palette.Pink);
                DrawLamps(g,lanes,mask,f.TapMask);
                DrawKnobRail(g,left,w,RailRow(lanes,0),knobs.Left,Palette.Blue);
                DrawKnobRail(g,left,w,RailRow(lanes,1),knobs.Right,Palette.Pink);
                DrawKnobText(g,mainClip,bottom+TextTop,knobs);
                var tally=f.ChainAt(now);
                if(f.ShowChain && tally.HasValue && tally.Value.Chain>0)DrawRailChain(g,lanes,top,judge,tally.Value.Chain);
                string status=f.Review && f.HideReplayLabels?"":f.Latest;
                string chain=f.ShowChain && tally.HasValue?"CHAIN  "+tally.Value.Chain:"";
                if(tally.HasValue && !f.Review)status="";
                DrawStatus(g,mainClip,bottom+TextTop+TextRow,chain,status,f.LatestIsNear);
            }
        }
        static void DrawRailChain(Graphics g,RectangleF lanes,float top,float judge,int count){
            float cy=top+(judge-top)*.40f,cx=lanes.Left+lanes.Width*.5f;
            float numSize=Math.Max(18f,Math.Min(42f,lanes.Width*.21f));
            float capSize=Math.Max(9f,numSize*.29f);
            using(var capFont=new Font("Segoe UI",capSize,FontStyle.Bold))
            using(var numFont=new Font("Consolas",numSize,FontStyle.Bold))
            using(var capBrush=new SolidBrush(Color.FromArgb(145,224,236,242)))
            using(var shadowBrush=new SolidBrush(Color.FromArgb(130,6,10,16)))
            using(var numBrush=new SolidBrush(Color.FromArgb(195,255,214,96)))
            using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
                string digits=count.ToString(CultureInfo.InvariantCulture);
                g.DrawString("CHAIN",capFont,capBrush,cx,cy-numSize*.62f,fmt);
                g.DrawString(digits,numFont,shadowBrush,cx+1.5f,cy+1.5f,fmt);
                g.DrawString(digits,numFont,numBrush,cx,cy,fmt);
            }
        }
        void DrawHeader(Graphics g,RectangleF area,string time,int? score){
            using(var muted=new SolidBrush(Palette.Muted))using(var white=new SolidBrush(Palette.Text)){
                float y=(TrackTop-mono.GetHeight(g))/2;
                string digits=score.HasValue?score.Value.ToString("D8"):"";
                float scoreWidth=digits.Length==0?0:g.MeasureString(digits,mono).Width;
                if(digits.Length>0)g.DrawString(digits,mono,white,area.Right-scoreWidth,y);
                // The clock gives way to the score when the track is too narrow for both.
                if(g.MeasureString(time,mono).Width+scoreWidth+8<=area.Width)g.DrawString(time,mono,muted,area.Left,y);
            }
        }
        // The glow goes under the lasers, which add their light to it; the opaque line is drawn over them.
        static void DrawJudgeGlow(Graphics g,float left,float right,float y){
            using(var glow=new Pen(Color.FromArgb(60,Palette.Mint),6))g.DrawLine(glow,left,y,right,y);
        }
        static void DrawJudgeLine(Graphics g,float left,float right,float y){
            using(var line=new Pen(Palette.Mint,2))g.DrawLine(line,left,y,right,y);
        }
        // Lamps sit under their lanes: four BT keys, and FX below spanning two lanes each.
        // The dials stand over the outer lanes A and D, towards the sides as on the controller: a ring with a needle at the
        // knob's position and an arrow while it turns.
        static void DrawKnobDial(Graphics g,RectangleF lanes,int side,KnobState knob,Color color){
            float unit=lanes.Width/4,r=Math.Min(KnobSize/2,unit*.9f);
            float cx=lanes.Left+(side==0?.5f:3.5f)*unit,cy=lanes.Bottom+KnobTop+KnobSize/2;
            var mode=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var ring=new Pen(knob.Known?color:Palette.Edge,2)){
                g.DrawEllipse(ring,cx-r,cy-r,2*r,2*r);
                if(knob.Position.HasValue){
                    double angle=knob.Position.Value*Math.PI*2-Math.PI/2;
                    float dx=(float)Math.Cos(angle),dy=(float)Math.Sin(angle);
                    g.DrawLine(ring,cx+dx*r*.45f,cy+dy*r*.45f,cx+dx*r,cy+dy*r);
                }
            }
            if(knob.Direction!=0)Arrow(g,cx,cy,knob.Direction,r*.8f);
            g.SmoothingMode=mode;
        }
        static void Arrow(Graphics g,float x,float y,int dir,float size){
            var points=new[]{new PointF(x+dir*size,y),new PointF(x-dir*size*.04f,y-size*.70f),
                new PointF(x-dir*size*.04f,y-size*.24f),new PointF(x-dir*size,y-size*.24f),
                new PointF(x-dir*size,y+size*.24f),new PointF(x-dir*size*.04f,y+size*.24f),
                new PointF(x-dir*size*.04f,y+size*.70f)};
            using(var fill=new SolidBrush(dir<0?Palette.TurnLeft:Palette.TurnRight))
            using(var edge=new Pen(Palette.Bg,2)){g.FillPolygon(fill,points);g.DrawPolygon(edge,points);}
        }
        internal static RectangleF LampBox(RectangleF lanes,int lane){
            float unit=lanes.Width/4,y=lanes.Bottom+LampTop;
            return lane>=4?new RectangleF(lanes.Left+(lane-4)*2*unit+3,y+BtLamp+LampGap,2*unit-6,FxLamp):
                new RectangleF(lanes.Left+lane*unit+2,y,unit-4,BtLamp);
        }
        internal static float RailRow(RectangleF lanes,int side){return lanes.Bottom+RailTop+side*RailGap;}
        static bool SideRoom(Size canvas,bool detachedInputs){return !detachedInputs && canvas.Width>=CompareWidth;}
        internal static RectangleF TrackLanes(Size canvas,bool detachedInputs=false){return MainTrack(canvas,SideRoom(canvas,detachedInputs),0);}
        // Lane widths a laser covers past the BT lanes, and the dark laser lanes drawn there.
        const float LaserExtent=PreviewHighway.LaserReach+PreviewHighway.LaserBand/2,LaserLane=GameLaser.Width;
        internal static float LaserMargin(float width){return (float)Math.Ceiling(LaserExtent*width/4)+2;}
        static float LaneMargin(float width){return LaserLane*width/4;}
        void DrawLamps(Graphics g,RectangleF lanes,int mask,int tapMask){
            for(int lane=0;lane<6;lane++){
                bool fx=lane>=4,down=(mask&1<<lane)!=0;
                var box=LampBox(lanes,lane);
                using(var fill=new SolidBrush(down?(fx?Ink.FxChip:Ink.BtChip):Ink.LampOff))
                using(var edge=new Pen(down?(fx?Palette.Amber:Palette.Text):fx?Ink.FxEdge:Ink.LampEdge)){
                    g.FillRectangle(fill,box);g.DrawRectangle(edge,box.X,box.Y,box.Width,box.Height);
                }
                if(!down && (tapMask&1<<lane)!=0)
                    using(var pulse=new Pen(Palette.Mint,2))g.DrawLine(pulse,box.Left+2,box.Bottom-1,box.Right-2,box.Bottom-1);
            }
        }
        // A knob is a rail across the lanes, where lasers travel: a dot at its position and an arrow while it turns.
        // Where a knob position falls across the laser range of lanes starting at left and width wide.
        static float KnobX(float left,float width,float position,bool wide=false){return left+width/2+(position-.5f)*PreviewHighway.LaserRange(width)*(wide?2:1);}
        static void DrawKnobRail(Graphics g,float left,float width,float y,KnobState knob,Color color){
            using(var rail=new Pen(Color.FromArgb(knob.Known?150:60,color)))g.DrawLine(rail,KnobX(left,width,0),y,KnobX(left,width,1),y);
            if(!knob.Position.HasValue)return;
            float x=KnobX(left,width,knob.Position.Value);
            var mode=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var dot=new SolidBrush(color))g.FillEllipse(dot,x-3.5f,y-3.5f,7,7);
            if(knob.Direction!=0)
                using(var arrow=new SolidBrush(knob.Direction<0?Palette.TurnLeft:Palette.TurnRight)){
                    float d=knob.Direction,tip=x+d*13;
                    g.FillPolygon(arrow,new[]{new PointF(tip,y),new PointF(tip-d*6,y-4),new PointF(tip-d*6,y+4)});
                }
            g.SmoothingMode=mode;
        }
        void DrawKnobText(Graphics g,RectangleF area,float y,Knobs knobs){
            string leftText=KnobText("VOL-L",knobs.Left,true),rightText=KnobText("VOL-R",knobs.Right,true);
            if(g.MeasureString(leftText,small).Width+g.MeasureString(rightText,small).Width+10>area.Width){
                leftText=KnobText("L",knobs.Left,false);rightText=KnobText("R",knobs.Right,false);
            }
            using(var blue=new SolidBrush(Palette.Blue))using(var pink=new SolidBrush(Palette.Pink)){
                g.DrawString(leftText,small,blue,area.Left,y);
                g.DrawString(rightText,small,pink,area.Right-g.MeasureString(rightText,small).Width,y);
            }
        }
        string KnobText(string name,KnobState knob,bool full){
            string state=!knob.Known?(Current.KnobTargets?"待机":"无读数"):knob.Direction<0?"左转":knob.Direction>0?"右转":"静止";
            string value=knob.Position.HasValue && full?" "+knob.Position.Value.ToString("0%"):"";
            return name+value+" "+state;
        }
        void DrawStatus(Graphics g,RectangleF area,float y,string chain,string status,bool near){
            string gapText=chain.Length>0 && status.Length>0?"    ":"";
            float chainWidth=g.MeasureString(chain+gapText,small,int.MaxValue,withSpaces).Width;
            float total=chainWidth+(status.Length==0?0:g.MeasureString(status,small).Width);
            float x=Math.Max(area.Left,area.Left+(area.Width-total)/2);
            using(var white=new SolidBrush(Palette.Text))using(var accent=new SolidBrush(near?Palette.Blue:Palette.Text)){
                if(chain.Length>0)g.DrawString(chain,small,white,x,y);
                if(status.Length>0)g.DrawString(status,small,accent,new RectangleF(x+chainWidth,y,area.Right-x-chainWidth,TextRow),trimmedLine);
            }
        }
        // Inks of the straight track, an analysis view drawn like a chart editor rather than like the game.
        internal static class Ink {
            internal static readonly Color Track=Color.FromArgb(3,3,4),Lane=Color.FromArgb(58,58,60),
                LeftLane=Color.FromArgb(0,28,40),RightLane=Color.FromArgb(46,0,22),
                LeftEdge=Color.FromArgb(70,130,148),RightEdge=Color.FromArgb(130,68,98),
                Beat=Color.FromArgb(30,255,255,255),Measure=Color.FromArgb(120,255,255,255),MeasureText=Color.FromArgb(170,170,172),
                BtChip=Palette.Text,FxChip=Color.FromArgb(232,124,30),
                BtHold=Color.FromArgb(64,230,235,237),BtHoldEdge=Color.FromArgb(150,230,235,237),
                FxHold=Color.FromArgb(215,150,88,32),FxHoldEdge=Color.FromArgb(230,190,128,64),
                LampOff=Color.FromArgb(24,29,36),LampEdge=Color.FromArgb(84,95,108),FxEdge=Color.FromArgb(138,100,66),
                LeftLaser=Color.FromArgb(30,190,245),RightLaser=Color.FromArgb(245,70,170),LeftRim=Color.FromArgb(60,205,245),RightRim=Color.FromArgb(250,110,200);
            internal const int LaserBody=175;
        }
        // Holds keep their whole length on review; the demo consumes them at the judgement line, as the game does.
        static void DrawHolds(Graphics g,Frame frame,float left,float unit,float top,float bottom,float near,Func<double,float> y){
            using(var bt=new SolidBrush(Ink.BtHold))using(var btEdge=new Pen(Ink.BtHoldEdge))
            using(var fx=new SolidBrush(Ink.FxHold))using(var fxEdge=new Pen(Ink.FxHoldEdge)){
                foreach(var n in frame.Objects){
                    if(n.Lane>=6 || n.Tick || n.End<=n.Time)continue;
                    float from=Math.Max(top,y(n.End)),to=Math.Min(Math.Min(near,bottom),y(n.Time));
                    if(from>=to)continue;
                    bool isFx=n.Lane>=4;
                    var head=ButtonHead(left,unit,n.Lane,to);
                    float inset=head.Width*(isFx?.06f:.12f),x0=head.Left+inset,x1=head.Right-inset;
                    g.FillRectangle(isFx?fx:bt,x0,from,x1-x0,to-from);
                    var edge=isFx?fxEdge:btEdge;g.DrawLine(edge,x0,from,x0,to);g.DrawLine(edge,x1,from,x1,to);
                }
            }
        }
        void DrawLaserMisses(Graphics g,RectangleF track,RectangleF bounds,Frame f,Func<double,float> y,TrackProjection camera){
            float[] previous={float.PositiveInfinity,float.PositiveInfinity};
            foreach(var m in f.LaserMisses){
                float py=y(m.Time);if(py<track.Top || py>track.Bottom)continue;
                int side=m.Lane-6;
                float x=Math.Max(bounds.Left+5,Math.Min(bounds.Right-5,track.Left+track.Width/2+(m.X-.5f)*PreviewHighway.LaserRange(track.Width)*(m.Wide?2:1)*camera.ScaleAt(py)));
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
        // Dark lanes with the BT area edged in the laser colours, faint beat lines and brighter bar lines across the
        // laser margins. Without a chart (the overlay) every fourth beat stands in for the bar line.
        static void DrawGrid(Graphics g,RectangleF track,float margin,Frame f,double now,Func<double,float> y){
            var area=RectangleF.FromLTRB(track.Left-margin,track.Top,track.Right+margin,track.Bottom);
            using(var bg=new SolidBrush(Ink.Track))g.FillRectangle(bg,track);
            using(var l=new SolidBrush(Ink.LeftLane))using(var r=new SolidBrush(Ink.RightLane)){
                g.FillRectangle(l,area.Left,area.Top,margin,area.Height);g.FillRectangle(r,track.Right,area.Top,margin,area.Height);
            }
            double start=now-f.Behind-.15,end=now+f.Ahead+.15;
            using(var beat=new Pen(Ink.Beat))using(var bar=new Pen(Ink.Measure)){
                var measures=Measures(f);
                if(f.Tempo==null){
                    for(double t=Math.Floor(start*2)/2;t<=end;t+=.5)g.DrawLine(beat,track.Left,y(t),track.Right,y(t));
                }else{
                    double first=Math.Floor(f.Tempo.BeatAt(start)),last=f.Tempo.BeatAt(end);
                    double step=Math.Max(1,Math.Ceiling((last-first)/60));
                    for(double b=first;b<=last;b+=step){
                        float py=y(f.Tempo.TimeAt(b));
                        if(measures.Length==0 && step==1 && ((long)b&3)==0)g.DrawLine(bar,area.Left,py,area.Right,py);
                        else g.DrawLine(beat,track.Left,py,track.Right,py);
                    }
                }
                foreach(var row in MeasureRows(measures,start,end,y))g.DrawLine(bar,area.Left,row.Value,area.Right,row.Value);
            }
            using(var lane=new Pen(Ink.Lane))
                for(int k=1;k<4;k++){float x=track.Left+k*track.Width/4;g.DrawLine(lane,x,track.Top,x,track.Bottom);}
            // The edges are muted, so a laser running along an edge stays distinct.
            using(var blue=new Pen(Ink.LeftEdge))using(var pink=new Pen(Ink.RightEdge)){
                foreach(float x in new[]{area.Left,track.Left})g.DrawLine(blue,x,area.Top,x,area.Bottom);
                foreach(float x in new[]{track.Right,area.Right-1})g.DrawLine(pink,x,area.Top,x,area.Bottom);
            }
        }
        static double[] Measures(Frame f){
            var chart=f.ReplayChart??f.PreviewChart;
            return chart==null?new double[0]:chart.Measures;
        }
        // Bar lines in view as (bar number, row); Measures[k] starts bar k+1.
        static IEnumerable<KeyValuePair<int,float>> MeasureRows(double[] measures,double start,double end,Func<double,float> y){
            int k=Array.BinarySearch(measures,start);if(k<0)k=~k;
            for(;k<measures.Length && measures[k]<=end;k++)yield return new KeyValuePair<int,float>(k+1,y(measures[k]));
        }
        void DrawMeasureNumbers(Graphics g,RectangleF area,Frame f,double now,Func<double,float> y){
            using(var ink=new SolidBrush(Ink.MeasureText)){
                float lineHeight=small.GetHeight(g);
                foreach(var row in MeasureRows(Measures(f),now-f.Behind-.15,now+f.Ahead+.15,y)){
                    if(row.Value<area.Top+lineHeight/2 || row.Value>area.Bottom)continue;
                    string text=row.Key.ToString(CultureInfo.InvariantCulture);
                    g.DrawString(text,small,ink,area.Left-4-g.MeasureString(text,small).Width,row.Value-lineHeight/2);
                }
            }
        }
        static RectangleF ButtonHead(float left,float unit,int lane,float y){
            bool fx=lane>=4;
            float cx=left+(fx?(lane-4)*2+1:lane+.5f)*unit;
            float width=(fx?1.84f:.66f)*unit,height=4;
            return new RectangleF(cx-width/2,y-height/2,width,height);
        }
        readonly int[][] laserProfiles=new int[4][];
        LaserLightSurface laserSurface,inputLaserSurface;

        LaserLightSurface GetLaserSurface(ref LaserLightSurface surface){
            if(laserProfiles[0]==null)BuildLaserProfiles();
            if(surface==null)surface=new LaserLightSurface(laserProfiles);
            return surface;
        }
        // Like a chart editor: a translucent body between two saturated rims. Overlapping lasers still add up.
        void BuildLaserProfiles(){
            for(int i=0;i<laserProfiles.Length;i++){
                var tint=i<2?Ink.LeftLaser:Ink.RightLaser;var rim=i<2?Ink.LeftRim:Ink.RightRim;
                var profile=new int[64];
                for(int p=0;p<profile.Length;p++)
                    profile[p]=LaserLightSurface.Emission(p<12 || p>51?rim:Color.FromArgb(Ink.LaserBody,tint));
                laserProfiles[i]=profile;
            }
        }
        void DrawInputTrack(Graphics target,RectangleF track,RectangleF bounds,Frame f,double now,double origin,TrackProjection camera,
            RectangleF? laserBounds=null){
            Func<double,float> y=t=>camera.Row(f.ScrollDepth(t,origin));
            LaserLightSurface light=f.Review && f.SideLasers.Length>0?GetLaserSurface(ref inputLaserSurface):null;
            Graphics g=light==null?target:light.Begin(laserBounds??bounds);
            if(light!=null)g.SetClip(bounds);
            DrawGrid(g,track,LaneMargin(track.Width),f,now,y);
            if(!InputOnly)DrawJudgeGlow(g,bounds.Left,bounds.Right,y(now));
            if(light!=null){
                light.Flush();
                PreviewHighway.DrawLasers(light,f,f.SideLasers,track.Left+track.Width/2,PreviewHighway.LaserRange(track.Width),origin,camera);
                light.Present(target);
            }
            DrawButtonInputs(target,track,f,now,y);
            float judge=y(now);
            if(InputOnly)using(var line=new Pen(Palette.Mint,1))target.DrawLine(line,track.Left,judge,track.Right,judge);
            else DrawJudgeLine(target,bounds.Left,bounds.Right,judge);
            if(f.MissedButtons.Length==0)return;
            float unit=track.Width/4;
            if(unit<2)return;
            Color red=Color.FromArgb(255,91,102);
            var tag=TagBitmap(target,"ERR",small,red);
            float tagScale=Math.Min(1,(unit-1)/tag.Width),tagW=tag.Width*tagScale,tagH=tag.Height*tagScale;
            float chordRow=float.NegativeInfinity;int btMask=0;
            var saved=target.Save();target.SetClip(track,CombineMode.Intersect);
            using(var fill=new SolidBrush(Color.FromArgb(96,red)))
            using(var edge=new Pen(red){DashStyle=DashStyle.Dash}){
                foreach(var note in f.MissedButtons){
                    float row=y(note.Time);
                    var head=ButtonHead(track.Left,unit,note.Lane,row);
                    if(head.Bottom<track.Top || head.Top-2*tagH-4>track.Bottom)continue;
                    float cx=head.Left+head.Width/2;
                    bool fx=note.Lane>=4;
                    if(Math.Abs(row-chordRow)>1){chordRow=row;btMask=0;}
                    if(!fx)btMask|=1<<note.Lane;
                    // BT heads precede FX at the same chart time. Give overlapping chord captions a second row.
                    float tagY=head.Top-tagH-2;
                    if(fx && (btMask&(3<<((note.Lane-4)*2)))!=0)tagY-=tagH+1;
                    target.DrawImage(tag,new RectangleF((float)Math.Round(cx-tagW/2),tagY,tagW,tagH),
                        new RectangleF(0,0,tag.Width,tag.Height),GraphicsUnit.Pixel);
                    target.FillRectangle(fill,head);
                    target.DrawRectangle(edge,head.Left,head.Top,head.Width-1,head.Height-1);
                }
            }
            target.Restore(saved);
        }
        void DrawButtonInputs(Graphics g,RectangleF track,Frame f,double now,Func<double,float> y){
            if(!f.HasKeys){
                string hint=f.Recording?"等候手台输入":f.Review?"此记录没有原始按键":"试打时显示实际按键";
                using(var ink=new SolidBrush(Palette.Muted))g.DrawString(hint,small,ink,new RectangleF(track.Left+4,track.Top+7,track.Width-8,track.Height/2));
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
                    canvas.Clear(Ink.Track);canvas.DrawString(text,font,ink,new PointF(1,0),StringFormat.GenericTypographic);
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
        static readonly StringFormat trimmedLine=new StringFormat{FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter};
    }
}
