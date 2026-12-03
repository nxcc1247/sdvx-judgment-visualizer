using System;
using System.Collections.Generic;
using System.Linq;

namespace VoltexScope {
    internal static class GameLaser {
        // Slams as measured in direct captures (lane speed 7.00, BPM 222): the band starts at the slam and runs SlamDepth
        // along the lane with the laser's own cross profile across it; its bright edges were seen 0.017-0.018 and
        // 0.069-0.074 past the slam (two slams in three frames, 0.11-0.33 from the judgement line), measured where the
        // game view draws lasers (see GameScene.LaserReach). A laser that ends on a slam keeps a tail at the slam's end
        // position until SlamTail. Both are lengths of the lane (0 at the judgement line, 1 at the far end).
        internal const float Width=.69f,SlamDepth=.09f,SlamTail=.19f;
        internal static float LaneX(float x,bool wide){return (x-.5f)*(4+Width)*(wide?2:1);}
        // While a laser is being followed the game lights all of it: brighter fill and yellow edges.
        internal static string Texture(int lane,bool slam,bool lit=false){
            return "ver06/game_notes:notes_AD_"+(lane==6?"00":"01")+(slam?"_w_":"_h_")+(lit?"on":"lp");
        }
    }

    internal sealed class LaserCheck {
        internal Note Segment;
        internal int Lane;
        internal double Target;
        internal bool? Hit;
    }
    internal struct ReplayLaserPart {
        internal int Lane;
        internal double Start,End,LabelTime;
        internal Note Segment;
        internal bool Error;
    }
    internal sealed class ReplayLasers {
        const double Epsilon=.000001;
        readonly ReplayLaserPart[] parts;
        readonly double[] maxEnd;
        internal readonly bool Wide;

        internal ReplayLasers(Chart chart,List<LaserCheck> checks){
            var output=new List<ReplayLaserPart>();
            var bySegment=checks.ToLookup(c=>c.Segment);
            // A verdict-only import can identify the side and time, even without a VOX path.
            foreach(var c in bySegment[null].Where(c=>c.Hit==false))
                output.Add(new ReplayLaserPart{Lane=c.Lane,Start=c.Target,End=c.Target,LabelTime=c.Target,Error=true});
            foreach(var group in chart.Notes.Where(n=>n.Segment).GroupBy(n=>n.Lane)){
                var lane=group.ToArray();
                Wide|=lane.Any(n=>n.Wide);
                for(int first=0;first<lane.Length;){
                    int end=first+1;
                    while(end<lane.Length && lane[end].Time==lane[end-1].End && lane[end].X==lane[end-1].EndX)end++;
                    var run=new List<LaserCheck>();
                    for(int i=first;i<end;i++)run.AddRange(bySegment[lane[i]]);
                    var ticks=run.OrderBy(c=>c.Target).ToArray();
                    double from=lane[first].Time,to=lane[end-1].End;
                    if(chart.Estimated && chart.KnobTrace.Count>0){
                        from=Math.Max(from,chart.KnobTrace[0].Time);to=Math.Min(to,chart.KnobRecordingEnd);
                    }
                    if(from<=to)AddRun(output,lane,first,end,ticks,from,to);
                    first=end;
                }
            }
            parts=output.OrderBy(p=>p.Start).ToArray();
            maxEnd=new double[parts.Length];
            for(int i=0;i<parts.Length;i++)maxEnd[i]=Math.Max(i==0?double.MinValue:maxEnd[i-1],parts[i].End);
        }
        // A judgement covers the path up to the next judgement in this continuous laser.
        // Keep unknown ticks as boundaries so incomplete recordings never acquire a hit or ERR.
        static void AddRun(List<ReplayLaserPart> output,Note[] lane,int first,int end,LaserCheck[] ticks,double from,double to){
            int segment=first;
            for(int i=0;i<ticks.Length;){
                int next=i+1;
                while(next<ticks.Length && ticks[next].Hit==ticks[i].Hit)next++;
                double a=i==0?from:Math.Max(from,Math.Min(to,ticks[i].Target));
                double b=next==ticks.Length?to:Math.Max(from,Math.Min(to,ticks[next].Target));
                bool last=next==ticks.Length;
                if(ticks[i].Hit==false){
                    output.Add(new ReplayLaserPart{Lane=ticks[i].Lane,Segment=ticks[i].Segment,Start=a,End=b,
                        LabelTime=Math.Max(a,Math.Min(b,ticks[i].Target)),Error=true});
                }else if(ticks[i].Hit==true){
                    while(segment<end && lane[segment].End<a-Epsilon)segment++;
                    for(int k=segment;k<end && lane[k].Time<=b+Epsilon;k++){
                        var n=lane[k];
                        double start=Math.Max(n.Time,a),finish=Math.Min(n.End,b);
                        bool slam=n.Time==n.End && n.Time>=a-Epsilon && (last?n.Time<=b+Epsilon:n.Time<b-Epsilon);
                        if(finish>start || slam)output.Add(new ReplayLaserPart{Lane=n.Lane,Segment=n,
                            Start=slam?n.Time:start,End=slam?n.End:finish});
                    }
                }
                i=next;
            }
        }
        internal IEnumerable<ReplayLaserPart> Between(double from,double to){
            int lo=0,hi=maxEnd.Length;
            while(lo<hi){int m=(lo+hi)/2;if(maxEnd[m]<from)lo=m+1;else hi=m;}
            for(int i=lo;i<parts.Length && parts[i].Start<=to;i++)if(parts[i].End>=from)yield return parts[i];
        }
    }
}
