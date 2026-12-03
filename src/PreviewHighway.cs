using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace VoltexScope {
    // Rail taper and longitudinal foreshortening are independent. Strongly tapered
    // rails can remain readable without making a chip rush through the last rows.
    internal struct TrackProjection {
        internal const float FarWidth=.14f;
        const float DepthRatio=.78f;
        readonly float top,height,foot,footTravel,depthRatio;
        readonly bool perspective;
        internal TrackProjection(float top,float judge,float bottom,bool perspective){
            this.top=top;height=judge-top;this.perspective=perspective;
            depthRatio=perspective?DepthRatio:1;
            foot=(bottom-top)/height;
            footTravel=foot/(depthRatio+(1-depthRatio)*foot);
        }
        internal float FootTravel {get{return footTravel;}}
        // The slam has a short face along the floor. Projecting its four corners
        // makes the front edge wider than the back, just like the lane under it.
        internal float RibbonAspect {get{return perspective?2.5f:1;}}
        internal float UnitsPerFloorPixel {get{return 8*depthRatio/height;}}
        internal float RibbonWidth(float width){return width*PreviewHighway.LaserWidthRatio;}
        internal PointF RibbonCenter(float cx,float width,float x,float travel){
            float offset=(x-.5f)*width;
            return new PointF(offset,(travel-1)*height/(depthRatio*RibbonAspect));
        }
        internal PointF RibbonPoint(float center,float x,float y){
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
        internal static float PositionAt(TempoMap tempo,Note n,double time,float instant){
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
