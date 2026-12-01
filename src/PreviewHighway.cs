using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace VoltexScope {
    internal static class PreviewHighway {
        // Draw the chart projection independently from the time-linear review tracks.
        public static void Draw(Graphics g,Rectangle area,Frame frame,Font font){
            double now=frame.ScreenTime,origin=frame.Units(now);
            float cx=area.Width/2f,top=32,judge=area.Height-42;
            float width=Math.Min(area.Width*.9f,(judge-top)*.97f);
            Func<double,float> depth=t=>{
                double z=Math.Max(0,Math.Min(1,(frame.Units(t)-origin)/8));
                return (float)((1-z)/(1+1.5*z));
            };
            Func<float,float,float,PointF> point=(x,d,dy)=>new PointF(cx+(x-.5f)*width*(.28f+.72f*d),top+(judge-top)*d+dy);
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
                g.FillPolygon(floor,new[]{point(0,0,0),point(1,0,0),point(1,1,0),point(0,1,0)});
                for(int i=0;i<=4;i++)g.DrawLine(i==0?blueEdge:i==4?pinkEdge:grid,point(i/4f,0,0),point(i/4f,1,0));
                if(frame.Tempo!=null){
                    double beat=frame.Tempo.BeatAt(now),endBeat=frame.Tempo.BeatAt(now+frame.Ahead);
                    double step=Math.Max(1,Math.Ceiling((endBeat-beat)/64));
                    for(double b=Math.Ceiling(beat);b<=endBeat;b+=step){
                        float d=depth(frame.Tempo.TimeAt(b));g.DrawLine(grid,point(0,d,0),point(1,d,0));
                    }
                }
                foreach(var n in frame.Lasers){
                    bool slam=n.End-n.Time<=.055 && Math.Abs(n.EndX-n.X)>.015f;
                    if(n.End+(slam?.09:0)<now || n.Time>now+frame.Ahead)continue;
                    bool left=n.Lane==6;var ink=left?blue:pink;var edge=left?blueEdge:pinkEdge;
                    double a=Math.Max(now,n.Time),b=Math.Min(now+frame.Ahead,n.End),length=n.End-n.Time;
                    float u=length==0?n.X:(float)(n.X+(n.EndX-n.X)*(a-n.Time)/length);
                    float v=length==0?n.EndX:(float)(n.X+(n.EndX-n.X)*(b-n.Time)/length);
                    float da=depth(a),db=depth(b);
                    if(slam){
                        var from=point(n.X,da,0);var to=point(n.EndX,db,0);
                        float h=2+5*da;
                        g.FillPolygon(ink,new[]{new PointF(from.X,from.Y-h),new PointF(to.X,to.Y-h),new PointF(to.X,to.Y+h),new PointF(from.X,from.Y+h)});
                        g.DrawLine(edge,from,to);
                        float dir=Math.Sign(n.EndX-n.X);
                        for(float x=from.X+dir*h;dir*(to.X-x)>h;x+=dir*(2*h+5)){
                            float y=from.Y+(to.Y-from.Y)*(x-from.X)/(to.X-from.X);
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
                    if(n.Lane>=6 || n.End<now || n.Time>now+frame.Ahead)continue;
                    bool wide=n.Lane>=4;
                    float c=wide?(n.Lane-4)*.5f+.25f:(n.Lane+.5f)/4;
                    float half=wide?.224f:.112f,near=depth(Math.Max(now,n.Time)),far=depth(n.End);
                    if(n.End>n.Time){
                        g.FillPolygon(wide?fxHold:btHold,new[]{point(c-half,near,0),point(c+half,near,0),point(c+half,far,0),point(c-half,far,0)});
                        g.DrawLine(highlight,point(c-half,near,0),point(c-half,far,0));
                    }
                    float h=(wide?4:2.8f)*(.4f+.6f*near);
                    g.FillPolygon(wide?fx:bt,new[]{point(c-half,near,-h),point(c+half,near,-h),point(c+half,near,h),point(c-half,near,h)});
                    g.DrawLine(highlight,point(c-half,near,-h),point(c+half,near,-h));
                }
                g.DrawLine(highlight,point(0,1,0),point(1,1,0));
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
