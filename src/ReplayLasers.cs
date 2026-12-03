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
        internal double Target;
        internal bool? Hit;
    }
    internal sealed class ReplayLasers {
        const double Epsilon=.000001;
        readonly Note[] parts;
        readonly double[] maxEnd;

        internal ReplayLasers(Chart chart,List<LaserCheck> checks){
            var output=new List<Note>();
            var bySegment=checks.ToLookup(c=>c.Segment);
            foreach(var group in chart.Notes.Where(n=>n.Segment).GroupBy(n=>n.Lane)){
                var lane=group.ToArray();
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
                    if(from<=to)AddRun(output,lane,first,end,ticks,from,to,chart.Tempo);
                    first=end;
                }
            }
            parts=output.OrderBy(p=>p.Time).ToArray();
            maxEnd=new double[parts.Length];
            for(int i=0;i<parts.Length;i++)maxEnd[i]=Math.Max(i==0?double.MinValue:maxEnd[i-1],parts[i].End);
        }
        // A judgement covers the path up to the next judgement in this continuous laser.
        // Missing and unknown judgements both break the visible ribbon.
        static void AddRun(List<Note> output,Note[] lane,int first,int end,LaserCheck[] ticks,double from,double to,TempoMap tempo){
            int segment=first;
            for(int i=0;i<ticks.Length;){
                int next=i+1;
                while(next<ticks.Length && ticks[next].Hit==ticks[i].Hit)next++;
                double a=i==0?from:Math.Max(from,Math.Min(to,ticks[i].Target));
                double b=next==ticks.Length?to:Math.Max(from,Math.Min(to,ticks[next].Target));
                bool last=next==ticks.Length;
                if(ticks[i].Hit==true){
                    while(segment<end && lane[segment].End<a-Epsilon)segment++;
                    for(int k=segment;k<end && lane[k].Time<=b+Epsilon;k++){
                        var n=lane[k];
                        double start=Math.Max(n.Time,a),finish=Math.Min(n.End,b);
                        bool slam=n.Time==n.End && n.Time>=a-Epsilon && (last?n.Time<=b+Epsilon:n.Time<b-Epsilon);
                        if(finish<=start && !slam)continue;
                        if(slam || start==n.Time && finish==n.End)output.Add(n);
                        else output.Add(new Note{Lane=n.Lane,Segment=true,Wide=n.Wide,Time=start,End=finish,
                            X=PreviewHighway.PositionAt(tempo,n,start,n.X),EndX=PreviewHighway.PositionAt(tempo,n,finish,n.EndX)});
                    }
                }
                i=next;
            }
        }
        internal IEnumerable<Note> Between(double from,double to){
            int lo=0,hi=maxEnd.Length;
            while(lo<hi){int m=(lo+hi)/2;if(maxEnd[m]<from)lo=m+1;else hi=m;}
            for(int i=lo;i<parts.Length && parts[i].Time<=to;i++)if(parts[i].End>=from)yield return parts[i];
        }
    }
}
