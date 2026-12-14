using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace VoltexScope {
    // Approximate the exported pendulums in the background, at their own frame rate. Only the output
    // channels are kept. Sampling is then independent of display FPS, pauses and the direction of a seek.
    internal sealed class StagePhysics {
        sealed class Parameter {public string Id {get;set;}}
        sealed class Link {
            public Parameter Source {get;set;}public Parameter Destination {get;set;}
            public string Type {get;set;}public float Weight {get;set;}public bool Reflect {get;set;}
            public float Scale {get;set;}public int VertexIndex {get;set;}
            internal int Index;
        }
        sealed class Bob {
            public double Acceleration {get;set;}public double Radius {get;set;}
            public double Delay {get;set;}public double Mobility {get;set;}
            internal double X,Y,Vx,Vy,Angle;
        }
        sealed class Range {public float Minimum {get;set;}public float Maximum {get;set;}public float Default {get;set;}}
        sealed class Normalize {public Range Position {get;set;}public Range Angle {get;set;}}
        sealed class Rig {
            public Link[] Input {get;set;}public Link[] Output {get;set;}
            public Bob[] Vertices {get;set;}public Normalize Normalization {get;set;}
        }
        sealed class Meta {public int Fps {get;set;}}
        sealed class FileData {public Meta Meta {get;set;}public Rig[] PhysicsSettings {get;set;}}
        readonly CubismMesh mesh;
        readonly int fps;
        readonly Rig[] groups;
        readonly HashSet<int> inputs=new HashSet<int>();
        readonly int[] outputs;
        StagePhysics(FileData data,CubismMesh body){
            mesh=body;fps=data.Meta.Fps>=15 && data.Meta.Fps<=120?data.Meta.Fps:30;
            groups=data.PhysicsSettings.Where(r=>r.Vertices.Length>=2 && r.Vertices.Length<=32 && r.Normalization!=null).Take(256).ToArray();
            foreach(var group in groups){
                foreach(var link in group.Input){
                    link.Index=Array.IndexOf(mesh.Parameters,link.Source.Id);
                    if(link.Index>=0)inputs.Add(link.Index);
                }
                foreach(var link in group.Output)link.Index=Array.IndexOf(mesh.Parameters,link.Destination.Id);
            }
            outputs=groups.SelectMany(g=>g.Output).Where(l=>l.Index>=0).Select(l=>l.Index).Distinct().ToArray();
        }
        internal static StagePhysics Load(JavaScriptSerializer reader,string text,CubismMesh mesh){
            return new StagePhysics(reader.Deserialize<FileData>(text),mesh);
        }
        internal bool IsInput(int index){return inputs.Contains(index);}
        void Solve(Rig rig,float[] values,bool start){
            double x=0,y=0,angle=0;
            foreach(var input in rig.Input){
                int id=input.Index;if(id<0)continue;
                double range=mesh.Maximum[id]-mesh.Minimum[id];if(range<=0)continue;
                double u=Math.Max(-1,Math.Min(1,(values[id]-mesh.Minimum[id])*2/range-1));
                Range norm=input.Type=="Angle"?rig.Normalization.Angle:rig.Normalization.Position;
                double value=(norm.Default+u*(u<0?norm.Default-norm.Minimum:norm.Maximum-norm.Default))*(input.Reflect?1:-1)*input.Weight*.01;
                if(input.Type=="Angle")angle+=value;else if(input.Type=="Y")y+=value;else x+=value;
            }
            angle*=Math.PI/180;
            double gx=Math.Sin(angle),gy=Math.Cos(angle);
            Bob[] chain=rig.Vertices;
            chain[0].X=x*gy+y*gx;chain[0].Y=y*gy-x*gx;chain[0].Angle=angle;
            for(int i=1;i<chain.Length;i++){
                var p=chain[i];var parent=chain[i-1];
                double delay=Math.Max(.001,p.Delay*30/fps);
                double force=p.Acceleration*delay*delay;
                double dx=start?gx:p.X-parent.X+p.Vx*delay+gx*force;
                double dy=start?gy:p.Y-parent.Y+p.Vy*delay+gy*force;
                double scale=p.Radius/Math.Max(.000001,Math.Sqrt(dx*dx+dy*dy));
                double px=parent.X+dx*scale,py=parent.Y+dy*scale;
                p.Vx=start?0:(px-p.X)*p.Mobility/delay;p.Vy=start?0:(py-p.Y)*p.Mobility/delay;
                p.X=px;p.Y=py;p.Angle=Math.Atan2(dx,dy);
            }
            foreach(var output in rig.Output){
                int id=output.Index,v=output.VertexIndex;
                if(id<0 || v<1 || v>=chain.Length)continue;
                var p=chain[v];var parent=chain[v-1];
                double value=output.Type=="X"?p.X-parent.X:output.Type=="Y"?p.Y-parent.Y:parent.Angle-p.Angle;
                if(output.Type=="Angle")value=Math.IEEERemainder(value,2*Math.PI);
                value*=output.Scale*(output.Reflect?-1:1);
                float target=(float)Math.Max(mesh.Minimum[id],Math.Min(mesh.Maximum[id],value));
                values[id]+=(target-values[id])*output.Weight*.01f;
            }
        }
        internal sealed class Sample {
            internal int[] Indices;
            internal int Fps,Frames;
            internal float[] Samples;
            internal void Apply(float[] values,float time){
                float cursor=Math.Min(Frames-1,time*Fps);int frame=(int)cursor;
                int a=frame*Indices.Length,b=Math.Min(frame+1,Frames-1)*Indices.Length;
                for(int i=0;i<Indices.Length;i++)values[Indices[i]]=Samples[a+i]+(Samples[b+i]-Samples[a+i])*(cursor-frame);
            }
        }
        internal Sample Bake(float duration,Action<float[],float> sample,CancellationToken token,bool repeating){
            if(!(duration>0 && duration<=60) || outputs.Length==0 || outputs.Length>512)return null;
            var baked=new Sample{Indices=outputs,Fps=fps,Frames=1+(int)Math.Ceiling(duration*fps)};
            baked.Samples=new float[baked.Frames*outputs.Length];
            var values=new float[mesh.Defaults.Length];
            // A looping idle starts with the velocity left by its tail. Warm up off the render
            // thread, then cache one full cycle for deterministic seeks and slow playback.
            int warm=repeating?Math.Min(baked.Frames-1,fps*2):0;
            for(int i=-warm;i<baked.Frames;i++){
                if(i%32==0)token.ThrowIfCancellationRequested();
                Array.Copy(mesh.Defaults,values,values.Length);
                sample(values,i<0?Math.Max(0,duration+(float)i/fps):Math.Min(duration,(float)i/fps));
                foreach(var group in groups)Solve(group,values,i==-warm);
                if(i>=0)for(int j=0;j<outputs.Length;j++)baked.Samples[i*outputs.Length+j]=values[outputs[j]];
            }
            return baked;
        }
    }
}
