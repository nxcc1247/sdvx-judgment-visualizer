using System;
using System.Drawing;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class ReviewTimeline : Control {
        Chart take;
        double start,end,position;
        Bitmap plot;
        readonly Action<double> jump;
        const int PlotTop=23, MarginX=8;
        public ReviewTimeline(Action<double> jump){
            this.jump=jump;DoubleBuffered=true;ResizeRedraw=true;Dock=DockStyle.Fill;Margin=Padding.Empty;
            Cursor=Cursors.Hand;BackColor=Palette.Panel;AccessibleName="全曲偏差总览";AccessibleRole=AccessibleRole.Graphic;
        }
        void ClearPlot(){if(plot!=null){plot.Dispose();plot=null;}}
        public void SetTake(Chart next,double first,double last,double time){
            if(next!=take || first!=start || last!=end){take=next;start=first;end=last;ClearPlot();Invalidate();}
            int old=X(position);position=time;int x=X(position);
            if(x!=old){Invalidate(new Rectangle(old-2,PlotTop-1,5,Height));Invalidate(new Rectangle(x-2,PlotTop-1,5,Height));}
        }
        int X(double t){return MarginX+(int)Math.Round(Math.Max(0,Math.Min(1,(t-start)/Math.Max(.001,end-start)))*Math.Max(1,Width-2*MarginX-1));}
        protected override void OnResize(EventArgs e){ClearPlot();base.OnResize(e);}
        protected override void Dispose(bool disposing){if(disposing)ClearPlot();base.Dispose(disposing);}
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Left && take!=null)jump(start+(end-start)*Math.Max(0,Math.Min(1,(e.X-MarginX)/(double)Math.Max(1,Width-2*MarginX-1))));
        }
        protected override void OnPaint(PaintEventArgs e){
            if(take==null || Width<=2*MarginX || Height<=PlotTop+4)return;
            if(plot==null){
                plot=new Bitmap(Width,Height);
                using(var g=Graphics.FromImage(plot))using(var grid=new Pen(Palette.Edge))
                using(var early=new SolidBrush(Palette.Blue))using(var late=new SolidBrush(Palette.Amber))
                using(var exact=new SolidBrush(Palette.Text))using(var error=new SolidBrush(Palette.Pink)){
                    g.Clear(BackColor);
                    TextRenderer.DrawText(g,"全曲偏差    上方早 · 下方晚 · 粉色异常    |    点击定位",Font,
                        new Rectangle(MarginX,1,Width-2*MarginX,PlotTop-1),Palette.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
                    float center=(Height+PlotTop-6)/2f,scale=(center-PlotTop)/80f;
                    g.DrawLine(grid,MarginX,center,Width-MarginX,center);
                    foreach(var n in take.Notes){
                        if(n.Lane>=6 || n.Feedback(false)=="")continue;
                        int x=X(n.Hit??n.Time);
                        if(n.Chip && n.Offset.HasValue){
                            double ms=n.Offset.Value;float y=center+(float)Math.Max(-80,Math.Min(80,ms))*scale;
                            g.FillRectangle(ms<-.5?early:ms>.5?late:exact,x-1,y-1,3,3);
                        }else if(n.Hit.HasValue && (n.Grade.Contains("ERROR") || n.Grade.Contains("MISS")))g.FillRectangle(error,x-1,Height-5,3,4);
                    }
                    foreach(var m in take.LaserMisses(start,end,take.KnobRecordingEnd))g.FillRectangle(error,X(m.Time)-1,Height-5,3,4);
                    foreach(var a in take.Actions)if(a.Problem)g.FillRectangle(error,X(a.Time)-1,Height-5,3,4);
                }
            }
            e.Graphics.DrawImageUnscaled(plot,0,0);
            using(var pen=new Pen(Palette.Mint,2))e.Graphics.DrawLine(pen,X(position),PlotTop-1,X(position),Height-1);
        }
    }
}
