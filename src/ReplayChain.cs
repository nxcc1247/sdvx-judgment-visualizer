using System;
using System.Collections.Generic;
using System.Linq;

namespace VoltexScope {
    internal struct ChainTally { public int Score,Chain,MaxChain,ExScore,ExDifference; }

    internal struct LaserOutcome {
        public int Lane;
        public double Time,Target;
        public float X;
        public bool Hit,Wide;
    }

    // This index belongs to a completed take. A seek and uninterrupted playback
    // return the same tally, independently of frame rate and judgement display options.
    internal sealed class ReplayChain {
        struct Result { public double Time; public int Points,Order,ExPoints,ExPossible; }
        internal readonly ReplayLasers SideLasers;
        readonly LaserOutcome[] lasers;
        readonly double[] times;
        readonly ChainTally[] totals;
        readonly bool gameScore;
        readonly double firstUnknown=double.PositiveInfinity;

        internal ReplayChain(Chart chart){
            var results=new List<Result>();
            var outcomes=new List<LaserOutcome>();
            var checks=new List<LaserCheck>();
            double keysEnd=chart.EndOfTake>0?chart.EndOfTake:chart.Keys.Count>0?chart.Keys[chart.Keys.Count-1].Time:0;
            var laser=chart.LaserJudge;
            gameScore=chart.Replay && !chart.Estimated && chart.Notes.Any(n=>(n.Chip || n.Tick) && n.Hit.HasValue);
            var ticks=gameScore || chart.AutoTiming=="game"?chart.Notes.Where(n=>n.Chip || n.Tick).Select(n=>new ChainTick(n.Time,n)).ToArray():chart.PreviewChain.Ticks;
            var exported=chart.Notes.Where(n=>n.Tick).GroupBy(n=>n.Lane).ToDictionary(g=>g.Key,g=>g.Select(n=>n.Time).ToArray());
            var measured=new HashSet<Note>();
            foreach(var note in chart.Notes.Where(n=>!n.Tick && !n.Chip)){
                double[] laneTicks;
                if(!exported.TryGetValue(note.Lane,out laneTicks))continue;
                int i=Array.BinarySearch(laneTicks,note.Time);
                if(i<0)i=~i;
                if(i<laneTicks.Length && laneTicks[i]<=note.End)measured.Add(note);
            }
            // RecordKeys binds each button-down to at most one note head. Use that binding for
            // the first hold tick when the player enters the hold just after the grid line.
            var lateHeads=new Dictionary<double,double>[6];
            for(int lane=0;lane<6;lane++)lateHeads[lane]=new Dictionary<double,double>();
            foreach(var a in chart.Actions)
                if(a.Down && a.TargetTime.HasValue && a.Time>a.TargetTime.Value)
                    lateHeads[a.Lane][a.TargetTime.Value]=a.Time;
            var nextHoldTick=new Dictionary<Note,double>();
            foreach(var tick in ticks){
                var n=tick.Note;
                if(n.Lane<6 && !n.Chip && !n.Tick && tick.Time>n.Time+1e-7 && !nextHoldTick.ContainsKey(n))
                    nextHoldTick.Add(n,tick.Time);
            }
            int possible=0;
            foreach(var tick in ticks){
                var n=tick.Note;
                if(measured.Contains(n))continue;
                LaserCheck check=null;
                if(n.Lane>=6){
                    var segment=n.Segment?n:chart.Visible(tick.Time-.001,tick.Time+.001)
                        .Where(s=>s.Segment && s.Lane==n.Lane)
                        .OrderBy(s=>s.End==s.Time?0:s.Time<=tick.Time && tick.Time<s.End?1:2)
                        .ThenBy(s=>Math.Abs(s.Time-tick.Time)).FirstOrDefault();
                    check=new LaserCheck{Target=segment!=null && segment.Time==segment.End?segment.Time:tick.Time,Segment=segment};
                    checks.Add(check);
                }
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
                        else {firstUnknown=Math.Min(firstUnknown,Math.Min(at,n.Time));continue;}
                    }else{
                        firstUnknown=Math.Min(firstUnknown,at);
                        if(!chart.MissedHead(n,keysEnd))continue;
                        at+=Chart.MatchWindow;points=0;
                    }
                }else{
                    if(chart.AutoTiming=="scene")continue;
                    bool? hit;
                    if(n.Segment)hit=laser.Follows(n,at,chart.KnobRecordingEnd);
                    else{
                        if(chart.Keys.Count==0 || at<chart.Keys[0].Time || at>keysEnd)continue;
                        hit=(chart.MaskAt(at)&(1<<n.Lane))!=0;
                        double press,nextTick;
                        if(hit==false && Math.Abs(at-n.Time)<1e-7 && lateHeads[n.Lane].TryGetValue(n.Time,out press) &&
                            press<n.End && press<=keysEnd && press<=n.Time+Chart.MatchWindow &&
                            (!nextHoldTick.TryGetValue(n,out nextTick) || press<nextTick)){
                            at=press;hit=true;
                        }
                    }
                    if(!hit.HasValue)continue;
                    points=hit.Value?2:0;
                }
                int exPossible=n.Chip?5:2;
                int exPoints=n.Chip && points==2 && n.DisplayGrade(true)=="S-CRITICAL"?5:n.Chip?2*points:points;
                results.Add(new Result{Time=at,Points=points,Order=n.ExportOrder,ExPoints=exPoints,ExPossible=exPossible});
                if(check!=null){
                    check.Hit=points>0;var segment=check.Segment;
                    outcomes.Add(new LaserOutcome{Lane=n.Lane,Time=at,Target=tick.Time,Hit=points>0,
                        Wide=segment!=null && segment.Wide,X=segment!=null?PreviewHighway.PositionAt(chart.Tempo,segment,tick.Time,segment.EndX):n.Lane==6?.08f:.92f});
                }
            }
            SideLasers=new ReplayLasers(chart,checks);
            lasers=outcomes.OrderBy(o=>o.Time).ToArray();
            // The CSV rounds judge times. Preserve the exported tick order for ties instead
            // of moving every ERROR before the other judgements on that frame.
            var ordered=results.OrderBy(r=>r.Time).ThenBy(r=>r.Order<0?r.Points:r.Order).ToArray();
            times=new double[ordered.Length];totals=new ChainTally[ordered.Length+1];
            long earned=0;
            for(int i=0;i<ordered.Length;i++){
                var result=ordered[i];times[i]=result.Time;
                var tally=totals[i];earned+=result.Points;
                tally.Chain=result.Points==0?0:tally.Chain+1;
                tally.MaxChain=Math.Max(tally.Chain,tally.MaxChain);
                tally.ExScore+=result.ExPoints;
                tally.ExDifference+=result.ExPoints-result.ExPossible;
                tally.Score=(int)(earned*10000000L/(2L*possible));
                totals[i+1]=tally;
            }
        }
        internal IEnumerable<LaserOutcome> LasersBetween(double from,double to){
            int lo=0,hi=lasers.Length;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(lasers[mid].Time<from)lo=mid+1;else hi=mid;}
            for(int i=lo;i<lasers.Length && lasers[i].Time<=to;i++)yield return lasers[i];
        }
        internal int? ScoreAt(double time){return gameScore && time<firstUnknown?(int?)At(time).Score:null;}
        // Only the uninterrupted prefix of the game's own judgement stream has a known chain.
        internal ChainTally? RecordedChainAt(double time){return gameScore && time<firstUnknown?(ChainTally?)At(time):null;}
        internal ChainTally? DisplayChainAt(double time){return gameScore?RecordedChainAt(time):times.Length>0?(ChainTally?)At(time):null;}
        internal ChainTally At(double time){
            int lo=0,hi=times.Length;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(times[mid]<=time+1e-7)lo=mid+1;else hi=mid;}
            return totals[lo];
        }
    }
}
