using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace VoltexScope {
    // Logical lengths for the replay floor, including the portion past the line.
    // The side-track slot is reserved on either side, independently of its visibility.
    internal static class ReplayFloor {
        internal const float Run=400, Tail=85, Width=184, InputWidth=180, Gap=34;
        internal const float LaserWidth=8;
        internal const float FootWidth=Width*(1+(1-TrackProjection.FarWidth)*Tail/Run);
        internal const float ClipWidth=FootWidth+2*LaserWidth;
        internal static float Fit(float availableHeight,float halfSpace,bool withSideSlot){
            float reach=ClipWidth/2+(withSideSlot?Gap+InputWidth:0);
            return Math.Min(availableHeight/(Run+Tail),halfSpace/reach);
        }
    }
    // Rail taper and longitudinal foreshortening are independent. Strongly tapered
    // rails can remain readable without making a chip rush through the last rows.
    internal struct TrackProjection {
        internal const float FarWidth=.14f;
        const float DepthRatio=.78f;
        readonly float top,height,foot,footTravel,depthRatio;
        readonly bool perspective,replay;
        internal TrackProjection(float top,float judge,float bottom,bool perspective,bool replay=false){
            this.top=top;height=judge-top;this.perspective=perspective;
            this.replay=replay && perspective;depthRatio=perspective && !replay?DepthRatio:1;
            foot=(bottom-top)/height;
            footTravel=foot/(depthRatio+(1-depthRatio)*foot);
        }
        internal float FootTravel {get{return footTravel;}}
        // The slam has a short face along the floor. Projecting its four corners
        // makes the front edge wider than the back, just like the lane under it.
        internal float RibbonAspect {get{return perspective && !replay?2.5f:1;}}
        internal float UnitsPerFloorPixel {get{return 8*depthRatio/height;}}
        internal float RibbonWidth(float width){return width*(replay?ReplayFloor.LaserWidth/ReplayFloor.Width:PreviewHighway.LaserWidthRatio);}
        // Replay ribbons are extruded after projecting their centerline. This
        // gives a slam and a vertical segment the same perpendicular thickness.
        internal PointF RibbonCenter(float cx,float width,float x,float travel){
            float offset=(x-.5f)*width;
            if(replay){float row=Row(travel);return new PointF(cx+offset*ScaleAt(row),row);}
            return new PointF(offset,(travel-1)*height/(depthRatio*RibbonAspect));
        }
        internal PointF RibbonPoint(float center,float x,float y){
            if(replay)return new PointF(x,y);
            float row=Row(1+y*RibbonAspect*depthRatio/height);
            return new PointF(center+x*ScaleAt(row),row);
        }
        internal float ScaleAt(float row){return perspective?FarWidth+(1-FarWidth)*(row-top)/height:1;}
        internal float Row(float travel){
            if(depthRatio==1)return top+height*travel;
            float end=DepthRatio+(1-DepthRatio)*foot;
            float depth=travel>footTravel?foot+(travel-footTravel)*end*end/DepthRatio:
                DepthRatio*travel/(1-(1-DepthRatio)*travel);
            return top+height*depth;
        }
    }
    internal static class PreviewHighway {
        internal const float LaserWidthRatio=.065f;
        public static void Draw(Graphics g,Rectangle area,Frame frame,Font font,float offset){
            float cx=area.Width/2f-offset,top=32,judge=area.Height-42;
            float width=Math.Min((area.Width-2*offset)*.94f,(judge-top)*(frame.Perspective?1.045f:.72f));
            Draw(g,frame,font,frame.ScreenTime,cx,width,top,judge,judge,frame.Perspective);
            if(frame.PreviewChain!=null)g.DrawString("CHAIN  "+frame.PreviewChain.At(frame.ScreenTime),font,Brushes.White,8,25);
        }
        internal static void Draw(Graphics g,Frame frame,Font font,double now,float cx,float width,float top,float judge,float bottom,bool perspective=true){
            var camera=new TrackProjection(top,judge,bottom,perspective,frame.Review);
            double origin=frame.Units(now),from=frame.Review?frame.TimeAt(origin+8*(1-camera.FootTravel)):now,until=frame.TimeAt(origin+8);
            Func<double,float> row=t=>camera.Row(frame.ScrollDepth(t,origin));
            Func<float,float,float,PointF> point=(x,y,dy)=>new PointF(cx+(x-.5f)*width*camera.ScaleAt(y),y+dy);
            using(var floor=new LinearGradientBrush(new PointF(0,top),new PointF(0,bottom),Color.FromArgb(16,18,29),Color.FromArgb(32,33,46)))
            using(var grid=new Pen(Color.FromArgb(95,110,120,147)))
            using(var bt=new SolidBrush(Color.FromArgb(250,250,255)))
            using(var btHold=new SolidBrush(Color.FromArgb(157,201,218,242)))
            using(var fx=new SolidBrush(Color.FromArgb(220,255,151,31)))
            using(var fxHold=new SolidBrush(Color.FromArgb(145,255,133,23)))
            using(var blue=new SolidBrush(Color.FromArgb(170,0,180,255)))
            using(var pink=new SolidBrush(Color.FromArgb(170,255,40,164)))
            using(var blueEdge=new Pen(Color.FromArgb(88,222,255),2))
            using(var pinkEdge=new Pen(Color.FromArgb(255,115,203),2))
            using(var highlight=new Pen(Color.FromArgb(215,255,255,255),1.5f)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.FillPolygon(floor,new[]{point(0,top,0),point(1,top,0),point(1,bottom,0),point(0,bottom,0)});
                for(int i=0;i<=4;i++)g.DrawLine(i==0?blueEdge:i==4?pinkEdge:grid,point(i/4f,top,0),point(i/4f,bottom,0));
                if(frame.Tempo!=null){
                    double beat=frame.Tempo.BeatAt(from),endBeat=frame.Tempo.BeatAt(until);
                    double step=Math.Max(1,Math.Ceiling((endBeat-beat)/64));
                    for(double b=Math.Ceiling(beat);b<=endBeat;b+=step){
                        float y=row(frame.Tempo.TimeAt(b));g.DrawLine(grid,point(0,y,0),point(1,y,0));
                    }
                }
                // Hold bodies are the floor layer. Laser ribbons pass above them;
                // FX and BT heads remain readable on top.
                for(int layer=frame.Review?1:0;layer<=1;layer++){
                    bool holds=layer==0;
                    if(!holds)DrawLasers(g,frame,cx,width,from,until,origin,camera,top,bottom);
                    foreach(var n in frame.Objects){
                        if(n.Lane>=6 || n.End<from || n.Time>until || frame.Review && (n.Tick || n.Time<from) || holds && n.End==n.Time)continue;
                        bool wide=n.Lane>=4;
                        float c=wide?(n.Lane-4)*.5f+.25f:(n.Lane+.5f)/4;
                        float half=wide?.224f:.112f,near=row(Math.Max(from,n.Time));
                        if(holds){
                            float far=row(Math.Min(until,n.End));
                            g.FillPolygon(wide?fxHold:btHold,new[]{point(c-half,near,0),point(c+half,near,0),point(c+half,far,0),point(c-half,far,0)});
                            g.DrawLine(highlight,point(c-half,near,0),point(c-half,far,0));
                        }else{
                            float h=Math.Max(.55f,(wide?4:2.8f)*camera.ScaleAt(near));
                            g.FillPolygon(wide?fx:bt,new[]{point(c-half,near,-h),point(c+half,near,-h),point(c+half,near,h),point(c-half,near,h)});
                            g.DrawLine(highlight,point(c-half,near,-h),point(c+half,near,-h));
                        }
                    }
                }
                g.DrawLine(highlight,point(0,judge,0),point(1,judge,0));
                if(frame.Review)return;
                for(int i=0;i<2;i++){
                    var k=i==0?frame.Knobs.Left:frame.Knobs.Right;if(!k.Position.HasValue)continue;
                    var p=point(k.Position.Value,judge,1);
                    var cursor=new[]{p,new PointF(p.X-9,p.Y+13),new PointF(p.X+9,p.Y+13)};
                    g.FillPolygon(i==0?blue:pink,cursor);g.DrawPolygon(i==0?blueEdge:pinkEdge,cursor);
                }
                g.DrawString("谱面演示   "+Chart.Clock(now),font,bt,8,5);
            }
        }

        internal static void DrawLasers(Graphics g,Frame frame,float cx,float width,double from,double until,
                                        double origin,TrackProjection camera,float top,float bottom){
            if(frame.Lasers.Length==0)return;
            // A slam face may still cross the edge after its center has passed it.
            float ribbonWidth=camera.RibbonWidth(width);
            double padding=ribbonWidth*2*camera.RibbonAspect*camera.UnitsPerFloorPixel;
            from=frame.TimeAt(frame.Units(from)-padding);until=frame.TimeAt(frame.Units(until)+padding);
            Func<float,double,PointF> floor=(x,t)=>camera.RibbonCenter(cx,width,x,frame.ScrollDepth(t,origin));
            var state=g.Save();
            try{
                var clip=g.VisibleClipBounds;
                g.SetClip(new RectangleF(clip.Left,top,clip.Width,bottom-top),CombineMode.Intersect);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                for(int lane=6;lane<=7;lane++){
                    var points=new List<PointF>();
                    Note last=null;
                    foreach(var n in frame.Lasers){
                        if(n.Lane!=lane || n.End<from || n.Time>until)continue;
                        double a=Math.Max(from,n.Time),b=Math.Min(until,n.End);
                        if(a==b && n.End>n.Time)continue;
                        var start=floor(PositionAt(frame.Tempo,n,a,n.X),a);
                        var end=floor(PositionAt(frame.Tempo,n,b,n.EndX),b);
                        if(start==end)continue;
                        if(last!=null && (last.End!=n.Time || last.EndX!=n.X)){
                            PaintRibbon(g,points,last,cx,width,camera);
                            points.Clear();
                        }
                        if(points.Count==0){
                            // Square lips show entry and exit even on an isolated slam.
                            if(n.End==n.Time)points.Add(new PointF(start.X,start.Y+ribbonWidth));
                            points.Add(start);
                        }
                        if(frame.Tempo!=null && (frame.Scroll!=null || frame.FixedLane>0) && n.X!=n.EndX && a<b){
                            IEnumerable<double> changes=frame.Tempo.ChangesBetween(a,b);
                            if(frame.Scroll!=null)changes=changes.Union(frame.Scroll.ChangesBetween(a,b)).OrderBy(t=>t);
                            foreach(double t in changes){
                                var p=floor(PositionAt(frame.Tempo,n,t,n.X),t);
                                if(p!=points[points.Count-1] && p!=end)points.Add(p);
                            }
                        }
                        points.Add(end);
                        last=n;
                    }
                    if(points.Count>0)PaintRibbon(g,points,last,cx,width,camera);
                }
            }finally{g.Restore(state);}
        }
        static float PositionAt(TempoMap tempo,Note n,double time,float instant){
            if(n.End==n.Time)return instant;
            if(time==n.Time)return n.X;
            if(time==n.End)return n.EndX;
            double fraction=tempo==null?(time-n.Time)/(n.End-n.Time):
                (tempo.BeatAt(time)-tempo.BeatAt(n.Time))/(tempo.BeatAt(n.End)-tempo.BeatAt(n.Time));
            return (float)(n.X+(n.EndX-n.X)*fraction);
        }

        static PointF Normal(PointF a,PointF b){
            float dx=b.X-a.X,dy=b.Y-a.Y,length=(float)Math.Sqrt(dx*dx+dy*dy);
            return new PointF(-dy/length,dx/length);
        }
        static void PaintRibbon(Graphics g,List<PointF> points,Note last,float cx,float width,TrackProjection camera){
            float radius=camera.RibbonWidth(width)*.5f;
            if(last.Time==last.End){
                var tail=points[points.Count-1];points.Add(new PointF(tail.X,tail.Y-2*radius));
            }
            var offsets=new PointF[points.Count];
            PointF previous=Normal(points[0],points[1]);
            int first=0;
            for(int i=0;i<points.Count;i++){
                PointF next=i+1<points.Count?Normal(points[i],points[i+1]):previous;
                float dot=previous.X*next.X+previous.Y*next.Y;
                // Square miters keep the horizontal slam connected to both legs.
                // Split a near reversal rather than stretching a corner into a spike.
                if(dot<-.8f && i>0 && i+1<points.Count){
                    offsets[i]=new PointF(previous.X*radius,previous.Y*radius);
                    PaintStrip(g,points,offsets,first,i-first+1,last.Lane,cx,camera);
                    first=i;previous=next;dot=1;
                }
                float factor=radius/(1+dot);
                offsets[i]=new PointF((previous.X+next.X)*factor,(previous.Y+next.Y)*factor);
                previous=next;
            }
            PaintStrip(g,points,offsets,first,points.Count-first,last.Lane,cx,camera);
            for(int end=0;end<2;end++){
                int i=end==0?0:points.Count-1;
                var p=points[i];var v=offsets[i];
                var a=camera.RibbonPoint(cx,p.X-v.X,p.Y-v.Y);
                var b=camera.RibbonPoint(cx,p.X+v.X,p.Y+v.Y);
                float dx=b.X-a.X,dy=b.Y-a.Y;
                float edge=Math.Max(.65f,(float)Math.Sqrt(dx*dx+dy*dy)*.1f);
                using(var cap=new Pen(last.Lane==6?Color.FromArgb(182,173,246,255):Color.FromArgb(182,255,189,230),edge))
                    g.DrawLine(cap,a,b);
            }
        }
        static void PaintStrip(Graphics g,List<PointF> points,PointF[] offsets,int first,int count,int lane,float cx,TrackProjection camera){
            bool left=lane==6;
            var outline=new PointF[count*2];
            Action<float,float,Color> band=(lo,hi,color)=>{
                for(int j=0;j<count;j++){
                    var p=points[first+j];var v=offsets[first+j];
                    outline[j]=camera.RibbonPoint(cx,p.X+lo*v.X,p.Y+lo*v.Y);
                    outline[2*count-1-j]=camera.RibbonPoint(cx,p.X+hi*v.X,p.Y+hi*v.Y);
                }
                using(var brush=new SolidBrush(color))g.FillPolygon(brush,outline,FillMode.Winding);
            };
            Color ink=left?Color.FromArgb(0,177,255):Color.FromArgb(255,10,160);
            Color rim=left?Color.FromArgb(161,246,255):Color.FromArgb(255,179,226);
            band(-1.36f,1.36f,Color.FromArgb(20,ink));
            band(-1.16f,1.16f,Color.FromArgb(54,ink));
            band(-1,1,Color.FromArgb(157,ink));
            band(-1,-.48f,Color.FromArgb(29,rim));
            band(.56f,1,Color.FromArgb(32,rim));
            band(-1,-.83f,Color.FromArgb(209,rim));
            band(.81f,1,Color.FromArgb(166,rim));
        }
    }
}
