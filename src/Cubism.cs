using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace VoltexScope {
    // Optional local Core. Never resolve a DLL relative to the chart, game assets or working directory.
    internal sealed class Cubism {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr module,string name);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
        internal delegate int Version();
        internal delegate int Check(IntPtr data,int bytes);
        internal delegate IntPtr Revive(IntPtr data,int bytes);
        internal delegate IntPtr Initialize(IntPtr moc,IntPtr memory,int bytes);
        internal delegate int Count(IntPtr model);
        internal delegate IntPtr Get(IntPtr model);
        internal delegate void Canvas(IntPtr model,[Out] float[] size,[Out] float[] origin,out float pixels);
        internal delegate void Update(IntPtr model);
        internal readonly Check Consistent;
        internal readonly Revive Open;
        internal readonly Initialize Init;
        internal readonly Canvas ReadCanvas;
        internal readonly Update Evaluate;
        internal readonly Count Size,Parameters,Parts,Drawables;
        internal readonly Get ParameterIds,Defaults,Minimum,Maximum,Values,PartIds,PartOpacities,VertexPositions,VertexUvs,Indices,
            IndexCounts,TextureIndices,ConstantFlags,RenderOrders,Opacities,MaskCounts,Masks;
        readonly IntPtr library;
        T Bind<T>(string name) where T:class{
            IntPtr proc=GetProcAddress(library,"csm"+name);
            if(proc==IntPtr.Zero)throw new EntryPointNotFoundException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(proc,typeof(T));
        }
        Cubism(IntPtr module){
            library=module;
            if(Bind<Version>("GetLatestMocVersion")()<3)throw new NotSupportedException();
            Consistent=Bind<Check>("HasMocConsistency");Open=Bind<Revive>("ReviveMocInPlace");
            Size=Bind<Count>("GetSizeofModel");Init=Bind<Initialize>("InitializeModelInPlace");
            ReadCanvas=Bind<Canvas>("ReadCanvasInfo");Evaluate=Bind<Update>("UpdateModel");
            Parameters=Bind<Count>("GetParameterCount");Parts=Bind<Count>("GetPartCount");Drawables=Bind<Count>("GetDrawableCount");
            ParameterIds=Bind<Get>("GetParameterIds");Defaults=Bind<Get>("GetParameterDefaultValues");Values=Bind<Get>("GetParameterValues");
            Minimum=Bind<Get>("GetParameterMinimumValues");Maximum=Bind<Get>("GetParameterMaximumValues");
            PartIds=Bind<Get>("GetPartIds");PartOpacities=Bind<Get>("GetPartOpacities");
            VertexPositions=Bind<Get>("GetDrawableVertexPositions");VertexUvs=Bind<Get>("GetDrawableVertexUvs");
            Indices=Bind<Get>("GetDrawableIndices");IndexCounts=Bind<Get>("GetDrawableIndexCounts");
            TextureIndices=Bind<Get>("GetDrawableTextureIndices");ConstantFlags=Bind<Get>("GetDrawableConstantFlags");
            RenderOrders=Bind<Get>("GetDrawableRenderOrders");Opacities=Bind<Get>("GetDrawableOpacities");
            MaskCounts=Bind<Get>("GetDrawableMaskCounts");Masks=Bind<Get>("GetDrawableMasks");
        }
        internal static readonly Lazy<Cubism> Local=new Lazy<Cubism>(Find);
        static Cubism Find(){
            if(!Environment.Is64BitProcess)return null;
            string installed=null;
            try{
                var app=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 1325860",
                    "InstallLocation",null) as string;
                if(!string.IsNullOrEmpty(app))installed=Path.Combine(app,@"VTube Studio_Data\Plugins\x86_64\Live2DCubismCore.dll");
            }catch(System.Security.SecurityException){}catch(IOException){}catch(UnauthorizedAccessException){}
            string configured=Environment.GetEnvironmentVariable("VOLTEX_CUBISM_CORE");
            foreach(var file in new[]{configured,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Live2DCubismCore.dll"),installed}){
                if(string.IsNullOrEmpty(file) || file.Length<4 || file[1]!=':' || file[2]!='\\' && file[2]!='/' || !File.Exists(file))continue;
                var module=LoadLibraryEx(file,IntPtr.Zero,0x800); // only System32 dependencies
                if(module==IntPtr.Zero)continue;
                try{return new Cubism(module);}
                catch(EntryPointNotFoundException){}catch(NotSupportedException){}
                FreeLibrary(module);
            }
            return null;
        }
    }

    // Native buffers live for the model's entire lifetime. Their vertex and UV arrays can be passed straight to GL.
    internal sealed class CubismMesh : IDisposable {
        readonly Cubism core;
        IntPtr mocBuffer,modelBuffer,model;
        internal readonly string[] Parameters,Parts;
        internal readonly float[] Defaults,Minimum,Maximum,Values,PartAlpha;
        internal readonly float Width,Height,Pixels;
        readonly float[] opacity;
        readonly int[] order,byOrder,texture,indexCount;
        readonly IntPtr[] uv,indices,positions;
        readonly byte[] flags;
        readonly int[][] masks;
        static IntPtr Aligned(int length,out IntPtr memory){
            if(length<1 || length>128*1024*1024)throw new InvalidDataException();
            memory=Marshal.AllocHGlobal(length+63);
            return new IntPtr((memory.ToInt64()+63)&~63L);
        }
        static string[] Names(int n,IntPtr ptr){
            var list=new string[n];
            for(int i=0;i<n;i++)list[i]=Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(ptr,i*IntPtr.Size));
            return list;
        }
        static int[] Integers(IntPtr source,int n){
            var list=new int[n];if(n>0)Marshal.Copy(source,list,0,n);return list;
        }
        internal CubismMesh(Cubism runtime,byte[] bytes){
            core=runtime;
            try{
                var data=Aligned(bytes.Length,out mocBuffer);
                Marshal.Copy(bytes,0,data,bytes.Length);
                if(bytes.Length<64 || core.Consistent(data,bytes.Length)!=1)throw new InvalidDataException("MOC3 数据无效");
                var moc=core.Open(data,bytes.Length);
                if(moc==IntPtr.Zero)throw new InvalidDataException("无法读取 MOC3");
                int bytesNeeded=core.Size(moc);
                model=core.Init(moc,Aligned(bytesNeeded,out modelBuffer),bytesNeeded);
                if(model==IntPtr.Zero)throw new InvalidDataException("无法初始化 MOC3");
                var size=new float[2];var origin=new float[2];float pixels;
                core.ReadCanvas(model,size,origin,out pixels);Width=size[0];Height=size[1];Pixels=pixels;
                Parameters=Names(core.Parameters(model),core.ParameterIds(model));Parts=Names(core.Parts(model),core.PartIds(model));
                Defaults=new float[Parameters.Length];Marshal.Copy(core.Defaults(model),Defaults,0,Defaults.Length);
                Minimum=new float[Defaults.Length];Maximum=new float[Defaults.Length];
                Marshal.Copy(core.Minimum(model),Minimum,0,Minimum.Length);Marshal.Copy(core.Maximum(model),Maximum,0,Maximum.Length);
                Values=new float[Defaults.Length];PartAlpha=new float[Parts.Length];
                Marshal.Copy(core.PartOpacities(model),PartAlpha,0,PartAlpha.Length);
                int n=core.Drawables(model);
                opacity=new float[n];order=new int[n];byOrder=new int[n];
                texture=Integers(core.TextureIndices(model),n);indexCount=Integers(core.IndexCounts(model),n);
                uv=new IntPtr[n];indices=new IntPtr[n];positions=new IntPtr[n];flags=new byte[n];
                Marshal.Copy(core.VertexUvs(model),uv,0,n);Marshal.Copy(core.Indices(model),indices,0,n);
                Marshal.Copy(core.ConstantFlags(model),flags,0,n);
                var counts=Integers(core.MaskCounts(model),n);var p=core.Masks(model);
                masks=new int[n][];
                for(int i=0;i<n;i++)masks[i]=Integers(Marshal.ReadIntPtr(p,i*IntPtr.Size),counts[i]);
            }catch{Dispose();throw;}
        }
        internal void Update(){
            Marshal.Copy(Values,0,core.Values(model),Values.Length);
            Marshal.Copy(PartAlpha,0,core.PartOpacities(model),PartAlpha.Length);
            core.Evaluate(model);
            Marshal.Copy(core.Opacities(model),opacity,0,opacity.Length);
            Marshal.Copy(core.RenderOrders(model),order,0,order.Length);
            Marshal.Copy(core.VertexPositions(model),positions,0,positions.Length);
            for(int i=0;i<order.Length;i++)if(order[i]>=0 && order[i]<order.Length)byOrder[order[i]]=i;
        }
        const string Lib="opengl32.dll";
        const int Stencil=0xB90,AlphaTest=0xBC0,Keep=0x1E00,Vertex=0x8074,TexCoord=0x8078;
        [DllImport(Lib)] static extern void glScalef(float x,float y,float z);
        [DllImport(Lib)] static extern void glEnableClientState(int array);
        [DllImport(Lib)] static extern void glDisableClientState(int array);
        [DllImport(Lib)] static extern void glVertexPointer(int size,int type,int stride,IntPtr p);
        [DllImport(Lib)] static extern void glTexCoordPointer(int size,int type,int stride,IntPtr p);
        [DllImport(Lib)] static extern void glDrawElements(int mode,int count,int type,IntPtr p);
        [DllImport(Lib)] static extern void glStencilFunc(int func,int reference,uint mask);
        [DllImport(Lib)] static extern void glStencilOp(int fail,int zfail,int zpass);
        [DllImport(Lib)] static extern void glColorMask(byte r,byte g,byte b,byte a);
        [DllImport(Lib)] static extern void glAlphaFunc(int func,float reference);
        void Part(int i,int[] textures){
            if(i<0 || i>=texture.Length || texture[i]<0 || texture[i]>=textures.Length || indexCount[i]==0)return;
            GL.glBindTexture(GL.TEXTURE_2D,textures[texture[i]]);
            glVertexPointer(2,0x1406,0,positions[i]);glTexCoordPointer(2,0x1406,0,uv[i]);
            glDrawElements(4,indexCount[i],0x1403,indices[i]);
        }
        internal void Render(int[] textures,float x,float y,float scale,float alpha,ref int stencilTag){
            GL.glEnable(GL.TEXTURE_2D);glEnableClientState(Vertex);glEnableClientState(TexCoord);
            GL.glMatrixMode(0x1702);GL.glPushMatrix();GL.glTranslatef(0,1,0);glScalef(1,-1,1);
            GL.glMatrixMode(GL.MODELVIEW);GL.glPushMatrix();GL.glTranslatef(x,y,0);glScalef(scale,-Math.Abs(scale),1);
            try{
                int previous=-1;
                foreach(int i in byOrder){
                    float a=opacity[i]*alpha;if(a<=.001f)continue;
                    int[] mask=masks[i];
                    if(mask.Length==0)GL.glDisable(Stencil);
                    else{
                        GL.glEnable(Stencil);
                        if(previous<0 || mask.Length!=1 || mask[0]!=previous){
                            // Replacing stencil references avoids clearing the entire render target between drawables.
                            if(++stencilTag>255){GL.glClear(0x400);stencilTag=1;}
                            glStencilFunc(0x207,stencilTag,255);glStencilOp(Keep,Keep,0x1E01);
                            glColorMask(0,0,0,0);GL.glEnable(AlphaTest);glAlphaFunc(0x204,.25f);
                            GL.glColor4f(1,1,1,1);
                            foreach(int m in mask)Part(m,textures);
                            GL.glDisable(AlphaTest);glColorMask(1,1,1,1);glStencilOp(Keep,Keep,Keep);
                            previous=mask.Length==1?mask[0]:-1;
                        }
                        glStencilFunc((flags[i]&8)!=0?0x205:0x202,stencilTag,255);
                    }
                    if((flags[i]&2)!=0){GL.glBlendFunc(0x306,GL.ONE_MINUS_SRC_ALPHA);GL.glColor4f(a,a,a,a);}
                    else{GL.glBlendFunc(GL.SRC_ALPHA,(flags[i]&1)!=0?GL.ONE:GL.ONE_MINUS_SRC_ALPHA);GL.glColor4f(1,1,1,a);}
                    Part(i,textures);
                }
            }finally{
                glColorMask(1,1,1,1);GL.glDisable(Stencil);GL.glDisable(AlphaTest);
                glDisableClientState(Vertex);glDisableClientState(TexCoord);
                GL.glPopMatrix();GL.glMatrixMode(0x1702);GL.glPopMatrix();GL.glMatrixMode(GL.MODELVIEW);
                GL.glColor4f(1,1,1,1);GL.glBlendFunc(GL.SRC_ALPHA,GL.ONE_MINUS_SRC_ALPHA);
            }
        }
        public void Dispose(){
            if(modelBuffer!=IntPtr.Zero){Marshal.FreeHGlobal(modelBuffer);modelBuffer=IntPtr.Zero;}
            if(mocBuffer!=IntPtr.Zero){Marshal.FreeHGlobal(mocBuffer);mocBuffer=IntPtr.Zero;}
        }
    }
}
