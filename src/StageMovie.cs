using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VoltexScope {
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
            internal Matrix M;
            internal float PivotX,PivotY,Z;
            internal Tint Color;
        }
        sealed class Track {
            internal readonly List<Key> Keys=new List<Key>();
            internal Key At(int frame){
                int a=0,b=Keys.Count;
                while(a<b){int mid=(a+b)>>1;if(Keys[mid].Frame<=frame)a=mid+1;else b=mid;}
                return a==0?new Key():Keys[a-1];
            }
        }
        sealed class Clip {
            internal int Length;
            internal Track[] Layers;
            internal Dictionary<string,int> Labels=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        }
        struct Point {internal float X,Y,U,V;}
        sealed class Mesh {internal string Id;internal Point[] Points;internal int[] Indices;internal float L,T,R,B;}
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
            int frame=0;
            for(int t=0;t<count;t++){
                while(frame+1<clip.Length && (data.I(frames+4*(frame+1))&0xfffff)<=t)frame++;
                data.Require(ptr,4);uint tag=(uint)data.I(ptr);int n=(int)(tag&0x3fffff),kind=(int)(tag>>22);
                ptr+=4;data.Require(ptr,n);
                if(kind==121 && n>=4){
                    int offset=(data.U(ptr)&1)==0?4:data.I(ptr+4);
                    if(offset>=4 && offset<=n-24)clips[data.U(ptr+2)]=ReadClip(archive,data,ptr+offset,strings,size,level+1);
                }else if(kind==132 && n>=4){
                    int id=data.U(ptr+2);
                    if(--shapeBudget<0)throw new InvalidDataException();
                    var mesh=ReadMesh(archive.StageFile("geo",name+"_shape"+id,1<<20));
                    if(mesh!=null)shapes[id]=mesh;
                }else if((kind==127 && n>=8) || (kind==128 && n>=4)){
                    int depth=data.U(ptr+(kind==127?4:2));Track layer;
                    if(!layers.TryGetValue(depth,out layer))layers.Add(depth,layer=new Track());
                    int last=layer.Keys.Count-1;
                    var key=kind==128?new Key():Place(data,ptr,n,frame,last<0?new Key():layer.Keys[last]);
                    key.Frame=frame;
                    if(last>=0 && layer.Keys[last].Frame==frame)layer.Keys[last]=key;else layer.Keys.Add(key);
                }
                ptr+=(n+3)&~3;
            }
            clip.Layers=layers.Values.ToArray();
            return clip;
        }
        static Key Place(Data b,int start,int length,int frame,Key previous){
            uint f=(uint)b.I(start);int p=start+8,end=start+length;
            var k=(f&1)==0?new Key{M=Matrix.Identity,Color=Tint.White,Born=frame}:previous;
            uint extended=0;
            if((f&0x80000000)!=0){extended=(uint)b.I(p);p+=4;}
            if((f&2)!=0){k.Source=b.U(p);p+=2;}
            if((f&16)!=0)p+=2;
            if((f&32)!=0)p+=2;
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
            return mesh;
        }
        internal int Segment(string label,double elapsed){
            int start=Label(label);if(start<0)start=0;
            int stop=root.Length,loop=-1;
            foreach(var kv in root.Labels){
                if(kv.Value<=start)continue;
                if(!kv.Key.EndsWith("_end",StringComparison.Ordinal) && kv.Key!="loopend" &&
                   (kv.Key.StartsWith("loop",StringComparison.Ordinal) || kv.Key.EndsWith("_loop",StringComparison.Ordinal))){
                    if(loop<0 || loop>kv.Value)loop=kv.Value;
                }else if(kv.Value<stop)stop=kv.Value;
            }
            int tick=(int)(Math.Max(0,elapsed)*Rate);
            if(start+tick<stop)return start+tick;
            if(label.StartsWith("loop",StringComparison.Ordinal) || label.EndsWith("_loop",StringComparison.Ordinal))loop=start;
            if(loop>=start && loop<stop)return loop+(tick-(loop-start))%(stop-loop);
            if(start==0 && stop==root.Length)return tick%stop;
            return stop-1;
        }
        internal int Draw(StageImages images,int frame,float opacity,int age=0,float x=540,float y=960,float scale=1){
            if(opacity<=0)return 0;
            float zoom=1080f/Width*scale;
            var parent=new Matrix{A=zoom,D=zoom,X=x-Width*zoom*.5f,Y=y-Height*zoom*.5f};
            int budget=5500,drawn=0;
            Paint(images,root,frame,age,parent,new Tint{R=1,G=1,B=1,A=opacity},0,0,ref budget,ref drawn);
            GL.glBlendFunc(GL.SRC_ALPHA,GL.ONE_MINUS_SRC_ALPHA);GL.glColor4f(1,1,1,1);
            return drawn;
        }
        void Paint(StageImages images,Clip clip,int tick,int age,Matrix parent,Tint color,int mode,int level,ref int budget,ref int drawn){
            if(level>=24 || budget<=0)return;
            int frame=tick%clip.Length;
            foreach(Track layer in clip.Layers){
                if(--budget<0)break;
                var k=layer.At(frame);if(k.Source==0 || k.Color.A<.001f)continue;
                var m=parent.Child(k.M,k.PivotX,k.PivotY,k.Z);
                var tint=color.With(k.Color);
                int blend=k.Blend>1?k.Blend:mode;
                Clip child;Mesh mesh;
                if(clips.TryGetValue(k.Source,out child)){
                    // A held parent frame must not freeze a looping child (stars, spotlights, flower petals).
                    int childAge=k.Born==0?age:frame-k.Born;
                    Paint(images,child,childAge,childAge,m,tint,blend,level+1,ref budget,ref drawn);
                }
                else if(shapes.TryGetValue(k.Source,out mesh)){
                    float cx=(mesh.L+mesh.R)*.5f,cy=(mesh.T+mesh.B)*.5f;
                    float x=cx*m.A+cy*m.C+m.X,y=cx*m.B+cy*m.D+m.Y;
                    if(m.ZX==0 && m.ZY==0 && m.Z==0 && (Math.Abs(x-540)>541+Math.Abs(m.A)*(mesh.R-mesh.L)*.5f+Math.Abs(m.C)*(mesh.B-mesh.T)*.5f ||
                       Math.Abs(y-960)>961+Math.Abs(m.B)*(mesh.R-mesh.L)*.5f+Math.Abs(m.D)*(mesh.B-mesh.T)*.5f))continue;
                    var tex=images.Get(mesh.Id);if(tex==null)continue;
                    float u=Math.Min(.25f,1f/tex.W),v=Math.Min(.25f,1f/tex.H);
                    GL.glEnable(GL.TEXTURE_2D);GL.glBindTexture(GL.TEXTURE_2D,tex.Id);
                    GL.glBlendFunc(GL.SRC_ALPHA,blend==8 || blend==9?GL.ONE:GL.ONE_MINUS_SRC_ALPHA);
                    GL.glColor4f(tint.R,tint.G,tint.B,tint.A);GL.glBegin(4);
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
