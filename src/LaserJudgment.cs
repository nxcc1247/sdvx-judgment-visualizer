using System;
using System.Collections.Generic;
using System.Linq;

namespace VoltexScope {
    internal struct LaserMiss {
        public int Lane;
        public double Time;
        public float X;
        public bool Wide;
    }

    internal sealed class LaserJudgment {
        // Local estimates use relative encoder direction. A short turn gets one check,
        // and a sustained turn gets evenly spaced checks across all its VOX segments.
        const double Spacing=.22, Grace=.085;
        struct Grid { public double First,Step,Start,End; }
        readonly Chart chart;
        readonly Dictionary<Note,Grid> grids=new Dictionary<Note,Grid>();
        public LaserJudgment(Chart chart){
            this.chart=chart;
            for(int lane=6;lane<=7;lane++){
                if(chart.Notes.Any(n=>n.Lane==lane && n.Tick && n.Hit.HasValue))continue;
                var segments=chart.Notes.Where(n=>n.Lane==lane && n.Segment).ToArray();
                for(int i=0;i<segments.Length;){
                    var first=segments[i];int direction=Math.Sign(first.EndX-first.X);
                    int next=i+1;
                    if(direction==0){i=next;continue;}
                    while(first.End>first.Time && next<segments.Length){
                        var last=segments[next-1];var n=segments[next];
                        if(n.Time!=last.End || n.X!=last.EndX || n.End==n.Time || Math.Sign(n.EndX-n.X)!=direction)break;
                        next++;
                    }
                    double length=segments[next-1].End-first.Time;
                    double step=length/Math.Max(1,Math.Ceiling(length/Spacing));
                    var grid=new Grid{Start=first.Time,End=segments[next-1].End,First=first.Time+step/2,Step=step};
                    while(i<next)grids.Add(segments[i++],grid);
                }
            }
        }
        internal bool? Follows(Note n,double time,double through){
            int direction=Math.Sign(n.EndX-n.X);
            if(time>through)return null;
            if(direction==0){
                var state=chart.KnobsAt(time);
                return (n.Lane==6?state.Left:state.Right).Known?(bool?)true:null;
            }
            double from=time-Grace,to=time+Grace;
            if(n.End-n.Time>2*Grace){from=Math.Max(from,n.Time);to=Math.Min(to,n.End);}
            var follows=TurnInWindow(n.Lane,direction,from,Math.Min(to,through));
            return follows==false && to>through?null:follows;
        }
        bool? TurnInWindow(int lane,int direction,double from,double to){
            int i=chart.KnobsThrough(from);
            bool unknown=i==0;
            // An unknown or disconnected axis cannot establish a miss.
            for(int index=Math.Max(0,i-1);index<chart.KnobTrace.Count;index++){
                var sample=chart.KnobTrace[index];if(sample.Time>to)break;
                var k=lane==6?sample.State.Left:sample.State.Right;
                if(!k.Known)unknown=true;
                else if(k.Direction==direction)return true;
            }
            return unknown?(bool?)null:false;
        }
        public IEnumerable<LaserMiss> Misses(double start,double end,double through){
            foreach(var n in chart.Visible(start,end)){
                if(n.Lane<6)continue;
                if(n.Tick && n.Hit.HasValue && n.Feedback(false)=="MISS"){
                    yield return new LaserMiss{Lane=n.Lane,Time=n.Time,X=n.Lane==6?.08f:.92f};
                    continue;
                }
                Grid g;
                if(chart.KnobTrace.Count==0 || !grids.TryGetValue(n,out g))continue;
                double limit=Math.Min(end,Math.Min(n.End,through));
                int first=g.Step==0?0:(int)Math.Max(0,Math.Ceiling((Math.Max(start,n.Time)-g.First)/g.Step));
                for(int k=first;;k++){
                    double t=g.First+k*g.Step;
                    if(t>limit || g.Step>0 && t>=n.End)break;
                    double from=t-Grace,to=t+Grace;
                    if(g.End-g.Start>2*Grace){from=Math.Max(from,g.Start);to=Math.Min(to,g.End);}
                    if(to<=through && TurnInWindow(n.Lane,Math.Sign(n.EndX-n.X),from,to)==false){
                        double part=n.End==n.Time?.5:(t-n.Time)/(n.End-n.Time);
                        yield return new LaserMiss{Lane=n.Lane,Time=t,Wide=n.Wide,X=(float)(n.X+part*(n.EndX-n.X))};
                    }
                    if(g.Step==0)break;
                }
            }
        }
    }
}
