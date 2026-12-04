using System;
using System.Collections.Generic;
using System.Linq;

namespace VoltexScope {
    // The game's lane camera over the course of a chart. VOX charts move it with SPCONTROLER rows: CAM_RotX pitches the
    // lane about the centre of the judgement line and CAM_Radi moves the camera nearer or further along the same pivot.
    // The lane also rolls with the lasers. The rules were measured against direct captures; see docs/开发与验证.md.
    internal sealed class LaneCamera {
        internal struct Ramp {
            public readonly double Start,End;public readonly float From,To;
            public Ramp(double start,double end,float from,float to){Start=start;End=end;From=from;To=to;}
        }
        // VOX "Realize 3" lists the tilt amplitude for TILT MODE INFO 0, 1 and 2 in the game's own unit.
        // The usual first value, 36.12, measured as 10 degrees.
        internal const float DegreesPerTiltUnit=10f/36.12f;
        internal const double RollStep=1/240.0;
        const double RollTail=8,LongestTrace=1800;
        readonly Ramp[] pitch,zoom;
        readonly double[] modeTimes;
        readonly int[] modes;
        readonly float[] amplitudes={36.12f*DegreesPerTiltUnit,60.12f*DegreesPerTiltUnit,110.12f*DegreesPerTiltUnit};
        float[] roll;
        double rollStart;

        internal LaneCamera():this(new Ramp[0],new Ramp[0],new KeyValuePair<double,int>[0],null){}
        internal LaneCamera(IEnumerable<Ramp> pitch,IEnumerable<Ramp> zoom,IEnumerable<KeyValuePair<double,int>> tiltModes,float[] tiltAmplitudes){
            // OrderBy is stable, so of two rows at the same time the later one in the file wins.
            this.pitch=pitch.OrderBy(r=>r.Start).ToArray();
            this.zoom=zoom.OrderBy(r=>r.Start).ToArray();
            var ordered=tiltModes.OrderBy(m=>m.Key).ToArray();
            modeTimes=ordered.Select(m=>m.Key).ToArray();
            modes=ordered.Select(m=>m.Value).ToArray();
            if(tiltAmplitudes!=null)
                for(int i=0;i<amplitudes.Length && i<tiltAmplitudes.Length;i++)amplitudes[i]=tiltAmplitudes[i]*DegreesPerTiltUnit;
        }
        internal bool Moves {get{return pitch.Length>0 || zoom.Length>0;}}
        internal float PitchAt(double t){return ValueAt(pitch,t);}
        // An authored edge-on view can hide every note behind the judgement line.
        // In replay, ease the lowest half-unit of pitch into a readable range.
        internal float ReplayPitchAt(double t){
            float value=PitchAt(t);
            if(value>=-.5f)return value;
            float dip=Math.Min(.5f,-.5f-value);
            return -.5f-dip*(1-dip);
        }
        internal float ZoomAt(double t){return ValueAt(zoom,t);}
        static float ValueAt(Ramp[] ramps,double t){
            int lo=0,hi=ramps.Length;
            while(lo<hi){int mid=(lo+hi)/2;if(ramps[mid].Start<=t)lo=mid+1;else hi=mid;}
            if(lo==0)return 0;
            var r=ramps[lo-1];
            if(t>=r.End || r.End<=r.Start)return r.To;
            return r.From+(r.To-r.From)*(float)((t-r.Start)/(r.End-r.Start));
        }
        // Largest roll in degrees for the tilt mode in force at t.
        internal float AmplitudeAt(double t){
            int lo=0,hi=modeTimes.Length;
            while(lo<hi){int mid=(lo+hi)/2;if(modeTimes[mid]<=t)lo=mid+1;else hi=mid;}
            int mode=lo==0?0:modes[lo-1];
            return amplitudes[Math.Max(0,Math.Min(amplitudes.Length-1,mode))];
        }
        // Roll in degrees, positive when the right side of the lane drops.
        internal float RollAt(double t){
            if(roll==null || roll.Length==0)return 0;
            double at=(t-rollStart)/RollStep;
            if(at<=0)return roll[0];
            int i=(int)at;
            if(i>=roll.Length-1)return roll[roll.Length-1];
            return roll[i]+(roll[i+1]-roll[i])*(float)(at-i);
        }
        // The lane rolls by amplitude*(left + right - 1), counting only lasers in progress, positions 0..1 as charted
        // (a wide laser is not doubled). It follows at one amplitude per beat and returns to level at one amplitude per
        // four beats once no laser is in progress. The trace is sampled once so seeking needs no replay.
        internal void EnsureRoll(IEnumerable<Note> notes,TempoMap tempo){
            if(roll!=null)return;
            var lanes=new[]{6,7}.Select(l=>notes.Where(n=>n.Segment && n.Lane==l).OrderBy(n=>n.Time).ThenBy(n=>n.End).ToArray()).ToArray();
            if(lanes.All(l=>l.Length==0)){roll=new float[0];return;}
            double first=lanes.Where(l=>l.Length>0).Min(l=>l[0].Time),last=lanes.Where(l=>l.Length>0).Max(l=>l.Max(n=>n.End));
            rollStart=first-RollStep;
            int count=(int)Math.Ceiling(Math.Min(LongestTrace,last+RollTail-rollStart)/RollStep)+1;
            var trace=new float[count];var cursor=new int[2];float value=0;
            for(int i=0;i<count;i++){
                double t=rollStart+i*RollStep;
                bool active=false;float sum=0;
                for(int k=0;k<2;k++){
                    var lane=lanes[k];
                    while(cursor[k]<lane.Length && lane[cursor[k]].End<t)cursor[k]++;
                    for(int j=cursor[k];j<lane.Length && lane[j].Time<=t;j++){
                        if(lane[j].End<t)continue;
                        float x=PreviewHighway.PositionAt(tempo,lane[j],t,lane[j].EndX);
                        sum+=k==0?x:x-1;active=true;break;
                    }
                }
                float amplitude=AmplitudeAt(t);
                double beat=tempo==null?.5:60/Math.Max(1,tempo.BpmAt(t));
                float target=active?amplitude*Math.Max(-1,Math.Min(1,sum)):0;
                float step=(float)(amplitude/(active?beat:4*beat)*RollStep);
                value+=Math.Max(-step,Math.Min(step,target-value));
                trace[i]=value;
            }
            roll=trace;
        }
    }
}
