using System;
using System.Collections.Generic;
using System.Linq;

namespace VoltexScope {
    internal struct ChainTick {
        internal readonly double Time;
        internal readonly Note Note;
        internal ChainTick(double time,Note note){Time=time;Note=note;}
    }

    // Both autoplay and recorded input are evaluated on this musical grid.
    internal sealed class PreviewChain {
        const double Epsilon=0.0000001;
        internal readonly ChainTick[] Ticks;
        internal readonly bool CatalogVerified;
        internal int Total {get{return Ticks.Length;}}
        internal static int? CatalogChain(Chart chart,int maxExScore){
            if(maxExScore<=0)return null;
            int chips=chart.Notes.Count(n=>n.Chip);
            int sustained=maxExScore-5*chips;
            return sustained>=0 && sustained%2==0?(int?)(chips+sustained/2):null;
        }
        internal int At(double seconds){
            int lo=0,hi=Ticks.Length;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(Ticks[mid].Time<=seconds+Epsilon)lo=mid+1;else hi=mid;}
            return lo;
        }
        internal PreviewChain(Chart chart){
            var tempo=chart.Tempo??new TempoMap(new TempoPoint{Bpm=120});
            Ticks=Build(chart,tempo,null);
            CatalogVerified=chart.CatalogChain.HasValue && Ticks.Length==chart.CatalogChain.Value;
            if(!chart.CatalogChain.HasValue || CatalogVerified)return;
            // On charts with irregular bars or tempo changes, a subdivision may straddle a
            // timing boundary. Only adopt a restarted grid when the game's EX total confirms it.
            foreach(var boundaries in TimingBoundaries(chart,tempo)){
                if(boundaries.Length==0)continue;
                var candidate=Build(chart,tempo,boundaries);
                if(candidate.Length==chart.CatalogChain.Value){Ticks=candidate;CatalogVerified=true;break;}
            }
        }
        static IEnumerable<double[]> TimingBoundaries(Chart chart,TempoMap tempo){
            yield return tempo.Points.Skip(1).Select(p=>p.Beat).Distinct().ToArray();
            yield return chart.Measures.Skip(1).Select(tempo.BeatAt).ToArray();
            // High-BPM sections halve the tick rate. Check their bar lines independently.
            yield return chart.Measures.Skip(1).Where(t=>tempo.BpmAt(t+Epsilon)>=255).Select(tempo.BeatAt).ToArray();
        }
        static ChainTick[] Build(Chart chart,TempoMap tempo,double[] boundaries){
            var result=new List<ChainTick>();
            foreach(var n in chart.Notes.Where(n=>n.Chip || n.Tick))result.Add(new ChainTick(n.Time,n));
            // Adjacent VOX rows on a button lane can change the FX of a single hold.
            // Apply release leniency only at the end of that physical hold.
            foreach(var holds in chart.PhysicalHolds()){
                var ticks=Grid(chart,tempo,holds,0,holds.Length,true,boundaries);
                int count=ticks.Count-UnjudgedTail(ticks.Count);
                int hold=0;
                for(int i=0;i<count;i++){
                    while(hold+1<holds.Length && holds[hold+1].Time<=ticks[i]+Epsilon)hold++;
                    result.Add(new ChainTick(ticks[i],holds[hold]));
                }
            }
            for(int lane=6;lane<=7;lane++){
                var segments=chart.Notes.Where(n=>n.Lane==lane && n.Segment).ToArray();
                for(int first=0;first<segments.Length;){
                    int end=first+1;
                    while(end<segments.Length && segments[end].Time==segments[end-1].End && segments[end].X==segments[end-1].EndX)end++;
                    var ticks=Grid(chart,tempo,segments,first,end,false,boundaries);
                    var occupied=new HashSet<int>();bool hasSlam=false;
                    for(int i=first;i<end;i++){
                        var n=segments[i];
                        if(n.Time!=n.End || n.X==n.EndX)continue;
                        result.Add(new ChainTick(n.Time,n));hasSlam=true;
                        // A slam is one judgement and suppresses sustained ticks less than
                        // 50 ms away. Use chart time: the same musical spacing can cross
                        // that boundary at different BPMs.
                        const double window=.05;
                        // A new laser node ends the slam's influence. Dense curves can resume
                        // ticking before the nominal time window expires.
                        double from=Math.Max(n.Time-window+Epsilon,i>first?segments[i-1].Time-Epsilon:n.Time-Epsilon);
                        double nodeEnd=i+1<end && segments[i+1].End>n.Time?segments[i+1].End-Epsilon:n.Time+Epsilon;
                        double until=Math.Min(n.Time+window-Epsilon,nodeEnd);
                        int at=ticks.BinarySearch(from);
                        if(at<0)at=~at;
                        while(at<ticks.Count && ticks[at]<until)occupied.Add(at++);
                    }
                    if(ticks.Count==0 && !hasSlam && segments[end-1].End>segments[first].Time)result.Add(new ChainTick(segments[first].Time,segments[first]));
                    int segment=first;
                    for(int i=0;i<ticks.Count;i++){
                        while(segment+1<end && segments[segment+1].Time<=ticks[i]+Epsilon)segment++;
                        if(!occupied.Contains(i))result.Add(new ChainTick(ticks[i],segments[segment]));
                    }
                    first=end;
                }
            }
            return result.OrderBy(t=>t.Time).ThenBy(t=>t.Note.Lane).ToArray();
        }
        // The game does not judge the last ticks of a long hold: two of seven or more, one of six.
        static int UnjudgedTail(int count){return count>=7?2:count>=6?1:0;}
        // The last tick the game judges on one physical hold (its parts in order), or null when it has none; letting go
        // after it misses nothing. It is worked out from this hold alone, on the plain grid (no boundary variants), so it
        // can be asked while a take is still being loaded, before the chart's cached chain is complete.
        internal static double? LastJudgedTick(Chart chart,Note[] hold){
            var ticks=Grid(chart,chart.Tempo??new TempoMap(new TempoPoint{Bpm=120}),hold,0,hold.Length,true,null);
            int judged=ticks.Count-UnjudgedTail(ticks.Count);
            return judged>0?ticks[judged-1]:(double?)null;
        }
        static double Interval(TempoMap tempo,double time){return tempo.BpmAt(time+Epsilon)<255?.25:.5;}
        static List<double> Grid(Chart chart,TempoMap tempo,Note[] notes,int first,int end,bool includeOffGridHead,double[] boundaries){
            var result=new List<double>();
            for(int i=first;i<end;){
                int next=i+1;double spacing=notes[i].TickBeats;
                while(next<end && notes[next].TickBeats==spacing)next++;
                AddGrid(result,chart,tempo,notes[i].Time,notes[next-1].End,spacing,i==first && includeOffGridHead,boundaries);
                i=next;
            }
            return result;
        }
        static void AddGrid(List<double> result,Chart chart,TempoMap tempo,double start,double end,double spacing,bool includeOffGridHead,double[] boundaries){
            if(start>=end)return;
            double first=tempo.BeatAt(start),last=tempo.BeatAt(end),step=spacing>0?spacing:Interval(tempo,start);
            // The subdivisions are relative to the starting bar, including after odd meters.
            int measure=Array.BinarySearch(chart.Measures,start);
            if(measure<0)measure=~measure-1;
            double origin=spacing>0 || measure<0?0:tempo.BeatAt(chart.Measures[measure]);
            double beat=origin+Math.Ceiling((first-origin)/step-Epsilon)*step;
            if(includeOffGridHead && beat>first+Epsilon)result.Add(start);
            int change=0;
            if(boundaries!=null && spacing==0){
                change=Array.BinarySearch(boundaries,first+Epsilon);
                if(change<0)change=~change;
            }else boundaries=null;
            while(true){
                if(boundaries!=null && change<boundaries.Length && boundaries[change]<=beat+Epsilon)beat=boundaries[change++];
                if(beat>=last-Epsilon)break;
                double time=tempo.TimeAt(beat);
                if(result.Count>=2000000)throw new FormatException("谱面的持续判定点过多。");
                result.Add(time);beat+=spacing>0?spacing:Interval(tempo,time);
            }
        }
    }
}
