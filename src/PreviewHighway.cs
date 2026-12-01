using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace VoltexScope {
    internal static class PreviewHighway {
        internal static float Depth(double units){
            double z=units/8;
            return (float)(z<0?1-z:(1-z)/(1+1.5*z));
        }
        internal static float X(float center,float width,float x,float d){
            return center+(x-.5f)*width*(.28f+.72f*Math.Min(1,Math.Max(0,d)));
        }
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
            using(var floor=new LinearGradientBrush(new PointF(0,top),new PointF(0,judge),Color.FromArgb(16,18,29),Color.FromArgb(32,33,46)))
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
                g.FillPolygon(floor,new[]{point(0,0,0),point(1,0,0),point(1,1,0),point(1,foot,0),point(0,foot,0),point(0,1,0)});
                for(int i=0;i<=4;i++)g.DrawLines(i==0?blueEdge:i==4?pinkEdge:grid,new[]{point(i/4f,0,0),point(i/4f,1,0),point(i/4f,foot,0)});
                if(frame.Tempo!=null){
                    double beat=frame.Tempo.BeatAt(from),endBeat=frame.Tempo.BeatAt(until);
                    double step=Math.Max(1,Math.Ceiling((endBeat-beat)/64));
                    for(double b=Math.Ceiling(beat);b<=endBeat;b+=step){
                        float d=depth(frame.Tempo.TimeAt(b));g.DrawLine(grid,point(0,d,0),point(1,d,0));
                    }
                }
                foreach(var n in frame.Lasers){
                    bool slam=n.End-n.Time<=.055 && Math.Abs(n.EndX-n.X)>.015f;
                    if(n.End+(slam?.09:0)<from || n.Time>until)continue;
                    bool left=n.Lane==6;var ink=left?blue:pink;var edge=left?blueEdge:pinkEdge;
                    double a=Math.Max(from,n.Time),b=Math.Min(until,n.End),length=n.End-n.Time;
                    float u=length==0?n.X:(float)(n.X+(n.EndX-n.X)*(a-n.Time)/length);
                    float v=length==0?n.EndX:(float)(n.X+(n.EndX-n.X)*(b-n.Time)/length);
                    float da=depth(a),db=depth(b);
                    if(slam){
                        var startPoint=point(n.X,da,0);var to=point(n.EndX,db,0);
                        float h=2+5*da;
                        g.FillPolygon(ink,new[]{new PointF(startPoint.X,startPoint.Y-h),new PointF(to.X,to.Y-h),new PointF(to.X,to.Y+h),new PointF(startPoint.X,startPoint.Y+h)});
                        g.DrawLine(edge,startPoint,to);
                        float dir=Math.Sign(n.EndX-n.X);
                        for(float x=startPoint.X+dir*h;dir*(to.X-x)>h;x+=dir*(2*h+5)){
                            float y=startPoint.Y+(to.Y-startPoint.Y)*(x-startPoint.X)/(to.X-startPoint.X);
                            g.DrawLines(highlight,new[]{new PointF(x-dir*h*.6f,y-h*.72f),new PointF(x,y),new PointF(x-dir*h*.6f,y+h*.72f)});
                        }
                    }else{
                        const float half=.043f;
                        var p=new[]{point(u-half,da,0),point(u+half,da,0),point(v+half,db,0),point(v-half,db,0)};
                        g.FillPolygon(ink,p);g.DrawLine(edge,p[0],p[3]);g.DrawLine(edge,p[1],p[2]);
                    }
                }
                // FX first, then BT. A white chip stays visible over an orange hold.
                foreach(var n in frame.Objects){
                    if(n.Lane>=6 || n.End<from || n.Time>until || frame.Review && (n.Tick || n.Time<from))continue;
                    bool wide=n.Lane>=4;
                    float c=wide?(n.Lane-4)*.5f+.25f:(n.Lane+.5f)/4;
                    float half=wide?.224f:.112f,near=depth(Math.Max(from,n.Time)),far=depth(Math.Min(until,n.End));
                    if(!frame.Review && n.End>n.Time){
                        g.FillPolygon(wide?fxHold:btHold,new[]{point(c-half,near,0),point(c+half,near,0),point(c+half,far,0),point(c-half,far,0)});
                        g.DrawLine(highlight,point(c-half,near,0),point(c-half,far,0));
                    }
                    float h=(wide?4:2.8f)*(.4f+.6f*near);
                    g.FillPolygon(wide?fx:bt,new[]{point(c-half,near,-h),point(c+half,near,-h),point(c+half,near,h),point(c-half,near,h)});
                    g.DrawLine(highlight,point(c-half,near,-h),point(c+half,near,-h));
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
    }
}
