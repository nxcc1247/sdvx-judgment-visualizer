using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace VoltexScope {
    internal static class PreviewHighway {
        internal const float LaserWidthRatio=.08f;
        internal static float LaserWidth(float width){return Math.Max(4,width*LaserWidthRatio);}
        internal static float Depth(double units){
            double z=units/8;
            return (float)(z<0?1-z:(1-z)/(1+1.5*z));
        }
        internal static float WidthScale(float depth){return .28f+.72f*depth;}
        internal static float X(float center,float width,float x,float d){return center+(x-.5f)*width*WidthScale(d);}
        public static void Draw(Graphics g,Rectangle area,Frame frame,Font font){
            float cx=area.Width/2f,top=32,judge=area.Height-42;
            float width=Math.Min(area.Width*.9f,(judge-top)*.97f);
            Draw(g,frame,font,frame.ScreenTime,cx,width,top,judge,judge);
        }
        internal static void Draw(Graphics g,Frame frame,Font font,double now,float cx,float width,float top,float judge,float bottom){
            double origin=frame.Units(now),from=frame.Review?now-frame.Behind:now,until=now+frame.Ahead;
            Func<double,float> depth=t=>Depth(frame.Units(t)-origin);
            Func<float,float,float,PointF> point=(x,d,dy)=>new PointF(X(cx,width,x,d),top+(judge-top)*d+dy);
            float foot=(bottom-top)/(judge-top);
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
                g.FillPolygon(floor,new[]{point(0,0,0),point(1,0,0),point(1,foot,0),point(0,foot,0)});
                for(int i=0;i<=4;i++)g.DrawLine(i==0?blueEdge:i==4?pinkEdge:grid,point(i/4f,0,0),point(i/4f,foot,0));
                if(frame.Tempo!=null){
                    double beat=frame.Tempo.BeatAt(from),endBeat=frame.Tempo.BeatAt(until);
                    double step=Math.Max(1,Math.Ceiling((endBeat-beat)/64));
                    for(double b=Math.Ceiling(beat);b<=endBeat;b+=step){
                        float d=depth(frame.Tempo.TimeAt(b));g.DrawLine(grid,point(0,d,0),point(1,d,0));
                    }
                }
                // Hold bodies are the floor layer. Laser ribbons pass above them;
                // FX and BT heads remain readable on top.
                for(int layer=frame.Review?1:0;layer<=1;layer++){
                    bool holds=layer==0;
                    if(!holds)DrawLasers(g,frame,width,from,until,now,(x,t)=>point(x,depth(t),0),top,bottom);
                    foreach(var n in frame.Objects){
                        if(n.Lane>=6 || n.End<from || n.Time>until || frame.Review && (n.Tick || n.Time<from) || holds && n.End==n.Time)continue;
                        bool wide=n.Lane>=4;
                        float c=wide?(n.Lane-4)*.5f+.25f:(n.Lane+.5f)/4;
                        float half=wide?.224f:.112f,near=depth(Math.Max(from,n.Time));
                        if(holds){
                            float far=depth(Math.Min(until,n.End));
                            g.FillPolygon(wide?fxHold:btHold,new[]{point(c-half,near,0),point(c+half,near,0),point(c+half,far,0),point(c-half,far,0)});
                            g.DrawLine(highlight,point(c-half,near,0),point(c-half,far,0));
                        }else{
                            float h=(wide?4:2.8f)*(.4f+.6f*near);
                            g.FillPolygon(wide?fx:bt,new[]{point(c-half,near,-h),point(c+half,near,-h),point(c+half,near,h),point(c-half,near,h)});
                            g.DrawLine(highlight,point(c-half,near,-h),point(c+half,near,-h));
                        }
                    }
                }
                g.DrawLine(highlight,point(0,1,0),point(1,1,0));
                if(frame.Review)return;
                for(int i=0;i<2;i++){
                    var k=i==0?frame.Knobs.Left:frame.Knobs.Right;if(!k.Position.HasValue)continue;
                    var p=point(k.Position.Value,1,1);
                    var cursor=new[]{p,new PointF(p.X-9,p.Y+13),new PointF(p.X+9,p.Y+13)};
                    g.FillPolygon(i==0?blue:pink,cursor);g.DrawPolygon(i==0?blueEdge:pinkEdge,cursor);
                }
                g.DrawString("谱面演示   "+Chart.Clock(now),font,bt,8,5);
            }
        }

        // Project the VOX centerline first. Stroking the joined path in screen space
        // keeps the perpendicular thickness constant, including across a horizontal slam.
        internal static void DrawLasers(Graphics g,Frame frame,float width,double from,double until,double now,
                                        Func<float,double,PointF> project,float top,float bottom){
            if(frame.Lasers.Length==0)return;
            float thickness=LaserWidth(width);
            var state=g.Save();
            try{
                var clip=g.VisibleClipBounds;
                g.SetClip(new RectangleF(clip.Left,top,clip.Width,bottom-top),CombineMode.Intersect);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                for(int lane=6;lane<=7;lane++){
                    using(var path=new GraphicsPath())
                    using(var arrowsLeft=new GraphicsPath())
                    using(var arrowsRight=new GraphicsPath()){
                        Note previous=null;
                        foreach(var n in frame.Lasers){
                            if(n.Lane!=lane || n.End<from || n.Time>until)continue;
                            double a=Math.Max(from,n.Time),b=Math.Min(until,n.End);
                            if(a==b && n.End>n.Time)continue;
                            PointF start=project(PositionAt(n,a,n.X),a),end=project(PositionAt(n,b,n.EndX),b);
                            if(previous==null || previous.End!=n.Time || previous.EndX!=n.X)path.StartFigure();
                            previous=n;
                            if(start==end)continue;
                            if(a<now && now<b){
                                PointF atJudge=project(PositionAt(n,now,n.X),now);
                                path.AddLine(start,atJudge);path.AddLine(atJudge,end);
                            }else path.AddLine(start,end);
                            // Direction marks belong on a readable lateral span. Dense VOX
                            // curve samples stay part of the same body at every scroll speed.
                            if(n.X!=n.EndX && Math.Abs(end.Y-start.Y)<=Math.Abs(end.X-start.X)*.2f)
                                AddChevrons(n.X>n.EndX?arrowsLeft:arrowsRight,start,end,thickness);
                        }
                        if(path.PointCount==0)continue;
                        float core=thickness-2*Math.Max(1,thickness*.07f);
                        using(var edge=new Pen(lane==6?Color.FromArgb(194,105,226,255):Color.FromArgb(194,255,148,214),thickness){LineJoin=LineJoin.Round})
                        using(var body=new Pen(lane==6?Color.FromArgb(181,0,137,226):Color.FromArgb(181,224,20,142),core){LineJoin=LineJoin.Round}){
                            g.DrawPath(edge,path);g.DrawPath(body,path);
                        }
                        DrawChevrons(g,arrowsLeft,Palette.TurnLeft,thickness);
                        DrawChevrons(g,arrowsRight,Palette.TurnRight,thickness);
                    }
                }
            }finally{g.Restore(state);}
        }
        static float PositionAt(Note n,double time,float instant){
            if(n.End==n.Time)return instant;
            if(time==n.Time)return n.X;
            if(time==n.End)return n.EndX;
            return (float)(n.X+(n.EndX-n.X)*(time-n.Time)/(n.End-n.Time));
        }
        static void AddChevrons(GraphicsPath arrows,PointF start,PointF end,float thickness){
            float dx=end.X-start.X,dy=end.Y-start.Y,span=Math.Abs(dx);
            int count=(int)(span/(thickness*1.5f));if(count==0)return;
            float h=thickness*.23f,step=Math.Sign(dx)*h;
            for(int i=0;i<count;i++){
                float f=(i+.5f)/count,x=start.X+f*dx,y=start.Y+f*dy;
                arrows.StartFigure();arrows.AddLine(x-step*.5f,y-h,x+step*.5f,y);
                arrows.AddLine(x+step*.5f,y,x-step*.5f,y+h);
            }
        }
        static void DrawChevrons(Graphics g,GraphicsPath arrows,Color color,float thickness){
            if(arrows.PointCount==0)return;
            using(var outline=new Pen(Palette.Bg,Math.Max(2.5f,thickness*.16f)))
            using(var ink=new Pen(color,Math.Max(1.2f,thickness*.085f))){
                g.DrawPath(outline,arrows);g.DrawPath(ink,arrows);
            }
        }
    }
}
