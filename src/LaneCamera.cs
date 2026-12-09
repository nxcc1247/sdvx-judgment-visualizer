using System;
using System.Collections.Generic;
using System.Linq;

namespace VoltexScope {
    // The game's lane camera over the course of a chart, from the VOX SPCONTROLER rows and the lasers:
    // - CAM_RotX pitches the lane about the judgement line and CAM_Radi moves the camera nearer or further. Both are
    //   charted on a -1..1 scale that the chart's Realize rows map to a pitch angle (Realize 4, radians) and a camera
    //   distance (Realize 3) as a*v*v + b*v + c through the values listed for -1, 0 and 1; a ramp interpolates the
    //   physical values, not v.
    // - The lane rolls with the lasers, or follows a charted Tilt sequence instead while one runs; BIL_RotZ adds an
    //   angle of its own.
    // - A slam can carry a spin or a swing, which turns the lane for a while from the slam's time.
    // These rules come from reverse-engineering notes on the game (whiteou7/vox2ksh specs, sdvx-mobile-source) and were
    // checked against direct captures; see docs/开发与验证.md.
    internal sealed class LaneCamera {
        internal struct Ramp {
            public readonly double Start,End;public readonly float From,To;
            public Ramp(double start,double end,float from,float to){Start=start;End=end;From=from;To=to;}
        }
        // A slam's lane animation: Kind is the VOX roll type 1-7, Direction the sign of the slam's movement.
        internal struct Spin {
            public readonly double Start,Length;public readonly int Kind,Direction;
            public Spin(double start,double length,int kind,int direction){Start=start;Length=length;Kind=kind;Direction=direction;}
        }
        // VOX "Realize 3" lists the camera distance for CAM_Radi -1, 0 and 1. The auto tilt has long used the same three
        // numbers as its amplitude for TILT MODE INFO 0, 1 and 2, the first, 36.12, measured as 10 degrees.
        internal const float DegreesPerTiltUnit=10f/36.12f;
        internal const double RollStep=1/240.0;
        const double RollTail=8,LongestTrace=1800;
        readonly Ramp[] pitch,zoom,rotZ;
        readonly KeyValuePair<double,int>[] tilt;
        readonly KeyValuePair<double,float>[][] tiltSequences;
        readonly Spin[] spins;
        readonly float[] tiltUnits={36.12f,60.12f,110.12f},pitchUnits={.62f,.72f,1.03f};
        internal IEnumerable<Ramp> PitchChanges {get{return pitch;}}
        internal IEnumerable<Ramp> ZoomChanges {get{return zoom;}}
        internal IEnumerable<Ramp> RotZChanges {get{return rotZ;}}
        internal IEnumerable<KeyValuePair<double,int>> TiltChanges {get{return tilt;}}
        internal IEnumerable<KeyValuePair<double,float>[]> TiltSequences {get{return tiltSequences;}}
        internal IEnumerable<Spin> Spins {get{return spins;}}
        internal IEnumerable<float> TiltUnits {get{return tiltUnits;}}
        internal IEnumerable<float> PitchUnits {get{return pitchUnits;}}
        float[] roll;
        double rollStart;

        internal LaneCamera():this(new Ramp[0],new Ramp[0],new KeyValuePair<double,int>[0],null){}
        internal LaneCamera(IEnumerable<Ramp> pitch,IEnumerable<Ramp> zoom,IEnumerable<KeyValuePair<double,int>> tiltModes,float[] tiltAmplitudes,
            float[] pitchAngles=null,IEnumerable<KeyValuePair<double,float>[]> tiltSequences=null,IEnumerable<Spin> spins=null,IEnumerable<Ramp> rotZ=null){
            // OrderBy is stable, so of two rows at the same time the later one in the file wins.
            this.pitch=pitch.OrderBy(r=>r.Start).ToArray();
            this.zoom=zoom.OrderBy(r=>r.Start).ToArray();
            tilt=tiltModes.OrderBy(m=>m.Key).ToArray();
            if(tiltAmplitudes!=null)Array.Copy(tiltAmplitudes,tiltUnits,Math.Min(tiltUnits.Length,tiltAmplitudes.Length));
            if(pitchAngles!=null)Array.Copy(pitchAngles,pitchUnits,Math.Min(pitchUnits.Length,pitchAngles.Length));
            this.tiltSequences=(tiltSequences??new KeyValuePair<double,float>[0][]).Where(s=>s.Length>0).OrderBy(s=>s[0].Key).ToArray();
            this.spins=(spins??new Spin[0]).OrderBy(s=>s.Start).ToArray();
            this.rotZ=(rotZ??new Ramp[0]).OrderBy(r=>r.Start).ToArray();
        }
        internal float PitchAt(double t){return ValueAt(pitch,t);}
        internal float ZoomAt(double t){return ValueAt(zoom,t);}
        static float ValueAt(Ramp[] ramps,double t){
            int lo=Find(ramps,t);
            if(lo==0)return 0;
            var r=ramps[lo-1];
            if(t>=r.End || r.End<=r.Start)return r.To;
            return r.From+(r.To-r.From)*(float)((t-r.Start)/(r.End-r.Start));
        }
        static int Find(Ramp[] ramps,double t){
            int lo=0,hi=ramps.Length;
            while(lo<hi){int mid=(lo+hi)/2;if(ramps[mid].Start<=t)lo=mid+1;else hi=mid;}
            return lo;
        }
        // The value of a Realize curve through (-1, low), (0, centre) and (1, high).
        static double Realize(float[] units,double v){
            double low=units[0],centre=units[1],high=units[2];
            return (low-centre+(high-low)*.5)*v*v+(high-low)*.5*v+centre;
        }
        static double PhysicalAt(Ramp[] ramps,double t,float[] units){
            int lo=Find(ramps,t);
            if(lo==0)return Realize(units,0);
            var r=ramps[lo-1];
            if(t>=r.End || r.End<=r.Start)return Realize(units,r.To);
            double from=Realize(units,r.From),to=Realize(units,r.To);
            return from+(to-from)*((t-r.Start)/(r.End-r.Start));
        }
        // The lane's pitch in radians and the camera's distance in the game's units at t.
        internal double PitchAngleAt(double t){return Math.Max(.05,Math.Min(1.45,PhysicalAt(pitch,t,pitchUnits)));}
        internal double RadiusAt(double t){return Math.Max(4,PhysicalAt(zoom,t,tiltUnits));}
        // The play screen was measured at CAM_RotX 0 and CAM_Radi -0.25 of the standard Realize rows: pitch 0.72 rad,
        // distance 51.68. Seen from the judgement line, the horizon rises with tan(pitch), the lane's width at the line
        // scales with 1/distance and its depth with cos(pitch)/distance; the measured horizons at the chart origin of a
        // pulled-back opening (y 738 at RotX -1, 706 at -0.5, 598 at 0) follow these within 3 px.
        internal const double RestPitch=.72,RestRadius=51.6825;
        internal static double HorizonRise(double pitch){return Math.Tan(pitch)/Math.Tan(RestPitch);}
        internal static double DepthScale(double pitch,double radius){return Math.Cos(pitch)/Math.Cos(RestPitch)*RestRadius/radius;}
        internal static double WidthScale(double radius){return RestRadius/radius;}

        // Largest roll in degrees for the tilt mode in force at t.
        internal float AmplitudeAt(double t){
            int mode=ModeAt(t);
            return tiltUnits[Math.Max(0,Math.Min(tiltUnits.Length-1,mode))]*DegreesPerTiltUnit;
        }
        int ModeAt(double t){
            int lo=0,hi=tilt.Length;
            while(lo<hi){int mid=(lo+hi)/2;if(tilt[mid].Key<=t)lo=mid+1;else hi=mid;}
            return lo==0?0:tilt[lo-1].Value;
        }
        // Roll in degrees, positive when the right side of the lane drops, BIL_RotZ included.
        internal float RollAt(double t){return TraceAt(t)+ValueAt(rotZ,t);}
        float TraceAt(double t){
            if(roll==null || roll.Length==0)return 0;
            double at=(t-rollStart)/RollStep;
            if(at<=0)return roll[0];
            int i=(int)at;
            if(i>=roll.Length-1)return roll[roll.Length-1];
            return roll[i]+(roll[i+1]-roll[i])*(float)(at-i);
        }
        // A charted Tilt sequence holds the lane at its keyed value, interpolated between keys, in place of the laser
        // tilt: 1.0 is -23.75 degrees, or -10 degrees under a TILT MODE other than 0.
        bool ManualTiltAt(double t,out float degrees){
            degrees=0;
            foreach(var keys in tiltSequences){
                if(keys[0].Key>t)break;
                if(keys[keys.Length-1].Key<t)continue;
                float value=keys[0].Value;
                for(int i=0;i<keys.Length;i++){
                    if(keys[i].Key>t){
                        var a=keys[i-1];var b=keys[i];
                        value=a.Value+(b.Value-a.Value)*(float)((t-a.Key)/(b.Key-a.Key));
                        break;
                    }
                    value=keys[i].Value;
                }
                degrees=value*(ModeAt(t)==0?-23.75f:-10f);
                return true;
            }
            return false;
        }
        // The lane rolls by amplitude*(left + right - 1), counting only lasers in progress, positions 0..1 as charted
        // (a wide laser is not doubled). It follows at one amplitude per beat and returns to level at one amplitude per
        // four beats once no laser is in progress. A charted Tilt sequence replaces that target while it runs and is
        // followed at 75 degrees a second, twice the game's laser rate. The trace is sampled once so seeking needs no
        // replay.
        const float ManualTiltRate=75;
        internal void EnsureRoll(IEnumerable<Note> notes,TempoMap tempo){
            if(roll!=null)return;
            var lanes=new[]{6,7}.Select(l=>notes.Where(n=>n.Segment && n.Lane==l).OrderBy(n=>n.Time).ThenBy(n=>n.End).ToArray()).ToArray();
            var spans=lanes.Where(l=>l.Length>0).Select(l=>new[]{l[0].Time,l.Max(n=>n.End)})
                .Concat(tiltSequences.Select(s=>new[]{s[0].Key,s[s.Length-1].Key})).ToArray();
            if(spans.Length==0){roll=new float[0];return;}
            double first=spans.Min(s=>s[0]),last=spans.Max(s=>s[1]);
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
                float amplitude=AmplitudeAt(t),manual,target,step;
                if(ManualTiltAt(t,out manual)){target=manual;step=(float)(ManualTiltRate*RollStep);}
                else{
                    double beat=tempo==null?.5:60/Math.Max(1,tempo.BpmAt(t));
                    target=active?amplitude*Math.Max(-1,Math.Min(1,sum)):0;
                    step=(float)(amplitude/(active?beat:4*beat)*RollStep);
                }
                value+=Math.Max(-step,Math.Min(step,target-value));
                trace[i]=value;
            }
            roll=trace;
        }

        // Spin and swing curves of the game, in degrees, with u the share of the animation done and d the slam's
        // direction. Kinds 1, 2, 3 and 6 turn the lane once in the first 3/7, kind 4 three times in the first 3/4, then
        // the lane rocks back to rest; kinds 5 and 7 swing it to and fro, about 61 degrees at the first peak. In the
        // game's sense a positive angle turns the lane anticlockwise: in direct captures a slam to the left spins the lane
        // clockwise (サイハテ MXM bar 45) and a slam to the right swings it anticlockwise (神凪 MXM bar 84).
        internal static double SpinCurve(int kind,double u,int d){
            if(kind==5 || kind==7)return 80*d*Math.Sin(2.1*Math.PI*u)*(1-u);
            if(kind==4)return u<.75?1440*d*u:120*d*Math.Sin(17.59*(u-.75))*(.25-(u-.75));
            const double turn=3.0/7;
            return u<turn?840*d*u:52.5*d*Math.Sin(7.6969*(u-turn))*(4.0/7-(u-turn));
        }
        // Default lengths in beats for a slam whose length column is 0, by kind; kinds 6 and 7 count tenths of a beat.
        internal static readonly double[] SpinBeats={0,7,2,3,12,3,7,3};
        internal static double SpinUnit(int kind){return kind==6 || kind==7?.1:1;}
        // The lane's spin at t in this class's roll sense (positive clockwise) and the controller's lean with it. The
        // controller and judgement line do not turn with a spin: in the captures they lean about 33 degrees the same way
        // at once, ease back as the lane comes round and then follow its last rocking; during a swing they lean with the
        // lane, up to that angle.
        internal float SpinAt(double t,out float lean){
            lean=0;
            int lo=0,hi=spins.Length;
            while(lo<hi){int mid=(lo+hi)/2;if(spins[mid].Start<=t)lo=mid+1;else hi=mid;}
            if(lo==0)return 0;
            var s=spins[lo-1];
            double u=(t-s.Start)/s.Length;
            if(s.Length<=0 || u>1)return 0;
            float angle=-(float)SpinCurve(s.Kind,u,s.Direction);
            const float Lean=33;
            if(s.Kind==5 || s.Kind==7)lean=Math.Max(-Lean,Math.Min(Lean,angle));
            else{
                double turn=s.Kind==4?.75:3.0/7;
                lean=u<turn?-s.Direction*Lean*(float)(Math.Min(1,u/.05)*(1-u/turn)):angle;
            }
            return angle;
        }
    }
}
