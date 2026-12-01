using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class Frame {
        public double Time;
        public int Mask, Corner, Monitor;
        public float ScrollSpeed=1;
        public Knobs Knobs;
        public double Ahead {get{return 2.6/ScrollSpeed;}}
        public double Behind {get{return .55/ScrollSpeed;}}
        public string Source="", Latest="";
        public List<Note> Notes=new List<Note>();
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
            Pink=Color.FromArgb(237,117,180);
        public static Color HitColor(Note n) {
            if(n.Grade.Contains("MISS") || n.Grade.Contains("ERROR"))return Pink;
            if(!n.Offset.HasValue)return Muted;
            if(Math.Abs(n.Offset.Value)<0.5)return Text;
            return n.Offset.Value<0?Blue:Amber;
        }
    }
    internal class Highway : Control {
        public Frame Current {get;set;}
        readonly Font small=new Font("Microsoft YaHei UI",9), mono=new Font("Consolas",10,FontStyle.Bold);
        protected override void Dispose(bool disposing){if(disposing){small.Dispose();mono.Dispose();}base.Dispose(disposing);}
        public Highway(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Palette.Bg;TabStop=false;}
        protected override void OnPaint(PaintEventArgs e){
            var f=Current; var g=e.Graphics; g.Clear(Palette.Bg); if(f==null || Height<100 || Width<140)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float top=31,bottom=Height-85,h=bottom-top;
            if(h<45)return;
            float w=Math.Min(Width-18,Math.Min(290,h*.38f)),left=(Width-w)/2,right=left+w;
            float unit=w/4,scale=(float)(h/(f.Ahead+f.Behind)),judge=top+(float)f.Ahead*scale;
            Func<double,float> y=t=>judge-(float)(t-f.Time)*scale;
            using(var grid=new Pen(Palette.Edge)) using(var muted=new SolidBrush(Palette.Muted))
            using(var white=new SolidBrush(Palette.Text)) using(var mint=new Pen(Palette.Mint,2)){
                float infoLeft=Math.Max(6,Math.Min(left,(Width-276)/2));
                g.DrawString(f.Source,small,muted,new RectangleF(infoLeft,5,Width-2*infoLeft-61,22));
                string time=Chart.Clock(f.Time);
                g.DrawString(time,mono,white,Width-infoLeft-g.MeasureString(time,mono).Width,7);
                var old=g.Save(); g.SetClip(new RectangleF(left,top,w,h));
                using(var b=new SolidBrush(Palette.Panel))g.FillRectangle(b,left,top,w,h);
                for(int k=0;k<=4;k++)g.DrawLine(grid,left+k*unit,top,left+k*unit,bottom);
                for(double t=Math.Floor((f.Time-f.Behind)*2)/2;t<=f.Time+f.Ahead;t+=.5){
                    float py=y(t);g.DrawLine(grid,left,py,right,py);
                }
                foreach(var n in f.Notes.Where(n=>n.Segment)){
                    float x1=left+w*n.X,x2=left+w*n.EndX;
                    using(var p=new Pen(Color.FromArgb(170,n.Lane==6?Palette.Blue:Palette.Pink),Math.Max(4,w*.035f)))
                        g.DrawLine(p,x1,y(n.Time),x2,y(n.End));
                }
                float[] lastLabel={float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity,
                                   float.PositiveInfinity,float.PositiveInfinity};
                foreach(var n in f.Notes.Where(n=>!n.Segment)){
                    bool fx=n.Lane==4 || n.Lane==5;
                    float center=n.Lane<4?left+(n.Lane+.5f)*unit:fx?left+(n.Lane==4?1:3)*unit:left+(n.Lane==6?.08f:.92f)*w;
                    float nw=unit*(fx?1.72f:n.Lane>=6?.22f:.78f),px=center-nw/2,py=y(n.Time);
                    var c=n.Lane>=6?(n.Lane==6?Palette.Blue:Palette.Pink):fx?Palette.Amber:Palette.Text;
                    if(n.End>n.Time){
                        float y0=Math.Max(top,y(n.End)),y1=Math.Min(bottom,py);
                        if(y1>y0)using(var b=new SolidBrush(Color.FromArgb(74,c)))g.FillRectangle(b,px,y0,nw,y1-y0);
                    }
                    using(var p=new Pen(c,n.Tick?1:1.5f))g.DrawRectangle(p,px,py-2,nw,4);
                    if(n.Hit.HasValue && n.Hit.Value<=f.Time && n.Chip){
                        var cc=Palette.HitColor(n);
                        if(n.Offset.HasValue){
                            float pos=y(n.Time+n.Offset.Value/1000);
                            using(var p=new Pen(cc,3))g.DrawLine(p,px+1,pos,px+nw-1,pos);
                        }else if(n.Grade.Contains("MISS"))using(var p=new Pen(cc,2)){
                            g.DrawLine(p,center-4,py-4,center+4,py+4);g.DrawLine(p,center+4,py-4,center-4,py+4);
                        }
                        if(py>top && py+17<bottom && lastLabel[n.Lane]-py>17){
                            string tag=n.Offset.HasValue?Chart.Ms(n.Offset.Value):n.ShortGrade;
                            if(nw>84 && n.Offset.HasValue)tag=n.ShortGrade+" "+tag;
                            if(n.Offset.HasValue && g.MeasureString(tag,small).Width>nw)tag=n.Offset.Value.ToString("+0;-0;0");
                            float tagWidth=Math.Min(nw,g.MeasureString(tag,small).Width+3);
                            using(var back=new SolidBrush(Color.FromArgb(222,Palette.Bg)))g.FillRectangle(back,px,py+3,tagWidth,16);
                            using(var ink=new SolidBrush(cc))g.DrawString(tag,small,ink,new RectangleF(px,py+2,nw,18));
                            lastLabel[n.Lane]=py;
                        }
                    }
                }
                g.DrawLine(mint,left,judge,right,judge);
                for(int i=0;i<6;i++)if((f.Mask&(1<<i))!=0){
                    float x=i<4?left+i*unit:left+(i-4)*2*unit;
                    using(var b=new SolidBrush(Color.FromArgb(185,i<4?Palette.Mint:Palette.Amber)))
                        g.FillRectangle(b,x+2,judge+(i<4?2:8),(i<4?unit:2*unit)-4,5);
                }
                g.Restore(old);
                for(int i=0;i<4;i++){string s=((char)('A'+i)).ToString();g.DrawString(s,mono,muted,left+(i+.5f)*unit-4,bottom+2);}
                float cell=(Width-2*infoLeft)/2;
                DrawKnob(g,"VOL-L",f.Knobs.Left,Palette.Blue,infoLeft,bottom+22,cell);
                DrawKnob(g,"VOL-R",f.Knobs.Right,Palette.Pink,infoLeft+cell,bottom+22,cell);
                g.DrawString(f.Latest,small,white,infoLeft,Height-20);
            }
        }
        void DrawKnob(Graphics g,string name,KnobState knob,Color color,float x,float y,float cellWidth){
            const float radius=9;
            float cx=x+radius+1,cy=y+17;
            using(var ring=new Pen(knob.Known?color:Palette.Edge,2)){
                g.DrawEllipse(ring,cx-radius,cy-radius,2*radius,2*radius);
                if(knob.Position.HasValue){
                    double angle=knob.Position.Value*Math.PI*2-Math.PI/2;
                    g.DrawLine(ring,cx,cy,cx+(float)Math.Cos(angle)*radius,cy+(float)Math.Sin(angle)*radius);
                }
            }
            string direction=!knob.Known?"无读数":knob.Direction<0?"左转":knob.Direction>0?"右转":"静止";
            string value=knob.Position.HasValue?knob.Position.Value.ToString("0%")+" ":"";
            float tx=x+24;
            using(var ink=new SolidBrush(color))g.DrawString(name,mono,ink,tx,y-2);
            using(var ink=new SolidBrush(knob.Direction==0?Palette.Muted:Palette.Text))
                g.DrawString(value+direction,small,ink,new RectangleF(tx,y+14,cellWidth-24,20));
        }
    }
}
