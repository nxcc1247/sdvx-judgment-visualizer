using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VoltexScope {
    // Keep the exported motion curves in time order. A seek samples them directly without replaying previous frames.
    internal sealed class MotionCurve {
        struct Segment {
            internal int Kind;
            internal float T0,V0,T1,V1,T2,V2,T3,V3;
        }
        readonly Segment[] keys;
        readonly float first;
        readonly bool restricted;
        internal MotionCurve(float[] values,bool restricted){
            this.restricted=restricted;
            if(values==null || values.Length<2)throw new InvalidDataException();
            first=values[1];var segments=new List<Segment>();
            for(int i=2;i<values.Length;){
                int kind=(int)values[i],next=i+(kind==1?7:3);
                if(kind<0 || kind>3 || next>values.Length || values[next-2]<values[i-2])throw new InvalidDataException();
                var s=new Segment{Kind=kind,T0=values[i-2],V0=values[i-1],T3=values[next-2],V3=values[next-1]};
                if(kind==1){s.T1=values[i+1];s.V1=values[i+2];s.T2=values[i+3];s.V2=values[i+4];}
                segments.Add(s);i=next;
            }
            keys=segments.ToArray();
        }
        static float Cubic(float a,float b,float c,float d,float t){
            float u=1-t;return u*u*u*a+3*u*t*(u*b+t*c)+t*t*t*d;
        }
        internal float At(float time){
            if(keys.Length==0 || time<keys[0].T0)return first;
            int lo=0,hi=keys.Length;
            while(lo<hi){int mid=(lo+hi)/2;if(keys[mid].T3<=time)lo=mid+1;else hi=mid;}
            if(lo==keys.Length)return keys[lo-1].V3;
            var s=keys[lo];
            if(s.Kind==2)return s.V0;
            if(s.Kind==3)return s.V3;
            if(time==s.T0)return s.V0;
            float t=(time-s.T0)/(s.T3-s.T0);
            if(s.Kind==0)return s.V0+(s.V3-s.V0)*t;
            if(!restricted){
                float a=0,b=1;
                for(int i=0;i<14;i++){float m=(a+b)*.5f;if(Cubic(s.T0,s.T1,s.T2,s.T3,m)<time)a=m;else b=m;}
                t=(a+b)*.5f;
            }
            return Cubic(s.V0,s.V1,s.V2,s.V3,t);
        }
    }

    internal sealed class LiveModel : IDisposable {
        sealed class MotionFile {public string File {get;set;}}
        sealed class References {
            public string Moc {get;set;}
            public string Physics {get;set;}
            public string[] Textures {get;set;}
            public Dictionary<string,MotionFile[]> Motions {get;set;}
        }
        sealed class Manifest {public References FileReferences {get;set;}}
        sealed class Metadata {public float Duration {get;set;}public float FadeInTime {get;set;}public bool AreBeziersRestricted {get;set;}}
        sealed class Curve {
            public string Target {get;set;}public string Id {get;set;}public float[] Segments {get;set;}
            internal int Index;
            internal MotionCurve Track;
        }
        sealed class Clip {public Metadata Meta {get;set;}public Curve[] Curves {get;set;} internal StagePhysics.Sample Physics;}
        readonly Dictionary<string,Clip> clips=new Dictionary<string,Clip>(StringComparer.OrdinalIgnoreCase);
        CubismMesh mesh;
        Bitmap[] images;
        int[] textures;
        int uploaded;
        float[] defaultParts,priorValues,priorParts,tailValues,tailParts;
        internal bool Ready {get{return uploaded==textures.Length;}}
        static string Asset(string dir,string file,string suffix,int limit){
            if(string.IsNullOrEmpty(file) || file.Contains(":") || file.Contains("..") || Path.IsPathRooted(file) ||
                !file.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            string path=Path.Combine(dir,file);
            if(new FileInfo(path).Length>limit)throw new InvalidDataException();
            return path;
        }
        // .motion3 files store hundreds of thousands of numbers in flat arrays. Decode those directly
        // and let the framework JSON reader handle the much smaller object graph and escaped names.
        static Clip ReadMotion(JavaScriptSerializer reader,string text){
            var arrays=new List<float[]>();var header=new StringBuilder();
            int at=0,start;
            while((start=text.IndexOf("\"Segments\"",at,StringComparison.Ordinal))>=0){
                int open=text.IndexOf('[',start),end=open<0?-1:text.IndexOf(']',open);
                if(end<0 || arrays.Count>=8192)throw new InvalidDataException();
                header.Append(text,at,open-at+1);header.Append(']');at=end+1;
                int length=1;
                for(int j=open+1;j<end;j++)if(text[j]==',')length++;
                var numbers=new float[length];int index=0;
                for(int j=open+1;j<=end;j++){
                    if(j!=end && text[j]!=',')continue;
                    float value;
                    if(!float.TryParse(text.Substring(open+1,j-open-1),NumberStyles.Float,CultureInfo.InvariantCulture,out value) ||
                        float.IsNaN(value) || float.IsInfinity(value))throw new InvalidDataException();
                    numbers[index++]=value;open=j;
                }
                arrays.Add(numbers);
            }
            header.Append(text,at,text.Length-at);
            var clip=reader.Deserialize<Clip>(header.ToString());
            if(clip==null || clip.Meta==null || clip.Curves==null || clip.Curves.Length!=arrays.Count)throw new InvalidDataException();
            for(int i=0;i<arrays.Count;i++)clip.Curves[i].Segments=arrays[i];
            return clip;
        }
        static Bitmap Decode(string path){
            using(var input=new Bitmap(path)){
                if(input.Width>8192 || input.Height>8192)throw new InvalidDataException();
                double scale=Math.Min(1,2048.0/Math.Max(input.Width,input.Height));
                var bmp=new Bitmap((int)(input.Width*scale),(int)(input.Height*scale),PixelFormat.Format32bppArgb);
                using(var g=Graphics.FromImage(bmp)){
                    g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.DrawImage(input,new Rectangle(0,0,bmp.Width,bmp.Height));
                }
                return bmp;
            }
        }
        internal LiveModel(string root,string name,Cubism runtime,CancellationToken token){
            try{
                string dir=Path.Combine(root,"live2d",Path.GetDirectoryName(name));
                var reader=new JavaScriptSerializer{MaxJsonLength=12<<20,RecursionLimit=32};
                string path=Asset(dir,Path.GetFileName(name)+".model3.json",".model3.json",256<<10);
                var files=reader.Deserialize<Manifest>(File.ReadAllText(path)).FileReferences;
                mesh=new CubismMesh(runtime,File.ReadAllBytes(Asset(dir,files.Moc,".moc3",32<<20)));
                defaultParts=(float[])mesh.PartAlpha.Clone();
                priorParts=new float[defaultParts.Length];priorValues=new float[mesh.Values.Length];
                tailParts=new float[defaultParts.Length];tailValues=new float[mesh.Values.Length];
                if(files.Textures.Length==0 || files.Textures.Length>8)throw new InvalidDataException();
                images=new Bitmap[files.Textures.Length];textures=new int[images.Length];
                for(int i=0;i<images.Length;i++){
                    token.ThrowIfCancellationRequested();
                    images[i]=Decode(Asset(dir,files.Textures[i],".png",64<<20));
                }
                StagePhysics physics=null;
                if(!string.IsNullOrEmpty(files.Physics)){
                    try{physics=StagePhysics.Load(reader,File.ReadAllText(Asset(dir,files.Physics,".physics3.json",2<<20)),mesh);}
                    catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
                }
                foreach(var group in files.Motions.Take(64)){
                    token.ThrowIfCancellationRequested();
                    if(group.Value.Length==0)continue;
                    try{
                        string file=Asset(dir,group.Value[0].File,".motion3.json",12<<20);
                        var clip=ReadMotion(reader,File.ReadAllText(file));
                        if(clip.Meta.Duration<=0)continue;
                        foreach(var c in clip.Curves){
                            c.Index=Array.IndexOf(c.Target=="PartOpacity"?mesh.Parts:mesh.Parameters,c.Id);
                            c.Track=new MotionCurve(c.Segments,clip.Meta.AreBeziersRestricted);
                            c.Segments=null;
                        }
                        if(physics!=null){
                            var drivers=clip.Curves.Where(c=>c.Index>=0 && c.Target=="Parameter" && physics.IsInput(c.Index)).ToArray();
                            clip.Physics=physics.Bake(clip.Meta.Duration,(values,time)=>{
                                foreach(var driver in drivers)values[driver.Index]=driver.Track.At(time);
                            },token,group.Key.IndexOf("idle",StringComparison.OrdinalIgnoreCase)>=0 ||
                                group.Key=="EG1" || group.Key=="EG2" || group.Key=="EG3");
                        }
                        clips[group.Key]=clip;
                    }catch(IOException){}catch(InvalidDataException){}catch(ArgumentException){}catch(InvalidOperationException){}
                }
                if(clips.Count==0)throw new InvalidDataException("没有可播放的动作");
            }catch{Dispose();throw;}
        }
        internal void UploadOne(){
            if(Ready)return;
            textures[uploaded]=GL.Upload(images[uploaded],false);
            images[uploaded].Dispose();images[uploaded]=null;uploaded++;
        }
        internal static float Fade(double elapsed,double seconds){
            if(seconds<=0 || elapsed>=seconds)return 1;
            if(elapsed<=0)return 0;
            return (float)(.5-.5*Math.Cos(Math.PI*elapsed/seconds));
        }
        static void Blend(float[] previous,float[] current,float weight){
            for(int i=0;i<current.Length;i++)current[i]=previous[i]+(current[i]-previous[i])*weight;
        }
        static float Sample(Clip clip,float time,float[] values,float[] parts){
            float opacity=1;
            foreach(var c in clip.Curves){
                if(c.Target=="Model" && c.Id=="Opacity")opacity=c.Track.At(time);
                else if(c.Index>=0)(c.Target=="PartOpacity"?parts:values)[c.Index]=c.Track.At(time);
            }
            if(clip.Physics!=null)clip.Physics.Apply(values,time);
            return opacity;
        }
        float Sequence(Clip entry,string idle,double elapsed,float[] values,float[] parts){
            Array.Copy(mesh.Defaults,values,values.Length);Array.Copy(defaultParts,parts,parts.Length);
            float end=entry.Meta.Duration;
            float alpha=Sample(entry,(float)Math.Min(end,elapsed),values,parts);
            Clip loop;
            if(elapsed<end || idle==null || !clips.TryGetValue(idle,out loop))return alpha;
            // Preserve parameters omitted from the idle motion. Match the pose at the join in
            // model space; textures and the layer itself never dissolve or change playback speed.
            double age=elapsed-end,phase=age%loop.Meta.Duration;
            float weight=Fade(phase,Math.Min(.10,loop.Meta.Duration*.1));
            if(weight<1){
                Array.Copy(values,tailValues,values.Length);Array.Copy(parts,tailParts,parts.Length);
                if(age>=loop.Meta.Duration)alpha=Sample(loop,loop.Meta.Duration,tailValues,tailParts);
            }
            float next=Sample(loop,(float)phase,values,parts);
            if(weight>=1)return next;
            Blend(tailValues,values,weight);Blend(tailParts,parts,weight);
            return alpha+(next-alpha)*weight;
        }
        internal bool Draw(ActorPose pose,double now,ref int stencilTag){
            Clip clip;if(!Ready || !clips.TryGetValue(pose.Motion,out clip))return false;
            double t=Math.Max(0,now-pose.Start);
            float opacity=Sequence(clip,pose.Loop,t,mesh.Values,mesh.PartAlpha);
            Clip previous;
            float weight=Fade(t,clip.Meta.FadeInTime);
            if(weight<1 && pose.PreviousMotion!=null && clips.TryGetValue(pose.PreviousMotion,out previous)){
                float from=Sequence(previous,pose.PreviousLoop,now-pose.PreviousStart,priorValues,priorParts);
                Blend(priorValues,mesh.Values,weight);Blend(priorParts,mesh.PartAlpha,weight);
                opacity=from+(opacity-from)*weight;
            }
            if(opacity<=.001f)return false;
            mesh.Update();
            mesh.Render(textures,pose.X,pose.Y,pose.Width*mesh.Pixels/mesh.Width,opacity*pose.Alpha,ref stencilTag);
            return true;
        }
        public void Dispose(){
            if(mesh!=null){mesh.Dispose();mesh=null;}
            if(images!=null)foreach(var image in images)if(image!=null)image.Dispose();
            if(textures!=null)for(int i=0;i<uploaded;i++)GL.glDeleteTextures(1,ref textures[i]);
            uploaded=0;
        }
    }

    // Only decoding runs in the worker. Upload and deletion always run with the owning context current.
    internal sealed class LiveCast : IDisposable {
        readonly Dictionary<string,LiveModel> actors=new Dictionary<string,LiveModel>();
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        readonly Queue<KeyValuePair<string,LiveModel>> decoded=new Queue<KeyValuePair<string,LiveModel>>();
        readonly Task loader;
        internal string Failure {get;private set;}
        internal LiveCast(string root,string[] names){
            var token=stop.Token;
            loader=Task.Run(delegate{
                try{
                    var core=Cubism.Local.Value;
                    if(core==null){Failure="未找到兼容的 Live2D Cubism Core";return;}
                    foreach(string id in names){
                        if(token.IsCancellationRequested)return;
                        try{
                            var model=new LiveModel(root,id,core,token);
                            lock(decoded){
                                if(token.IsCancellationRequested){model.Dispose();return;}
                                decoded.Enqueue(new KeyValuePair<string,LiveModel>(id,model));
                            }
                        }catch(OperationCanceledException){return;}
                        catch(Exception ex){Failure=id+" "+ex.Message;}
                    }
                }catch(Exception ex){Failure=ex.Message;}
            });
        }
        internal bool Pending {
            get{lock(decoded)return !loader.IsCompleted || decoded.Count>0 || actors.Values.Any(m=>!m.Ready);}
        }
        internal void Prepare(){
            lock(decoded)while(decoded.Count>0){var pair=decoded.Dequeue();actors.Add(pair.Key,pair.Value);}
            foreach(var model in actors.Values)if(!model.Ready){model.UploadOne();break;}
        }
        internal int Draw(ActorPose[] poses,double now){
            int visible=0,stencilTag=0;LiveModel model;
            for(int i=poses.Length-1;i>=0;i--){
                var p=poses[i];
                if(p.Enabled && p.Model!=null && actors.TryGetValue(p.Model,out model) && model.Draw(p,now,ref stencilTag))visible++;
            }
            return visible;
        }
        public void Dispose(){
            stop.Cancel();
            lock(decoded)while(decoded.Count>0)decoded.Dequeue().Value.Dispose();
            foreach(var model in actors.Values)model.Dispose();
            actors.Clear();stop.Dispose();
        }
    }
}
