using System;
using System.Collections.Generic;
using System.Linq;

namespace VoltexScope {
    internal struct ChainTally { public int Score,Chain,MaxChain; }

    // This index belongs to a completed take. A seek and uninterrupted playback
    // return the same tally, independently of frame rate and judgement display options.
    internal sealed class ReplayChain {
        struct Result { public double Time; public int Points; }
        readonly double[] times;
        readonly ChainTally[] totals;

        internal ReplayChain(Chart chart){
            var results=new List<Result>();
            double keysEnd=chart.EndOfTake>0?chart.EndOfTake:chart.Keys.Count>0?chart.Keys[chart.Keys.Count-1].Time:0;
            var laser=chart.LaserJudge;
            var ticks=chart.PreviewChain.Ticks;
            var exported=chart.Notes.Where(n=>n.Tick).GroupBy(n=>n.Lane).ToDictionary(g=>g.Key,g=>g.Select(n=>n.Time).ToArray());
            var measured=new HashSet<Note>();
            foreach(var note in chart.Notes.Where(n=>!n.Tick && !n.Chip)){
                double[] laneTicks;
                if(!exported.TryGetValue(note.Lane,out laneTicks))continue;
                int i=Array.BinarySearch(laneTicks,note.Time);
                if(i<0)i=~i;
                if(i<laneTicks.Length && laneTicks[i]<=note.End)measured.Add(note);
            }
            int possible=0;
            foreach(var tick in ticks){
                var n=tick.Note;
                if(measured.Contains(n))continue;
                possible++;
                double at=tick.Time;
                int points;
                if(n.Chip || n.Tick){
                    if(n.Hit.HasValue){
                        if(chart.Estimated && chart.Keys.Count>0 && (at<chart.Keys[0].Time || at>keysEnd))continue;
                        at=n.Hit.Value;
                        string grade=n.DisplayGrade(false);
                        if(grade.StartsWith("ERROR"))points=0;
                        else if(grade=="NEAR")points=1;
                        else if(grade=="CRITICAL" || grade=="S-CRITICAL")points=2;
                        else continue;
                    }else if(chart.MissedHead(n,keysEnd)){at+=Chart.MatchWindow;points=0;}
                    else continue;
                }else{
                    if(chart.AutoTiming=="scene")continue;
                    bool? hit;
                    if(n.Segment)hit=laser.Follows(n,at,chart.KnobRecordingEnd);
                    else{
                        if(chart.Keys.Count==0 || at<chart.Keys[0].Time || at>keysEnd)continue;
                        hit=(chart.MaskAt(at)&(1<<n.Lane))!=0;
                    }
                    if(!hit.HasValue)continue;
                    points=hit.Value?2:0;
                }
                results.Add(new Result{Time=at,Points=points});
            }
            // A miss breaks the previous chain before simultaneous successful ticks start a new one.
            var ordered=results.OrderBy(r=>r.Time).ThenBy(r=>r.Points).ToArray();
            times=new double[ordered.Length];totals=new ChainTally[ordered.Length+1];
            long earned=0;
            for(int i=0;i<ordered.Length;i++){
                var result=ordered[i];times[i]=result.Time;
                var tally=totals[i];earned+=result.Points;
                tally.Chain=result.Points==0?0:tally.Chain+1;
                tally.MaxChain=Math.Max(tally.Chain,tally.MaxChain);
                tally.Score=(int)(earned*10000000L/(2L*possible));
                totals[i+1]=tally;
            }
        }
        internal ChainTally At(double time){
            int lo=0,hi=times.Length;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(times[mid]<=time+1e-7)lo=mid+1;else hi=mid;}
            return totals[lo];
        }
    }
}
