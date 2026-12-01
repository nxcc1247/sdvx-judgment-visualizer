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
        public double HiSpeed,FixedLane;
        public long Stamp;
        public bool Moving, Strict, KnobTargets, Review;
        public KeySpan[] Presses=new KeySpan[0];
        public KeyAction[] InputEdges=new KeyAction[0];
        public readonly HashSet<Note> MissedHeads=new HashSet<Note>();
        public double CaptureStart,CaptureEnd;
        public bool HasKeys,Recording;
        public InputSide Side;
        public void ReadInputTrack(Chart chart,bool recording){
            Recording=recording;HasKeys=chart.Keys.Count>0;
            if(!HasKeys)return;
            CaptureStart=chart.Keys[0].Time;
            CaptureEnd=recording?Time:chart.EndOfTake>0?chart.EndOfTake:chart.Keys[chart.Keys.Count-1].Time;
            double from=Time-Behind-.15,to=Math.Min(CaptureEnd,Time+Ahead+.15);
            Presses=chart.PressesBetween(from,to);
            InputEdges=chart.ActionsBetween(from,to).ToArray();
            foreach(var n in Notes)if(chart.MissedHead(n,CaptureEnd))MissedHeads.Add(n);
        }
        public double ScreenTime {get{return Time+(Moving?Math.Min(.12,Math.Max(0,(Stopwatch.GetTimestamp()-Stamp)/(double)Stopwatch.Frequency)):0);}}
        public double Units(double t){return FixedLane>0?t*FixedLane/60:Tempo==null?t*ScrollSpeed*8/2.6:Tempo.BeatAt(t)*HiSpeed;}
        double TimeAt(double u){return FixedLane>0?u*60/FixedLane:Tempo==null?u*2.6/(8*ScrollSpeed):Tempo.TimeAt(u/HiSpeed);}
        public double Ahead {get{return TimeAt(Units(Time)+8)-Time;}}
        public double Behind {get{return Time-TimeAt(Units(Time)-8*.55/2.6);}}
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
    internal class Highway : Control {
        bool CompareInputs {get{return Width>=300;}}
        Frame current;
        readonly ToolTip noteTip=new ToolTip{InitialDelay=120,ReshowDelay=50,AutoPopDelay=11000};
        readonly List<KeyValuePair<RectangleF,Note>> noteAreas=new List<KeyValuePair<RectangleF,Note>>();
        readonly List<KeyValuePair<RectangleF,KeyAction>> inputAreas=new List<KeyValuePair<RectangleF,KeyAction>>();
        string hoverText;
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            string text="";
            for(int i=noteAreas.Count-1;i>=0;i--){
                if(!noteAreas[i].Key.Contains(e.Location))continue;
                var n=noteAreas[i].Value;
                text=Chart.Lanes[n.Lane]+"  "+(Current.MissedHeads.Contains(n)?"漏按":n.DisplayGrade(Current.Strict))+(n.Offset.HasValue?"  "+TimingLabel(n.Offset.Value):"")+
                    "\n谱面 "+TimeSpan.FromSeconds(n.Time).ToString(@"mm\:ss\.fff");
                if(n.Offset.HasValue && n.Hit.HasValue)
                    text+="\n"+(n.Grade=="估算"?"按下 ":"判定 ")+TimeSpan.FromSeconds(n.Hit.Value).ToString(@"mm\:ss\.fff");
                break;
            }
            foreach(var area in inputAreas){
                if(!area.Key.Contains(e.Location))continue;
                var a=area.Value;text=a.ToString();
                if(a.TargetTime.HasValue)text+="\n谱面 "+TimeSpan.FromSeconds(a.TargetTime.Value).ToString(@"mm\:ss\.fff");
                break;
            }
            if(text!=hoverText){hoverText=text;noteTip.SetToolTip(this,text);}
        }
        readonly AutoResetEvent wake=new AutoResetEvent(false);
        int pending;
        IntPtr paintWindow;
        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr hwnd,IntPtr rect,bool erase);
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);lock(wake)paintWindow=Handle;Schedule();}
        protected override void OnHandleDestroyed(EventArgs e){
            lock(wake){paintWindow=IntPtr.Zero;Interlocked.Exchange(ref pending,0);}base.OnHandleDestroyed(e);
        }
        volatile bool animating,ending;
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        public Frame Current {get{return current;}set{current=value;Schedule();if(!animating)Invalidate();}}
        void Schedule(){
            bool on=IsHandleCreated && Visible && current!=null && current.Moving;
            if(on==animating || ending)return;animating=on;wake.Set();
        }
        void RenderLoop(){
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
        readonly Font small=new Font("Microsoft YaHei UI",9), mono=new Font("Consolas",10,FontStyle.Bold);
        readonly Font timingFont=new Font("Microsoft YaHei UI",10,FontStyle.Bold);
        protected override void Dispose(bool disposing){if(disposing && !ending){current=null;animating=false;lock(wake){ending=true;wake.Set();}small.Dispose();mono.Dispose();timingFont.Dispose();noteTip.Dispose();}base.Dispose(disposing);}
        public Highway(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Palette.Bg;TabStop=false;
            new Thread(RenderLoop){Name="Voltex display clock",IsBackground=true}.Start();VisibleChanged+=delegate{Schedule();};}
        protected override void OnPaint(PaintEventArgs e){
            try{DrawFrame(e.Graphics);}finally{Interlocked.Exchange(ref pending,0);}
        }
        void DrawFrame(Graphics g){
            noteAreas.Clear();inputAreas.Clear();var f=Current; g.Clear(Palette.Bg); if(f==null || Height<100 || Width<140)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float keySize=(float)Math.Floor(Math.Max(19,Math.Min(54,Math.Min((Width-18)/5.2f,Height*.064f))));
            float dialRadius=Math.Max(9,keySize*.30f),fxHeight=Math.Max(14,keySize*.47f);
            float deckHeight=2*dialRadius+keySize+fxHeight+45;
            float top=31,bottom=Height-deckHeight-24,h=bottom-top;
            if(h<45)return;
            float gap=(float)Math.Round(Math.Min(40,Width*.04f));
            float available=CompareInputs?(Width-18-2*gap)/3:Width-18;
            float w=(float)Math.Floor(Math.Min(available,Math.Min(290,h*.38f)));
            float left=(Width-w)/2f,right=left+w;
            float inputLeft=f.Side==InputSide.Left?left-gap-w:right+gap;
            bool showInput=CompareInputs && f.Side!=InputSide.Hidden;
            double now=f.ScreenTime,units=f.Units(now);
            float unit=w/4,scale=h/(8+8*.55f/2.6f),judge=top+8*scale;
            Func<double,float> y=t=>judge-(float)(f.Units(t)-units)*scale;
            using(var muted=new SolidBrush(Palette.Muted))
            using(var white=new SolidBrush(Palette.Text)) using(var mint=new Pen(Palette.Mint,2)){
                float infoLeft=Math.Max(6,Math.Min(left,(Width-276)/2));
                string time=Chart.Clock(now);
                var track=new RectangleF(left,top,w,h);
                if(CompareInputs){
                    g.DrawString("主轨 · 谱面",small,white,left,6);
                    if(showInput)g.DrawString("副轨 · 实际按键",small,white,inputLeft,6);
                    if(w>=145)g.DrawString(time,mono,muted,right-g.MeasureString(time,mono).Width,7);
                }else{
                    g.DrawString(f.KnobTargets?f.Source+" · 谱面旋钮":f.Source,small,muted,new RectangleF(infoLeft,5,Width-2*infoLeft-61,22));
                    g.DrawString(time,mono,white,Width-infoLeft-g.MeasureString(time,mono).Width,7);
                }
                var old=g.Save();g.SetClip(track,CombineMode.Intersect);
                DrawGrid(g,track,f,now,y);
                foreach(var n in f.Lasers){
                    float x1=left+w*n.X,x2=left+w*n.EndX;
                    Color ink=n.Lane==6?Palette.Blue:Palette.Pink;
                    using(var p=new Pen(ink,Math.Max(4,w*.035f)))
                        g.DrawLine(p,x1,y(n.Time),x2,y(n.End));
                }
                foreach(var n in f.Lasers){
                    if(Math.Abs(n.EndX-n.X)<.0001)continue;
                    float y1=y(n.Time),y2=y(n.End),a=Math.Max(top,Math.Min(y1,y2)),b=Math.Min(bottom,Math.Max(y1,y2));
                    if(b<a)continue;
                    float py=(a+b)/2,portion=y1==y2?.5f:(py-y1)/(y2-y1);
                    Arrow(g,left+w*(n.X+(n.EndX-n.X)*portion),py,Math.Sign(n.EndX-n.X),12);
                }
                using(var trace=new Pen(Palette.Mint,3))using(var ring=new Pen(Palette.Mint,1.5f)){
                    foreach(var k in f.Presses){
                        float px=k.Lane<4?left+(k.Lane+.08f)*unit:left+((k.Lane-4)*2+.94f)*unit;
                        float down=y(k.Start),up=y(k.End);
                        g.DrawLine(trace,px,down,px,up);
                        if(k.Press)g.DrawLine(trace,px-3,down,px+4,down);
                        if(k.Release)g.DrawEllipse(ring,px-3,up-3,6,6);
                    }
                }
                float[] lastLabel={float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity,
                                   float.PositiveInfinity,float.PositiveInfinity};
                foreach(var n in f.Objects){
                    bool fx=n.Lane==4 || n.Lane==5;
                    float py=y(n.Time);
                    var head=n.Lane<6?ButtonHead(left,unit,n.Lane,py):
                        new RectangleF(left+(n.Lane==6?.08f:.92f)*w-.11f*unit,py-2.5f,.22f*unit,5);
                    float px=head.X,nw=head.Width,center=px+nw/2;
                    var c=n.Lane>=6?(n.Lane==6?Palette.Blue:Palette.Pink):fx?Palette.FxOrange:Palette.Text;
                    float thickness=head.Height,headTop=head.Top;
                    if(n.End>n.Time){
                        float y0=Math.Max(top,y(n.End)),y1=Math.Min(bottom,headTop);
                        if(y1>y0)using(var b=new SolidBrush(c))g.FillRectangle(b,px,y0,nw,y1-y0);
                    }
                    using(var b=new SolidBrush(c))g.FillRectangle(b,px,headTop,nw,thickness);
                    using(var p=new Pen(Palette.Bg))g.DrawRectangle(p,px,headTop,nw,thickness);
                    if(CompareInputs && f.MissedHeads.Contains(n)){
                        if(py>=top && py<bottom){
                            DrawTag(g,"漏按",small,Palette.Pink,px,py+2,left,right);
                            noteAreas.Add(new KeyValuePair<RectangleF,Note>(new RectangleF(px,py-6,nw,24),n));
                        }
                    }else if(n.Hit.HasValue && (f.Review || n.Hit.Value<=now) && n.Chip){
                        var cc=Palette.HitColor(n);
                        if(f.Review && py>=top && py<=bottom)
                            noteAreas.Add(new KeyValuePair<RectangleF,Note>(new RectangleF(px,py-12,nw,29),n));
                        if(n.Offset.HasValue){
                            float pos=y(n.Time+n.Offset.Value/1000);
                            using(var p=new Pen(cc,3))g.DrawLine(p,px+1,pos,px+nw-1,pos);
                        }else if(n.Grade.Contains("MISS"))using(var p=new Pen(cc,2)){
                            g.DrawLine(p,center-4,py-4,center+4,py+4);g.DrawLine(p,center+4,py-4,center-4,py+4);
                        }
                        if(py>top && py+17<bottom && lastLabel[n.Lane]-py>17){
                            string tag=f.Review && n.Offset.HasValue?TimingLabel(n.Offset.Value):n.DisplayGrade(f.Strict).Replace("S-CRITICAL","S-CRIT").Replace("CRITICAL","CRIT").Replace("ERROR (MISS)","MISS");
                            float labelWidth=f.Review?Math.Max(nw,unit-2):nw;
                            Font labelFont=f.Review && unit>=54?timingFont:small;
                            if(f.Review && g.MeasureString(tag,labelFont).Width>labelWidth && tag.EndsWith("ms"))
                                tag=tag.Substring(0,tag.Length-2);
                            DrawTag(g,tag,labelFont,cc,px,py+2,left,right);
                            if(f.Review && n.Offset.HasValue && py>top+16 && lastLabel[n.Lane]-py>37){
                                string grade=n.DisplayGrade(f.Strict).Replace("S-CRITICAL","S-CRIT").Replace("CRITICAL","CRIT");
                                if(grade=="S-CRIT" && labelWidth<48)grade="S-C";
                                DrawTag(g,grade,mono,Palette.Text,px,py-16,left,right);
                            }
                            lastLabel[n.Lane]=py;
                        }
                    }
                }
                g.DrawLine(mint,left,judge,right,judge);
                foreach(var a in f.KeyActions){
                    if(f.Review && !a.Problem)continue;
                    float py=y(a.Time);if(py<top || py>bottom)continue;
                    float px=a.Lane<4?left+(a.Lane+.82f)*unit:left+((a.Lane-4)*2+.15f)*unit;
                    using(var p=new Pen(a.Problem?Palette.Pink:Palette.Mint,2)){
                        if(a.Problem){g.DrawLine(p,px-3,py-3,px+3,py+3);g.DrawLine(p,px-3,py+3,px+3,py-3);}
                        else if(a.Down)g.DrawLine(p,px-3,py,px+3,py);else g.DrawEllipse(p,px-2,py-2,4,4);
                    }
                }
                for(int i=0;i<6;i++)if((f.Mask&(1<<i))!=0){
                    float x=i<4?left+i*unit:left+(i-4)*2*unit;
                    using(var b=new SolidBrush(i<4?Color.FromArgb(185,Palette.Mint):Palette.FxOrange))
                        g.FillRectangle(b,x+2,judge+(i<4?2:8),(i<4?unit:2*unit)-4,5);
                }
                // A physical encoder can wrap, so its direction is shown separately from the chart laser.
                if(!f.KnobTargets){
                    if(f.Knobs.Left.Direction!=0)Arrow(g,left+17,judge-12,f.Knobs.Left.Direction,15);
                    if(f.Knobs.Right.Direction!=0)Arrow(g,right-17,judge-12,f.Knobs.Right.Direction,15);
                }
                g.Restore(old);
                if(showInput){
                    track.X=inputLeft;
                    old=g.Save();g.SetClip(track,CombineMode.Intersect);
                    DrawGrid(g,track,f,now,y);
                    DrawInputTrack(g,track,f,now,y);
                    g.DrawLine(mint,track.Left,judge,track.Right,judge);
                    g.Restore(old);
                }
                float pitch=keySize*1.26f,deckLeft=(Width-4*pitch)/2;
                float dialY=bottom+9+dialRadius;
                DrawKnob(g,"VOL-L",f.Knobs.Left,Palette.Blue,deckLeft+pitch,dialY,dialRadius,2*pitch);
                DrawKnob(g,"VOL-R",f.Knobs.Right,Palette.Pink,deckLeft+3*pitch,dialY,dialRadius,2*pitch);
                float keyY=dialY+dialRadius+22,fxY=keyY+keySize+5;
                for(int i=0;i<4;i++){
                    float cx=deckLeft+(i+.5f)*pitch;
                    DrawKey(g,new RectangleF(cx-keySize/2,keyY,keySize,keySize),i,f);
                }
                for(int i=0;i<2;i++){
                    float cx=deckLeft+(1+i*2)*pitch;
                    DrawKey(g,new RectangleF(cx-keySize*.73f,fxY,keySize*1.46f,fxHeight),4+i,f);
                }
                g.DrawString(CompareInputs && w<145?time+"  "+f.Latest:f.Latest,small,white,infoLeft,Height-20);
            }
        }
        static void DrawGrid(Graphics g,RectangleF track,Frame f,double now,Func<double,float> y){
            using(var bg=new SolidBrush(Palette.Panel))g.FillRectangle(bg,track);
            using(var grid=new Pen(Palette.Edge)){
                for(int k=0;k<=4;k++){
                    float x=track.Left+k*track.Width/4;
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
        void DrawInputTrack(Graphics g,RectangleF track,Frame f,double now,Func<double,float> y){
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
                double delta=a.TargetTime.HasValue?(a.Time-a.TargetTime.Value)*1000:0;
                Color ink=a.Problem?Palette.Pink:Math.Abs(delta)<.5?Palette.Mint:delta<0?Palette.Blue:Palette.Amber;
                if(a.TargetTime.HasValue){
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
                string label=a.Marker??TimingLabel(delta);
                if(!a.Down && a.Problem && a.TargetTime.HasValue)label+=Math.Abs(delta).ToString("0")+"ms";
                DrawTag(g,label,small,ink,head.Left,py+3,track.Left,track.Right);
                lastLabel[a.Lane]=py;
            }
        }
        static void DrawTag(Graphics g,string text,Font font,Color color,float x,float y,float left,float right){
            var size=g.MeasureString(text,font,PointF.Empty,StringFormat.GenericTypographic);
            x=Math.Max(left,Math.Min(x,right-size.Width-2));
            using(var back=new SolidBrush(Color.FromArgb(228,Palette.Bg)))g.FillRectangle(back,x,y,size.Width+2,size.Height);
            using(var ink=new SolidBrush(color))g.DrawString(text,font,ink,new PointF(x+1,y),StringFormat.GenericTypographic);
        }
        internal static string TimingLabel(double ms){
            if(Math.Abs(ms)<.5)return "准";
            return (ms<0?"早":"晚")+Math.Abs(ms).ToString("0")+"ms";
        }
        void DrawKey(Graphics g,RectangleF box,int lane,Frame f){
            bool fx=lane>=4,down=(f.Mask&(1<<lane))!=0;
            Color rim=fx?Color.FromArgb(174,119,76):Color.FromArgb(147,161,172);
            using(var fill=new SolidBrush(down?(fx?Palette.FxOrange:Palette.Text):Palette.Panel))
            using(var border=new Pen(down?(fx?Palette.Amber:Palette.Text):rim,down?2:1)){
                g.FillRectangle(fill,box);g.DrawRectangle(border,box.X,box.Y,box.Width,box.Height);
            }
            string name=fx?Chart.Lanes[lane]:((char)('A'+lane)).ToString();
            TextRenderer.DrawText(g,name,mono,Rectangle.Round(box),down && !fx?Palette.Bg:Palette.Text,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
            if(!down && (f.TapMask&(1<<lane))!=0)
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
            var bounds=Rectangle.Round(new RectangleF(cx-width/2,cy+radius+1,width,19));
            TextRenderer.DrawText(g,name+value+" "+state,small,bounds,
                knob.Direction==0?color:knob.Direction<0?Palette.TurnLeft:Palette.TurnRight,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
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
