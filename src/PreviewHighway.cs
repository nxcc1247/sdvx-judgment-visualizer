using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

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
    // The game adds each texture's alpha-weighted RGB to the track. GDI+ only
    // offers source-over, so rasterize the narrow strips over the painted grid.
    internal sealed class LaserLightSurface : IDisposable {
        readonly int[][] profiles;
        Bitmap image;
        Graphics background;
        GCHandle pin;
        int[] pixels;
        Rectangle bounds;

        internal LaserLightSurface(int[][] profiles){this.profiles=profiles;}
        internal Graphics Begin(RectangleF clip){
            var area=Rectangle.FromLTRB((int)Math.Floor(clip.Left),(int)Math.Floor(clip.Top),
                (int)Math.Ceiling(clip.Right),(int)Math.Ceiling(clip.Bottom));
            if(image==null || bounds.Size!=area.Size){
                Dispose();
                pixels=new int[area.Width*area.Height];
                pin=GCHandle.Alloc(pixels,GCHandleType.Pinned);
                image=new Bitmap(area.Width,area.Height,area.Width*4,PixelFormat.Format32bppPArgb,pin.AddrOfPinnedObject());
                background=Graphics.FromImage(image);
            }
            bounds=area;background.ResetTransform();background.ResetClip();background.Clear(Palette.Bg);
            background.TranslateTransform(-area.X,-area.Y);
            return background;
        }
        internal void Flush(){background.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);}
        internal void Present(Graphics target){
            Flush();
            target.DrawImage(image,bounds,new Rectangle(Point.Empty,bounds.Size),GraphicsUnit.Pixel);
        }
        internal static int Emission(Color c){
            return ((c.R*c.A+127)/255<<16) | ((c.G*c.A+127)/255<<8) | (c.B*c.A+127)/255;
        }
        static int Add(int dst,int light){
            return unchecked((int)0xff000000) | Math.Min(255,((dst>>16)&255)+(light>>16))<<16 |
                Math.Min(255,((dst>>8)&255)+((light>>8)&255))<<8 | Math.Min(255,(dst&255)+(light&255));
        }
        internal void Ribbon(PointF a,PointF b,PointF c,PointF d,int lane,bool slam){
            // a-b and d-c are the two cross sections. A slam samples the
            // texture from top to bottom even when its direction reverses.
            var profile=profiles[(lane-6)*2+(slam?1:0)];
            bool invert=slam && a.Y>b.Y;
            Raster(a,b,c,d,profile,invert,0);
        }
        internal void Cursor(float x,float y,Color color){
            var tip=new PointF(x,y-8);
            Raster(tip,tip,new PointF(x+5,y+1),new PointF(x-5,y+1),null,false,Emission(color));
        }
        // Intersect each pixel-centre scanline with the quad and interpolate
        // the texture coordinate between its two edges. Half-open spans give
        // adjoining pieces one owner for every pixel, including at slam joints.
        void Raster(PointF a,PointF b,PointF c,PointF d,int[] profile,bool invert,int solid){
            int first=Math.Max(bounds.Top,(int)Math.Ceiling(Math.Min(Math.Min(a.Y,b.Y),Math.Min(c.Y,d.Y))-.5f));
            int end=Math.Min(bounds.Bottom,(int)Math.Ceiling(Math.Max(Math.Max(a.Y,b.Y),Math.Max(c.Y,d.Y))-.5f));
            for(int y=first;y<end;y++){
                float left=float.PositiveInfinity,right=float.NegativeInfinity,u0=0,u1=0,row=y+.5f;
                Edge(a,b,0,1,row,ref left,ref right,ref u0,ref u1);
                Edge(b,c,1,1,row,ref left,ref right,ref u0,ref u1);
                Edge(c,d,1,0,row,ref left,ref right,ref u0,ref u1);
                Edge(d,a,0,0,row,ref left,ref right,ref u0,ref u1);
                if(right<=left)continue;
                int start=Math.Max(bounds.Left,(int)Math.Ceiling(left-.5f));
                int stop=Math.Min(bounds.Right,(int)Math.Ceiling(right-.5f));
                float step=(u1-u0)/(right-left),u=u0+(start+.5f-left)*step;
                if(invert){u=1-u;step=-step;}
                int i=(y-bounds.Y)*bounds.Width+start-bounds.X;
                for(int x=start;x<stop;x++,i++,u+=step){
                    int light=profile==null?solid:profile[Math.Max(0,Math.Min(profile.Length-1,(int)(u*(profile.Length-1)+.5f)))];
                    pixels[i]=Add(pixels[i],light);
                }
            }
        }
        static void Edge(PointF p,PointF q,float a,float b,float y,ref float left,ref float right,ref float u0,ref float u1){
            if(y<Math.Min(p.Y,q.Y) || y>=Math.Max(p.Y,q.Y))return;
            float t=(y-p.Y)/(q.Y-p.Y),x=p.X+(q.X-p.X)*t,u=a+(b-a)*t;
            if(x<left){left=x;u0=u;}
            if(x>right){right=x;u1=u;}
        }
        public void Dispose(){
            if(background!=null){background.Dispose();background=null;}
            if(image!=null){image.Dispose();image=null;}
            if(pin.IsAllocated)pin.Free();
            pixels=null;
        }
    }

    internal static class PreviewHighway {
        // Straight views place lasers as the game view does (GameLaser.LaneX): the ribbon is GameLaser.Width lane widths
        // wide and a knob at 0 or 1 fills the laser lane beside the BT lanes; wide lasers cover twice the range. The
        // ribbon width is given as a share of the laser range that DrawLasers receives.
        internal const float LaserReach=GameLaser.Width/2,LaserBand=GameLaser.Width,LaserWidthRatio=LaserBand/(4+2*LaserReach);
        internal static float LaserRange(float lanes){return lanes*(4+2*LaserReach)/4;}
        internal static void DrawLasers(LaserLightSurface light,Frame frame,Note[] segments,float cx,float width,double origin,TrackProjection camera){
            if(segments.Length==0)return;
            // A slam face may still cross the edge after its center has passed it.
            float ribbonWidth=camera.RibbonWidth(width);
            double padding=ribbonWidth*2*camera.RibbonAspect*camera.UnitsPerFloorPixel;
            double from=frame.TimeAt(origin+Frame.LaneUnits*(1-camera.FootTravel)-padding);
            double until=frame.TimeAt(origin+Frame.LaneUnits+padding);
            Func<Note,float,double,PointF> floor=(n,x,t)=>camera.RibbonCenter(cx,n.Wide?2*width:width,x,frame.ScrollDepth(t,origin));
            for(int lane=6;lane<=7;lane++){
                var points=new List<PointF>();
                Note last=null;
                foreach(var n in segments){
                    if(n.Lane!=lane || n.End<from || n.Time>until)continue;
                    double a=Math.Max(from,n.Time),b=Math.Min(until,n.End);
                    if(a==b && n.End>n.Time)continue;
                    var start=floor(n,PositionAt(frame.Tempo,n,a,n.X),a);
                    var end=floor(n,PositionAt(frame.Tempo,n,b,n.EndX),b);
                    if(start==end)continue;
                    if(last!=null && (last.End!=n.Time || last.EndX!=n.X)){
                        PaintRibbon(light,points,last,cx,width,camera);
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
                            var p=floor(n,PositionAt(frame.Tempo,n,t,n.X),t);
                            if(p!=points[points.Count-1] && p!=end)points.Add(p);
                        }
                    }
                    points.Add(end);
                    last=n;
                }
                if(points.Count>0)PaintRibbon(light,points,last,cx,width,camera);
            }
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
        static void PaintRibbon(LaserLightSurface light,List<PointF> points,Note last,float cx,float width,TrackProjection camera){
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
                    PaintStrip(light,points,offsets,first,i-first+1,last.Lane,cx,camera);
                    first=i;previous=next;dot=1;
                }
                float factor=radius/(1+dot);
                offsets[i]=new PointF((previous.X+next.X)*factor,(previous.Y+next.Y)*factor);
                previous=next;
            }
            CutLevel(points,offsets,0,1,radius);CutLevel(points,offsets,points.Count-1,points.Count-2,radius);
            PaintStrip(light,points,offsets,first,points.Count-first,last.Lane,cx,camera);
        }
        // Cut the ribbon across the lane where it starts or ends on a sloped leg, as a chart editor does, instead of square
        // to the leg. A nearly level leg is a slam and keeps its square end.
        static void CutLevel(List<PointF> points,PointF[] offsets,int end,int next,float radius){
            if(next<0 || next>=points.Count)return;
            float dx=points[next].X-points[end].X,dy=points[next].Y-points[end].Y,length=(float)Math.Sqrt(dx*dx+dy*dy);
            if(length==0 || Math.Abs(dy)<.35f*length)return;
            float across=radius*length/Math.Abs(dy);
            offsets[end]=new PointF(Math.Sign(offsets[end].X)*across,0);
        }
        static void PaintStrip(LaserLightSurface light,List<PointF> points,PointF[] offsets,int first,int count,int lane,float cx,TrackProjection camera){
            var p=points[first];var off=offsets[first];
            var a=camera.RibbonPoint(cx,p.X-off.X,p.Y-off.Y);
            var b=camera.RibbonPoint(cx,p.X+off.X,p.Y+off.Y);
            for(int i=first+1;i<first+count;i++){
                bool slam=p.Y==points[i].Y;
                p=points[i];off=offsets[i];
                var c=camera.RibbonPoint(cx,p.X+off.X,p.Y+off.Y);
                var d=camera.RibbonPoint(cx,p.X-off.X,p.Y-off.Y);
                light.Ribbon(a,b,c,d,lane,slam);a=d;b=c;
            }
        }
    }
}
