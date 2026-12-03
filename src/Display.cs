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
        // In-process playback can sample the recorded hand state on the display
        // clock, between the less frequent chart-window/IPC snapshots.
        public Chart ReplayChart {get;set;}
        internal Chart PreviewChart {get;set;}
        internal int ButtonMaskAt(double at){return ReplayChart!=null?ReplayChart.MaskAt(at):PreviewChart!=null?PreviewChart.PreviewMaskAt(at):Mask;}
        internal PreviewChain PreviewChain {get;set;}
        public KeySpan[] Presses=new KeySpan[0];
        public KeyAction[] InputEdges=new KeyAction[0];
        public LaserMiss[] LaserMisses=new LaserMiss[0];
        internal ReplayLaserPart[] SideLasers=new ReplayLaserPart[0];
        internal bool WideSideLasers;
        public LaserOutcome[] LaserOutcomes=new LaserOutcome[0];
        public readonly HashSet<Note> MissedHeads=new HashSet<Note>();
        public double CaptureStart,CaptureEnd;
        public bool HasKeys,Recording;
        public InputSide Side;
        public void ReadInputTrack(Chart chart,bool recording){
            Recording=recording;HasKeys=chart.Keys.Count>0;
            double begin=Time-Math.Max(1.5,Behind)-.15,end=Time+Ahead+.15;
            if(Review && !recording){
                if(Side!=InputSide.Hidden){
                    var lasers=chart.ReplayChain.SideLasers;
                    WideSideLasers=lasers.Wide;SideLasers=lasers.Between(begin,end).ToArray();
                }
                LaserOutcomes=chart.ReplayChain.LasersBetween(begin,end).ToArray();
                LaserMisses=LaserOutcomes.Where(o=>!o.Hit).Select(o=>new LaserMiss{Lane=o.Lane,Time=o.Target,X=o.X,Wide=o.Wide}).ToArray();
            }else if(recording)LaserMisses=chart.LaserMisses(begin,end,Time).ToArray();
            if(!HasKeys)return;
            CaptureStart=chart.Keys[0].Time;
            CaptureEnd=recording?Time:chart.EndOfTake>0?chart.EndOfTake:chart.Keys[chart.Keys.Count-1].Time;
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
                if(Scroll==null && LaserOutcomes.Length==0)return ms.ToArray();
                var rates=Scroll!=null?Scroll.Points:Tempo!=null?Tempo.Points:new[]{new TempoPoint{Bpm=120}};
                b.Write(rates.Length);
                foreach(var p in rates){b.Write(p.Time);b.Write(p.Bpm);}
                b.Write(Scroll!=null);
                b.Write(LaserOutcomes.Length);
                foreach(var o in LaserOutcomes){b.Write((byte)o.Lane);b.Write(o.Time);b.Write(o.Hit);}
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
                        string marker=b.ReadString();if(marker.Length>0)a.Marker=marker;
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
            try{while(!ending){
                if(!animating){wake.WaitOne();continue;}
                long stamp=Stopwatch.GetTimestamp();
                if(DwmFlush()!=0 || Stopwatch.GetTimestamp()-stamp<Stopwatch.Frequency/500)wake.WaitOne(5);
                if(!animating || ending || Interlocked.Exchange(ref pending,1)!=0)continue;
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
        internal static Rectangle FloatingInput(Size area,Rectangle main,InputSide side,float judge,PointF? dragged){
            int gap=Math.Max(4,(int)Math.Round(main.Width*.018f));
            int w=Math.Max(1,(int)Math.Round(Math.Min(main.Width*.24f,main.Height*.15f)));
            bool left=side==InputSide.Left;
            int room=left?main.Left:area.Width-main.Right;
            bool outside=room>=w+gap*2;
            if(!outside)w=Math.Max(1,(int)Math.Round(Math.Min(w,main.Width*.19f)));
            int h=Math.Max(1,(int)Math.Round(Math.Min(w*2.25f,main.Height*.32f)));
            int x=outside?(left?main.Left-gap-w:main.Right+gap):(left?gap:area.Width-gap-w);
            // In the side margin the two judgement lines align. On a portrait screen
            // the compact inset sits below the song HUD and above the judgement line.
            int y=main.Top+(int)Math.Round(outside?main.Height*judge-InputJudge(h):main.Height*.30f);
            int mx=Math.Max(0,area.Width-w),my=Math.Max(0,area.Height-h);
            if(dragged.HasValue){x=(int)Math.Round(dragged.Value.X*mx);y=(int)Math.Round(dragged.Value.Y*my);}
            return new Rectangle(Math.Max(0,Math.Min(mx,x)),Math.Max(0,Math.Min(my,y)),w,h);
        }
        internal static int InputJudge(int height){return (int)Math.Round(height/1.21);}
    }

    internal class Highway : Control {
        // Normal desktop review is the reference layout. Fit the complete canvas
        // once, so the camera, deck, side track and hit testing scale together.
        static readonly Size designSize=new Size(696,655);
        internal bool WorkbenchCanvas {get;set;}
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
                text=Chart.Lanes[n.Lane]+"  "+(Current.MissedHeads.Contains(n)?"MISS":n.Feedback(Current.Strict))+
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
        public Frame Current {get{return current;}set{current=value;Schedule();if(!pacer.Animating)Invalidate();}}
        void Schedule(){pacer.Update(IsHandleCreated && Visible && current!=null && current.Moving);}
        readonly Font small=new Font("Microsoft YaHei UI",9), mono=new Font("Consolas",10,FontStyle.Bold);
        readonly Dictionary<string,Bitmap> tags=new Dictionary<string,Bitmap>();
        protected override void Dispose(bool disposing){if(disposing && !released){released=true;current=null;pacer.Dispose();small.Dispose();mono.Dispose();if(laserErrorFont!=null)laserErrorFont.Dispose();noteTip.Dispose();foreach(var tag in tags.Values)tag.Dispose();foreach(var strip in laserStrips)if(strip!=null)strip.Dispose();if(laserSurface!=null)laserSurface.Dispose();}base.Dispose(disposing);}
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
                var track=new RectangleF(0,0,Width,Height);
                double time=f.ScreenTime,origin=f.Units(time);
                Func<double,float> row=t=>InputJudge*f.ScrollDepth(t,origin);
                DrawGrid(g,track,f,time,row);DrawInputTrack(g,track,f,time,row);
                using(var line=new Pen(Palette.Mint))g.DrawLine(line,0,InputJudge,Width,InputJudge);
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
                    if(laserStrips[0]==null)SetLaserSkin(null);
                    if(laserSurface==null)laserSurface=new LaserLightSurface(laserProfiles);
                    light=laserSurface;g=light.Begin(mainClip);g.SetClip(mainClip);
                }
                DrawGrid(g,track,f,now,y);
                if(demo)DrawPreviewHolds(g,f,left,unit,top,judge,y);
                if(light!=null){
                    light.Flush();
                    PreviewHighway.DrawLasers(light,f,left+w/2,w,f.TimeAt(units+Frame.LaneUnits*(1-camera.FootTravel)),f.TimeAt(units+Frame.LaneUnits),units,camera);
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
                    string grade=f.MissedHeads.Contains(n)?"MISS":n.Hit.HasValue?n.Feedback(f.Strict):"";
                    if(grade=="")continue;
                    float x=left+w/2+(head.Left-left-w/2)*camera.ScaleAt(py);
                    Color ink=grade=="MISS"?Palette.Pink:grade=="CRITICAL"?Color.PaleGoldenrod:Palette.Amber;
                    float tagWidth=grade=="CRITICAL"?65:grade=="MISS"?46:35;
                    float tx=Math.Max(mainClip.Left,Math.Min(mainClip.Right-tagWidth,x)),ty=py+2;
                    var box=new RectangleF(tx,ty,tagWidth,16);
                    if(labels.Exists(box.IntersectsWith)){box.Y=py-18;ty=box.Y;}
                    if(box.Top>=top && box.Bottom<=bottom && !labels.Exists(box.IntersectsWith)){
                        labels.Add(box);DrawTag(g,grade=="MISS"?"ERROR":grade,small,ink,tx,ty,mainClip.Left,mainClip.Right);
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
                DrawLaserMisses(g,track,mainClip,f,y,camera);
                if(light!=null){light.Present(target);g=target;}
                g.Restore(old);
                if(showInput){
                    track.X=inputLeft;track.Width=sideWidth;
                    old=g.Save();g.SetClip(track,CombineMode.Intersect);
                    Func<double,float> sideRow=t=>top+(judge-top)*f.ScrollDepth(t,units);
                    DrawGrid(g,track,f,now,sideRow);
                    DrawInputTrack(g,track,f,now,sideRow);
                    g.DrawLine(mint,track.Left,judge,track.Right,judge);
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
                string status=demo && f.PreviewChain!=null?"CHAIN  "+f.PreviewChain.At(now):f.Latest;
                g.DrawString(CompareInputs && w<145?time+"  "+status:status,small,white,infoLeft,canvasHeight-20);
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
        readonly Bitmap[] laserStrips=new Bitmap[4];
        readonly int[][] laserProfiles=new int[4][];
        LaserLightSurface laserSurface;
        Font laserErrorFont;
        internal void SetLaserSkin(Func<string,Bitmap> source){
            for(int i=0;i<laserStrips.Length;i++){
                bool slam=(i&1)!=0;int lane=6+i/2;
                var image=source==null?null:source(GameLaser.Texture(lane,slam));
                if(laserStrips[i]!=null)laserStrips[i].Dispose();
                var strip=new Bitmap(slam?2:64,slam?64:2);
                var profile=new int[64];
                for(int p=0;p<profile.Length;p++){
                    Color c;
                    if(image!=null){
                        int sx=slam?image.Width/2:p*(image.Width-1)/63;
                        int sy=slam?p*(image.Height-1)/63:image.Height/2;
                        c=image.GetPixel(sx,sy);
                        profile[p]=LaserLightSurface.Emission(c);
                        // The game blends these textures additively. Preserve light on the dark grid
                        // and turn black texels transparent on the GDI surface.
                        int peak=Math.Max(c.R,Math.Max(c.G,c.B));
                        c=peak==0?Color.Transparent:Color.FromArgb(c.A*peak/255,c.R*255/peak,c.G*255/peak,c.B*255/peak);
                    }else{
                        var tint=lane==6?Color.DeepSkyBlue:Color.DeepPink;
                        c=p<6 || p>57?Color.FromArgb(230,ControlPaint.Light(tint)):Color.FromArgb(200,tint);
                        profile[p]=LaserLightSurface.Emission(c);
                    }
                    for(int j=0;j<2;j++)strip.SetPixel(slam?j:p,slam?p:j,c);
                }
                laserStrips[i]=strip;laserProfiles[i]=profile;
            }
        }
        void DrawInputTrack(Graphics g,RectangleF track,Frame f,double now,Func<double,float> y){
            if(!f.Review || f.SideLasers.Length==0){DrawButtonInputs(g,track,f,now,y);return;}
            if(laserStrips[0]==null)SetLaserSkin(null);
            var saved=g.Save();g.SetClip(track,CombineMode.Intersect);
            float unit=(track.Width-2)/((4+GameLaser.Width)*(f.WideSideLasers?2:1)+GameLaser.Width);
            const float inputSlamDepth=.012f;
            float half=unit*GameLaser.Width/2,depth=Math.Max(2,(y(now)-track.Top)*inputSlamDepth);
            Func<Note,float,float> x=(n,pos)=>track.Left+track.Width/2+unit*GameLaser.LaneX(pos,n.Wide);
            using(var sampling=new System.Drawing.Imaging.ImageAttributes()){
                sampling.SetWrapMode(WrapMode.TileFlipXY);
                foreach(var p in f.SideLasers){
                    if(p.Error)continue;
                    var n=p.Segment;int strip=(p.Lane-6)*2;
                    Action<float,float,float,float> paint=(x0,y0,x1,y1)=>{
                        var tex=laserStrips[strip+(y0==y1?1:0)];
                        PointF[] points;
                        if(y0==y1){
                            float a=Math.Min(x0,x1)-half,b=Math.Max(x0,x1)+half;
                            points=new[]{new PointF(a,y0-depth),new PointF(b,y0-depth),new PointF(a,y0)};
                        }else points=new[]{new PointF(x1-half,y1),new PointF(x1+half,y1),new PointF(x0-half,y0)};
                        g.DrawImage(tex,points,new RectangleF(0,0,tex.Width,tex.Height),GraphicsUnit.Pixel,sampling);
                    };
                    if(n.End==n.Time){paint(x(n,n.X),y(n.Time),x(n,n.EndX),y(n.Time));continue;}
                    double aTime=Math.Max(p.Start,now-Math.Max(f.Behind,1.5)-.25),bTime=Math.Min(p.End,now+f.Ahead+.25);
                    if(aTime>=bTime)continue;
                    float lastX=x(n,PreviewHighway.PositionAt(f.Tempo,n,aTime,n.X)),lastY=y(aTime);
                    IEnumerable<double> ends=new[]{bTime};
                    if(n.X!=n.EndX && f.Tempo!=null && (f.Scroll!=null || f.FixedLane>0)){
                        var changes=f.Tempo.ChangesBetween(aTime,bTime);
                        if(f.Scroll!=null)changes=changes.Union(f.Scroll.ChangesBetween(aTime,bTime)).OrderBy(t=>t);
                        ends=changes.Concat(ends);
                    }
                    foreach(double t in ends){
                        float nx=x(n,PreviewHighway.PositionAt(f.Tempo,n,t,n.EndX)),ny=y(t);
                        if(nx!=lastX || ny!=lastY)paint(lastX,lastY,nx,ny);
                        lastX=nx;lastY=ny;
                    }
                }
            }
            DrawButtonInputs(g,track,f,now,y);
            if(f.SideLasers.Any(p=>p.Error))using(var red=new SolidBrush(Color.FromArgb(255,105,96))){
                float px=Math.Max(13,Math.Min(32,(int)(track.Width*.059f)));
                if(laserErrorFont==null || laserErrorFont.Size!=px){
                    if(laserErrorFont!=null)laserErrorFont.Dispose();
                    laserErrorFont=new Font("Consolas",px,FontStyle.Bold,GraphicsUnit.Pixel);
                }
                float labelW=g.MeasureString("ERR",laserErrorFont).Width,labelH=laserErrorFont.Height;
                foreach(var p in f.SideLasers){
                    if(!p.Error || y(p.End)>track.Bottom || y(p.Start)<track.Top)continue;
                    float mid=(Math.Max(track.Top,y(p.End))+Math.Min(track.Bottom,y(p.Start)))/2;
                    float cy=Math.Max(track.Top,Math.Min(track.Bottom-labelH,mid-labelH/2));
                    float cx=p.Segment==null?(p.Lane==6?track.Left:track.Right):x(p.Segment,
                        PreviewHighway.PositionAt(f.Tempo,p.Segment,p.LabelTime,p.Segment.EndX));
                    float tx=Math.Max(track.Left,Math.Min(track.Right-labelW,cx+(p.Lane==6?-labelW:0)));
                    g.DrawString("ERR",laserErrorFont,Brushes.Black,tx+1,cy+1);
                    g.DrawString("ERR",laserErrorFont,red,tx,cy);
                }
            }
            g.Restore(saved);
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
        void DrawTag(Graphics g,string text,Font font,Color color,float x,float y,float left,float right){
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
