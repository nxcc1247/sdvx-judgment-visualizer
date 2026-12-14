using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VoltexScope {
    // A frame number and the elapsed time of its display list are different clocks. Rewinding
    // a playhead to a label must not restart every already-visible child on the stage.
    internal struct StageCursor {
        internal int Frame,Elapsed,Start,LoopFrom,LoopEnd;
        internal int ChildAge(int born){
            // Jumping into a labelled scene must also seek children placed earlier on that
            // timeline. For example, the blue cut is placed at 60 but revealed at 163.
            if(born<LoopFrom || born<=Start)return Math.Max(0,Elapsed+Start-born);
            return Frame-born;
        }
        internal int SharedFrame(int age,bool tiedToParent){
            // A frame strip spanning the full parent timeline (for instance the ball in 666)
            // follows that parent's rewind. Independent emitters keep their own clock.
            return tiedToParent && LoopFrom==0?Frame:age;
        }
        internal float RestartOpacity(float previous,float current,int ramp){
            if(LoopFrom<0 || LoopEnd-LoopFrom<=2*ramp || previous>.025f || current<.25f)return current;
            int step=Frame-LoopFrom;
            if(step<0 || step>=ramp)return current;
            // Only restart an individual transparent emitter. Never blend scenes or delay a cue.
            float u=(step+1f)/(ramp+1f);
            return previous+(current-previous)*u*u*(3-2*u);
        }
    }
    internal sealed class StageClock {
        struct Marker {internal int At,To;}
        readonly List<Marker> marks=new List<Marker>();
        internal bool HasMarkers {get{return marks.Count!=0;}}
        // This small whitelist describes timeline metadata, not a general action interpreter.
        internal void Add(int at,int to){
            if(at<0 || to<0 || to>at || marks.Count>0 && at<=marks[marks.Count-1].At)return;
            marks.Add(new Marker{At=at,To=to});
        }
        internal StageCursor Position(int start,int age,int length,int fallbackLoop=-1,int limit=0){
            var cursor=new StageCursor{Start=start,Elapsed=age,LoopFrom=-1};
            int entry=start,remaining=age;
            // An exit can return to an earlier idle segment, which has its own loop or stop.
            for(int pass=0;pass<8;pass++){
                int a=0,b=marks.Count;
                while(a<b){int m=(a+b)/2;if(marks[m].At<entry)a=m+1;else b=m;}
                if(a==marks.Count)break;
                var mark=marks[a];
                if(remaining<mark.At-entry){cursor.Frame=entry+remaining;return cursor;}
                remaining-=mark.At-entry;
                if(mark.To==mark.At){
                    cursor.Frame=mark.At;cursor.LoopFrom=mark.At+1;return cursor;
                }
                if(mark.To<entry){
                    entry=mark.To;cursor.Start=entry;cursor.Elapsed=remaining;
                    continue;
                }
                cursor.LoopFrom=mark.To;cursor.LoopEnd=mark.At;
                cursor.Frame=mark.To+remaining%(mark.At-mark.To);
                return cursor;
            }
            int end=limit>entry?Math.Min(length,limit):length;
            if(remaining<end-entry)cursor.Frame=entry+remaining;
            else if(fallbackLoop>=entry && fallbackLoop<end){
                cursor.Frame=fallbackLoop+(remaining-(fallbackLoop-entry))%(end-fallbackLoop);
                cursor.LoopFrom=fallbackLoop;cursor.LoopEnd=end;
            }else{
                // A one-shot without an explicit loop holds its final pose. A child can still run.
                cursor.Frame=end-1;cursor.LoopFrom=end;
            }
            return cursor;
        }
    }

    // Read the big-endian AP2 display lists and GE2D meshes in an installed stage. This is a
    // data-only player: actions, event handlers, external imports and file paths are never executed.
    // Format references and the supported subset are described in docs/开发与验证.md.
    internal sealed class StageMovie {
        sealed class Data {
            internal readonly byte[] Bytes;
            internal Data(byte[] bytes){if(bytes==null)throw new InvalidDataException();Bytes=bytes;}
            internal int U(int p){return Bytes[p]<<8|Bytes[p+1];}
            internal int I(int p){return U(p)<<16|U(p+2);}
            internal float Fixed(int p){return I(p)/1024f;}
            internal float Pixel(int p){return I(p)/20f;}
            internal float Short(int p){return (short)U(p)/32768f;}
            internal float Float(int p){
                int bits=I(p);return new FloatBits{Integer=bits}.Real;
            }
            internal void Require(int p,int length){
                if(p<0 || length<0 || p>Bytes.Length-length)throw new InvalidDataException("AP2 record out of bounds");
            }
        }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        struct FloatBits {
            [System.Runtime.InteropServices.FieldOffset(0)]internal int Integer;
            [System.Runtime.InteropServices.FieldOffset(0)]internal float Real;
        }
        struct Matrix {
            internal float A,B,C,D,X,Y,ZX,ZY,Z;
            internal static Matrix Identity {get{return new Matrix{A=1,D=1};}}
            internal Matrix Child(Matrix m,float ox,float oy,float z){
                float x=m.X-ox*m.A-oy*m.C,y=m.Y-ox*m.B-oy*m.D;
                return new Matrix{A=A*m.A+C*m.B,B=B*m.A+D*m.B,C=A*m.C+C*m.D,D=B*m.C+D*m.D,
                    X=X+A*x+C*y,Y=Y+B*x+D*y,
                    ZX=ZX*m.A+ZY*m.B+m.ZX,ZY=ZX*m.C+ZY*m.D+m.ZY,
                    Z=Z+ZX*x+ZY*y+z-ox*m.ZX-oy*m.ZY};
            }
        }
        struct Tint {
            internal float R,G,B,A;
            internal static Tint White {get{return new Tint{R=1,G=1,B=1,A=1};}}
            internal Tint With(Tint c){
                return new Tint{R=R*c.R,G=G*c.G,B=B*c.B,A=A*c.A};
            }
        }
        struct Key {
            internal int Frame,Born,Source,Blend;
            internal Instance Instance;
            internal Matrix M;
            internal float PivotX,PivotY,Z;
            internal Tint Color;
        }
        sealed class Instance {
            internal string Name;
            internal StageChannel Channel;
        }
        sealed class Track {
            internal readonly List<Key> Keys=new List<Key>();
            internal int Offset;
            internal Key At(int frame){
                int a=0,b=Keys.Count;
                while(a<b){int mid=(a+b)>>1;if(Keys[mid].Frame<=frame)a=mid+1;else b=mid;}
                return a==0?new Key():Keys[a-1];
            }
        }
        sealed class Clip {
            internal int Length;
            internal Track[] Layers;
            internal readonly StageClock Clock=new StageClock();
            internal Dictionary<string,int> Labels=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        }
        struct Point {internal float X,Y,U,V;}
        sealed class Mesh {internal string Id,Premultiplied;internal Point[] Points;internal int[] Indices;internal float L,T,R,B;}
        readonly Dictionary<int,Mesh> shapes=new Dictionary<int,Mesh>();
        readonly Dictionary<int,Clip> clips=new Dictionary<int,Clip>();
        readonly string pack,name;
        readonly Clip root;
        internal readonly int Width,Height;
        internal readonly double Rate;
        int recordBudget=660000;
        int shapeBudget=8192;
        internal IEnumerable<string> Textures {get{return shapes.Values.Select(s=>s.Id).Distinct();}}
        internal int Frames {get{return root.Length;}}
        internal int Label(string key){int frame;return root.Labels.TryGetValue(key,out frame)?frame:-1;}
        internal bool Has(string key){return root.Labels.ContainsKey(key);}
        internal StageMovie(IfsArchive archive,string pack,string name){
            this.pack=pack;this.name=name;
            var data=new Data(archive.StageFile("afp",name,16<<20));
            data.Require(0,60);
            if(((uint)data.I(0)>>8)!=0xc1d0b2 || data.I(4)!=data.Bytes.Length)throw new InvalidDataException("Unsupported AP2 header");
            Width=data.U(18)-data.U(16);Height=data.U(22)-data.U(20);
            Rate=(data.I(12)&2)!=0?data.Fixed(24):data.Float(24);
            if(!(Rate>=1 && Rate<=240) || Width<=0 || Height<=0)throw new InvalidDataException();
            int strings=data.I(48),size=data.I(52);data.Require(strings,size);
            for(int j=0;j<size;j++)data.Bytes[strings+j]=unchecked((byte)(data.Bytes[strings+j]-128-j));
            root=ReadClip(archive,data,data.I(36),strings,size,0);
        }
        Clip ReadClip(IfsArchive archive,Data data,int start,int strings,int size,int level){
            if(level>32)throw new InvalidDataException();
            data.Require(start,24);
            var clip=new Clip{Length=data.I(start+4)};
            int labels=data.U(start+2),count=data.I(start+8),names=start+data.I(start+12),
                frames=start+data.I(start+16),ptr=start+data.I(start+20);
            if(clip.Length==0 && count==0){clip.Length=1;clip.Layers=new Track[0];return clip;}
            if(clip.Length<1 || clip.Length>120000 || count<0 || count>recordBudget || labels>4096)throw new InvalidDataException("Invalid AP2 clip counts: "+clip.Length+"/"+count+"/"+recordBudget);
            recordBudget-=count;
            data.Require(frames,4*clip.Length);data.Require(names,4*labels);
            for(int j=0;j<labels;j++){
                int at=data.U(names+j*4),off=data.U(names+j*4+2);
                if(off>=size || at>=clip.Length)continue;
                int end=Array.IndexOf(data.Bytes,(byte)0,strings+off,Math.Min(128,size-off));
                if(end>strings+off)clip.Labels[Encoding.ASCII.GetString(data.Bytes,strings+off,end-strings-off)]=at;
            }
            var layers=new SortedDictionary<int,Track>();
            Dictionary<int,int> offsets=null;
            int frame=0;
            for(int t=0;t<count;t++){
                while(frame+1<clip.Length && (data.I(frames+4*(frame+1))&0xfffff)<=t)frame++;
                data.Require(ptr,4);uint tag=(uint)data.I(ptr);int n=(int)(tag&0x3fffff),kind=(int)(tag>>22);
                ptr+=4;data.Require(ptr,n);
                if(kind==121 && n>=4){
                    int offset=(data.U(ptr)&1)==0?4:data.I(ptr+4);
                    if(offset>=4 && offset<=n-24)clips[data.U(ptr+2)]=ReadClip(archive,data,ptr+offset,strings,size,level+1);
                }else if(kind==122 && n>=4){
                    // A constant local gotoAndPlay/gotoAndStop, or an explicit stop at this frame.
                    // Restrict destinations to labels in this same clip. Ignore all other actions.
                    if(n==20 && (uint)data.I(ptr)==0xff004303 && data.U(ptr+4)==0x0c37){
                        clip.Clock.Add(frame,frame);
                    }else if((n==24 || n==44) && (uint)data.I(ptr)==0xff010001){
                        int off=data.U(ptr+4);
                        if(off<size){
                            int end=Array.IndexOf(data.Bytes,(byte)0,strings+off,Math.Min(128,size-off));
                            string target=end>strings+off?Encoding.ASCII.GetString(data.Bytes,strings+off,end-strings-off):"";
                            int dest;
                            if(n==24 && data.I(ptr+6)==0x43040800 && data.I(ptr+10)==0x0c370213 &&
                                clip.Labels.TryGetValue(target,out dest)){
                                clip.Clock.Add(frame,dest);
                            }else if(n==44 && target=="frameOffset" && frame==0 && data.U(ptr+6)==0x4305 &&
                                data.Bytes[ptr+8]==0x37 && data.U(ptr+10)==0x3701 && data.Bytes[ptr+12]==7){
                                // Exported particle trains stagger repeated instances by display depth.
                                int depth=data.I(ptr+13)+0x4000;
                                if(depth>=0 && depth<=65535){
                                    if(offsets==null)offsets=new Dictionary<int,int>();
                                    offsets[depth]=Math.Max(0,(int)data.Bytes[ptr+9]-1);
                                }
                            }
                        }
                    }
                }else if(kind==132 && n>=4){
                    int id=data.U(ptr+2);
                    if(--shapeBudget<0)throw new InvalidDataException();
                    var mesh=ReadMesh(archive.StageFile("geo",name+"_shape"+id,1<<20));
                    if(mesh!=null)shapes[id]=mesh;
                }else if((kind==127 && n>=8) || (kind==128 && n>=4)){
                    int depth=data.U(ptr+(kind==127?4:2));Track layer;
                    if(!layers.TryGetValue(depth,out layer))layers.Add(depth,layer=new Track());
                    int last=layer.Keys.Count-1;
                    var key=kind==128?new Key():Place(data,ptr,n,frame,last<0?new Key():layer.Keys[last],strings,size);
                    key.Frame=frame;
                    if(last>=0 && layer.Keys[last].Frame==frame)layer.Keys[last]=key;else layer.Keys.Add(key);
                }
                ptr+=(n+3)&~3;
            }
            if(offsets!=null)foreach(var offset in offsets){
                Track layer;if(layers.TryGetValue(offset.Key,out layer))layer.Offset=offset.Value;
            }
            clip.Layers=layers.Values.ToArray();
            return clip;
        }
        static Key Place(Data b,int start,int length,int frame,Key previous,int strings,int size){
            uint f=(uint)b.I(start);int p=start+8,end=start+length;
            var k=(f&1)==0?new Key{M=Matrix.Identity,Color=Tint.White,Born=frame}:previous;
            uint extended=0;
            if((f&0x80000000)!=0){extended=(uint)b.I(p);p+=4;}
            if((f&2)!=0){k.Source=b.U(p);p+=2;}
            if((f&16)!=0)p+=2;
            if((f&32)!=0){
                if(p+2>end)return previous;
                int off=b.U(p);p+=2;k.Instance=null;
                int endName=off<size?Array.IndexOf(b.Bytes,(byte)0,strings+off,Math.Min(128,size-off)):-1;
                if(endName>strings+off){
                    string instance=Encoding.ASCII.GetString(b.Bytes,strings+off,endName-strings-off);
                    if(instance.StartsWith("usr_",StringComparison.Ordinal) || instance.EndsWith("_usr",StringComparison.Ordinal))
                        k.Instance=new Instance{Name=instance};
                }
            }
            if((f&64)!=0)p+=2;
            if((f&0x20000)!=0)k.Blend=b.Bytes[p++];
            p=(p+3)&~3;
            // A new planar transform resets X/Y. A standalone 3-D orientation key changes only its axes.
            if((f&4)!=0)k.M=Matrix.Identity;
            if((f&256)!=0){k.M.A=b.Fixed(p);k.M.D=b.Fixed(p+4);p+=8;}
            if((f&512)!=0){k.M.B=b.Fixed(p);k.M.C=b.Fixed(p+4);p+=8;}
            if((f&1024)!=0){k.M.X=b.Pixel(p);k.M.Y=b.Pixel(p+4);p+=8;}
            if((f&8)!=0)k.Color=Tint.White;
            if((f&2048)!=0){
                k.Color=new Tint{R=(short)b.U(p)/255f,G=(short)b.U(p+2)/255f,B=(short)b.U(p+4)/255f,A=(short)b.U(p+6)/255f};p+=8;
            }
            if((f&4096)!=0)p+=8;
            if((f&8192)!=0){
                uint rgba=(uint)b.I(p);p+=4;
                k.Color=new Tint{R=(rgba>>24)/255f,G=((rgba>>16)&255)/255f,B=((rgba>>8)&255)/255f,A=(rgba&255)/255f};
            }
            if((f&16384)!=0)p+=4;
            if((f&128)!=0){int n=b.I(p+4);if(n<8 || n>end-p)return previous;p+=n;}
            if((f&65536)!=0)p+=b.U(p+2);
            if((f&0x1000000)!=0){k.PivotX=b.Pixel(p);k.PivotY=b.Pixel(p+4);p+=8;}
            if((extended&2)!=0)p+=4; // pivot Z precedes the optional short scale, rotation and depth
            if((f&0x2000000)!=0){k.PivotX=0;k.PivotY=0;}
            if((f&0x40000)!=0 && p+4<=end){k.M.A=b.Short(p);k.M.D=b.Short(p+2);p+=4;}
            if((f&0x80000)!=0 && p+4<=end){k.M.B=b.Short(p);k.M.C=b.Short(p+2);p+=4;}
            if((f&0x100000)!=0)p+=4;
            if((f&0x8000000)!=0){k.Z=b.Pixel(p);p+=4;}
            if((f&0x10000000)!=0 && p+36<=end){
                k.M.A=b.Fixed(p);k.M.B=b.Fixed(p+4);k.M.C=b.Fixed(p+12);k.M.D=b.Fixed(p+16);
                k.M.ZX=b.Fixed(p+8);k.M.ZY=b.Fixed(p+20);
            }
            return k;
        }
        // GE2D stores UVs in atlas coordinates. Each stand-alone IFS texture has a narrow padding border.
        Mesh ReadMesh(byte[] bytes){
            if(bytes==null || bytes.Length<68)return null;
            var b=new Data(bytes);
            if(b.I(0)!=0x47453244 || b.U(26)==0 || b.U(28)==0)return null;
            int count=b.U(20),vertices=b.I(32),uv=b.I(36),names=b.I(44),draw=b.I(48);
            if(count<3 || count>4096 || b.U(22)!=count)return null;
            b.Require(draw,16);b.Require(vertices,count*8);b.Require(uv,count*8);
            int index=b.Bytes[draw+2];if(index>=b.U(26) || b.Bytes[draw]!=4)return null;
            int off=b.I(names+index*4);b.Require(off,1);
            int end=Array.IndexOf(bytes,(byte)0,off,Math.Min(160,bytes.Length-off));if(end<=off)return null;
            string texture=Encoding.ASCII.GetString(bytes,off,end-off);
            int n=b.U(draw+4),idx=b.I(draw+12);b.Require(idx,2*n);
            if(n<3 || n>16384 || texture.IndexOfAny(new[]{'/', '\\',':'})>=0)return null;
            var mesh=new Mesh{Id="game_bg/gmbg_"+pack+":"+texture,Points=new Point[count],Indices=new int[n],
                L=float.MaxValue,T=float.MaxValue,R=float.MinValue,B=float.MinValue};
            float minU=float.MaxValue,minV=float.MaxValue,maxU=float.MinValue,maxV=float.MinValue;
            for(int i=0;i<count;i++){
                var a=new Point{X=b.Float(vertices+i*8),Y=b.Float(vertices+i*8+4),U=b.Float(uv+i*8),V=b.Float(uv+i*8+4)};
                if(!(Math.Abs(a.X)<1e5 && Math.Abs(a.Y)<1e5 && Math.Abs(a.U)<1e4 && Math.Abs(a.V)<1e4))return null;
                mesh.Points[i]=a;
                minU=Math.Min(minU,a.U);minV=Math.Min(minV,a.V);maxU=Math.Max(maxU,a.U);maxV=Math.Max(maxV,a.V);
                mesh.L=Math.Min(mesh.L,a.X);mesh.R=Math.Max(mesh.R,a.X);mesh.T=Math.Min(mesh.T,a.Y);mesh.B=Math.Max(mesh.B,a.Y);
            }
            if(maxU<=minU || maxV<=minV)return null;
            for(int i=0;i<count;i++){var a=mesh.Points[i];a.U=(a.U-minU)/(maxU-minU);a.V=(a.V-minV)/(maxV-minV);mesh.Points[i]=a;}
            for(int i=0;i<n;i++){int v=b.U(idx+i*2);if(v>=count)return null;mesh.Indices[i]=v;}
            mesh.Premultiplied="~"+mesh.Id;
            return mesh;
        }
        static HashSet<string> Entries(Clip clip){
            return new HashSet<string>(clip.Labels.Keys.Where(k=>k.StartsWith("in",StringComparison.OrdinalIgnoreCase) &&
                k.Skip(2).All(c=>c>='0' && c<='9')),StringComparer.OrdinalIgnoreCase);
        }
        internal string Name {get{return name;}}
        internal HashSet<string> EntryLabels {get{return Entries(root);}}
        // Resolve each segment in its own parent. A name can occur in multiple
        // unrelated branches, and unnamed wrappers are not part of an AFP path.
        bool Locate(string path,out Clip clip,out Instance instance){
            clip=root;instance=null;
            if(path.Length==0)return true;
            foreach(string segment in path.Split('/')){
                var seen=new HashSet<Clip>{clip};
                var pending=new Stack<Clip>();pending.Push(clip);
                instance=null;
                while(pending.Count>0){
                    foreach(var layer in pending.Pop().Layers)foreach(var key in layer.Keys){
                        Clip child;
                        if(!clips.TryGetValue(key.Source,out child))continue;
                        if(key.Instance==null){
                            if(seen.Add(child))pending.Push(child);
                        }else if(key.Instance.Name==segment){
                            if(instance!=null && (instance!=key.Instance || clip!=child))return false;
                            instance=key.Instance;clip=child;
                        }
                    }
                }
                if(instance==null)return false;
            }
            return true;
        }
        internal bool Match(StageBindings.Export export){
            foreach(var row in export.Rows){
                Clip clip;Instance target;
                if(!Locate(row.Path,out clip,out target))return false;
                if(!Supports(clip,row.Labels))return false;
                if(row.Pair!=null && (!Locate(row.Pair,out clip,out target) || !Supports(clip,row.Labels)))return false;
            }
            return true;
        }
        static bool Supports(Clip clip,string[] labels){
            foreach(var label in labels){
                if(label==null || clip.Labels.ContainsKey(label))continue;
                int frame;
                if(label!="in" || !clip.Labels.TryGetValue("in1",out frame) || frame!=0)return false;
            }
            return true;
        }
        internal void BindPath(StageChannel channel){
            Clip clip;Instance target;
            if(!Locate(channel.Path,out clip,out target))throw new InvalidDataException("Missing stage instance");
            channel.Target=target==null?name:target.Name;
            if(target!=null)target.Channel=channel;
            if(channel.Pair!=null && Locate(channel.Pair,out clip,out target) && target!=null)target.Channel=channel;
        }
        internal void BindInstances(StageChannel[] channels){
            if(channels.Length==0)return;
            // Follow placements from the master. The export also contains unused copies
            // of entire subtrees. Counting those would make every label set ambiguous.
            var targets=new Dictionary<Instance,HashSet<string>>();
            var seen=new HashSet<Clip>{root};
            var pending=new Stack<Clip>();pending.Push(root);
            while(pending.Count>0){
                var clip=pending.Pop();
                foreach(var layer in clip.Layers)foreach(var key in layer.Keys){
                    Clip child;
                    if(!clips.TryGetValue(key.Source,out child))continue;
                    if(seen.Add(child))pending.Push(child);
                    if(key.Instance!=null && !targets.ContainsKey(key.Instance))targets.Add(key.Instance,Entries(child));
                }
            }
            // Prefer complete signatures. Some difficulties use only a subset of a
            // movie's labels. Leave ties on their authored clocks instead of guessing.
            foreach(bool exact in new[]{true,false})
                StageChannel.Bind(channels,targets,t=>t.Name,(t,c)=>t.Channel=c,exact);
        }
        internal StageCursor Segment(string label,double elapsed){return Segment(root,label,elapsed);}
        StageCursor Segment(Clip clip,string label,double elapsed){
            int start;if(!clip.Labels.TryGetValue(label,out start))start=0;
            int stop=clip.Length,loop=-1;
            foreach(var kv in clip.Labels){
                if(kv.Value<=start)continue;
                if(!kv.Key.EndsWith("_end",StringComparison.Ordinal) && kv.Key!="loopend" &&
                   (kv.Key.StartsWith("loop",StringComparison.Ordinal) || kv.Key.EndsWith("_loop",StringComparison.Ordinal))){
                    if(loop<0 || loop>kv.Value)loop=kv.Value;
                }else if(kv.Value<stop)stop=kv.Value;
            }
            int tick=(int)Math.Floor(Math.Max(0,elapsed)*Rate+1e-7);
            if(label.StartsWith("loop",StringComparison.Ordinal) || label.EndsWith("_loop",StringComparison.Ordinal))loop=start;
            return clip.Clock.Position(start,tick,clip.Length,loop,stop);
        }
        internal int Draw(StageImages images,StageCursor cursor,float opacity,int age,double now,float x=540,float y=960,float scale=1){
            if(opacity<=0)return 0;
            float zoom=1080f/Width*scale;
            var parent=new Matrix{A=zoom,D=zoom,X=x-Width*zoom*.5f,Y=y-Height*zoom*.5f};
            int budget=5500,drawn=0;
            Paint(images,root,cursor,age,now,parent,new Tint{R=1,G=1,B=1,A=opacity},0,0,ref budget,ref drawn);
            GL.glBlendFunc(GL.SRC_ALPHA,GL.ONE_MINUS_SRC_ALPHA);GL.glColor4f(1,1,1,1);
            return drawn;
        }
        void Paint(StageImages images,Clip clip,StageCursor cursor,int age,double now,Matrix parent,Tint color,int mode,int level,ref int budget,ref int drawn){
            if(level>=24 || budget<=0)return;
            int frame=cursor.Frame;
            int ramp=Math.Max(2,(int)Math.Round(Rate*.083));
            bool restart=cursor.LoopEnd>cursor.LoopFrom && frame-cursor.LoopFrom<ramp;
            foreach(Track layer in clip.Layers){
                if(--budget<0)break;
                var k=layer.At(frame);if(k.Source==0 || k.Color.A<.001f)continue;
                if(restart && k.Color.A>=.25f){
                    var end=layer.At(cursor.LoopEnd-1);
                    if(end.Source==k.Source && end.Born==k.Born)k.Color.A=cursor.RestartOpacity(end.Color.A,k.Color.A,ramp);
                }
                var m=parent.Child(k.M,k.PivotX,k.PivotY,k.Z);
                var tint=color.With(k.Color);
                int blend=k.Blend>1?k.Blend:mode;
                Clip child;Mesh mesh;
                if(clips.TryGetValue(k.Source,out child)){
                    bool tied=level>0 && child.Length==clip.Length && !child.Clock.HasMarkers && child.Labels.Count==0;
                    int childAge=(k.Born==0?cursor.SharedFrame(age,tied):cursor.ChildAge(k.Born))+layer.Offset;
                    StageCursor sub;StageCue point;
                    if(k.Instance!=null && k.Instance.Channel!=null && k.Instance.Channel.At(now,out point)){
                        sub=Segment(child,point.Channel,now-point.Time);
                    }else{
                        int loop;if(!child.Labels.TryGetValue("loop",out loop))loop=-1;
                        sub=child.Clock.Position(0,childAge,child.Length,loop);
                    }
                    Paint(images,child,sub,childAge,now,m,tint,blend,level+1,ref budget,ref drawn);
                }
                else if(shapes.TryGetValue(k.Source,out mesh)){
                    float cx=(mesh.L+mesh.R)*.5f,cy=(mesh.T+mesh.B)*.5f;
                    float x=cx*m.A+cy*m.C+m.X,y=cx*m.B+cy*m.D+m.Y;
                    if(m.ZX==0 && m.ZY==0 && m.Z==0 && (Math.Abs(x-540)>541+Math.Abs(m.A)*(mesh.R-mesh.L)*.5f+Math.Abs(m.C)*(mesh.B-mesh.T)*.5f ||
                       Math.Abs(y-960)>961+Math.Abs(m.B)*(mesh.R-mesh.L)*.5f+Math.Abs(m.D)*(mesh.B-mesh.T)*.5f))continue;
                    var tex=images.Get(blend==3 || blend==4?mesh.Premultiplied:mesh.Id);if(tex==null)continue;
                    float u=Math.Min(.25f,1f/tex.W),v=Math.Min(.25f,1f/tex.H);
                    GL.glEnable(GL.TEXTURE_2D);GL.glBindTexture(GL.TEXTURE_2D,tex.Id);
                    if(blend==3 || blend==4){
                        // Multiplying a transparent red tint must preserve the stage behind it.
                        // Use premultiplied RGB for both multiply and screen, including parent opacity.
                        if(blend==3)GL.glBlendFunc(0x0306,GL.ONE_MINUS_SRC_ALPHA); // DST_COLOR
                        else GL.glBlendFunc(GL.ONE,0x0301); // ONE_MINUS_SRC_COLOR
                        GL.glColor4f(tint.R*tint.A,tint.G*tint.A,tint.B*tint.A,tint.A);
                    }else{
                        GL.glBlendFunc(GL.SRC_ALPHA,blend==8 || blend==9?GL.ONE:GL.ONE_MINUS_SRC_ALPHA);
                        GL.glColor4f(tint.R,tint.G,tint.B,tint.A);
                    }
                    GL.glBegin(4);
                    foreach(int index in mesh.Indices){
                        var a=mesh.Points[index];GL.glTexCoord2f(u+a.U*(1-2*u),v+a.V*(1-2*v));
                        float z=(m.Z+m.ZX*a.X+m.ZY*a.Y)/1500f;
                        GL.glVertex4f(a.X*m.A+a.Y*m.C+m.X+540*z,a.X*m.B+a.Y*m.D+m.Y+960*z,0,1+z);
                    }
                    GL.glEnd();drawn++;
                }
            }
        }
    }
}
