using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VoltexScope {
    // OpenGL 1.1 as shipped with Windows; it provides perspective-correct texturing and additive blending that GDI+ lacks.
    internal static class GL {
        const string L="opengl32.dll";
        public const int COLOR_BUFFER_BIT=0x4000,TEXTURE_2D=0x0DE1,BLEND=0x0BE2,SRC_ALPHA=0x0302,ONE_MINUS_SRC_ALPHA=0x0303,ONE=1,
            QUADS=7,POLYGON=9,PROJECTION=0x1701,MODELVIEW=0x1700,RGBA=0x1908,BGRA=0x80E1,UNSIGNED_BYTE=0x1401,
            TEXTURE_MIN_FILTER=0x2801,TEXTURE_MAG_FILTER=0x2800,LINEAR=0x2601,LINEAR_MIPMAP_LINEAR=0x2703,
            TEXTURE_WRAP_S=0x2802,TEXTURE_WRAP_T=0x2803,CLAMP_TO_EDGE=0x812F,REPEAT=0x2901,GENERATE_MIPMAP=0x8191,
            SCISSOR_TEST=0x0C11,PERSPECTIVE_CORRECTION_HINT=0x0C50,NICEST=0x1102;
        [DllImport(L)] public static extern void glClearColor(float r,float g,float b,float a);
        [DllImport(L)] public static extern void glClear(int mask);
        [DllImport(L)] public static extern void glViewport(int x,int y,int w,int h);
        [DllImport(L)] public static extern void glMatrixMode(int m);
        [DllImport(L)] public static extern void glLoadIdentity();
        [DllImport(L)] public static extern void glTranslatef(float x,float y,float z);
        [DllImport(L)] public static extern void glPushMatrix();
        [DllImport(L)] public static extern void glPopMatrix();
        [DllImport(L)] public static extern void glOrtho(double l,double r,double b,double t,double n,double f);
        [DllImport(L)] public static extern void glEnable(int c);
        [DllImport(L)] public static extern void glDisable(int c);
        [DllImport(L)] public static extern void glBlendFunc(int s,int d);
        [DllImport(L)] public static extern void glGenTextures(int n,out int t);
        [DllImport(L)] public static extern void glDeleteTextures(int n,ref int t);
        [DllImport(L)] public static extern void glBindTexture(int target,int t);
        [DllImport(L)] public static extern void glTexParameteri(int target,int p,int v);
        [DllImport(L)] public static extern void glTexImage2D(int target,int level,int internalFormat,int w,int h,int border,int format,int type,IntPtr data);
        [DllImport(L)] public static extern void glBegin(int mode);
        [DllImport(L)] public static extern void glEnd();
        [DllImport(L)] public static extern void glVertex4f(float x,float y,float z,float w);
        [DllImport(L)] public static extern void glVertex2f(float x,float y);
        [DllImport(L)] public static extern void glTexCoord2f(float s,float t);
        [DllImport(L)] public static extern void glColor4f(float r,float g,float b,float a);
        [DllImport(L)] public static extern void glHint(int t,int m);
        [DllImport(L)] public static extern void glScissor(int x,int y,int w,int h);
        [DllImport(L)] public static extern IntPtr wglCreateContext(IntPtr dc);
        [DllImport(L)] public static extern bool wglMakeCurrent(IntPtr dc,IntPtr rc);
        [DllImport(L)] public static extern bool wglDeleteContext(IntPtr rc);
        [DllImport(L)] public static extern IntPtr wglGetProcAddress(string name);
        [DllImport("gdi32.dll")] public static extern int ChoosePixelFormat(IntPtr dc,ref PixelFormatDescriptor pfd);
        [DllImport("gdi32.dll")] public static extern bool SetPixelFormat(IntPtr dc,int format,ref PixelFormatDescriptor pfd);
        [DllImport("gdi32.dll")] public static extern bool SwapBuffers(IntPtr dc);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
        [StructLayout(LayoutKind.Sequential)] public struct PixelFormatDescriptor {
            public ushort nSize,nVersion;public uint dwFlags;
            public byte iPixelType,cColorBits,cRedBits,cRedShift,cGreenBits,cGreenShift,cBlueBits,cBlueShift,cAlphaBits,cAlphaShift,
                cAccumBits,cAccumRedBits,cAccumGreenBits,cAccumBlueBits,cAccumAlphaBits,cDepthBits,cStencilBits,cAuxBuffers,iLayerType,bReserved;
            public uint dwLayerMask,dwVisibleMask,dwDamageMask;
        }
        delegate bool SwapIntervalProc(int interval);
        // Returns the rendering context for a window, double buffered, with vertical sync when the driver offers it.
        internal static IntPtr CreateContext(IntPtr dc){
            const uint DrawToWindow=4,SupportOpenGL=0x20,DoubleBuffer=1;
            var pfd=new PixelFormatDescriptor{nSize=(ushort)Marshal.SizeOf(typeof(PixelFormatDescriptor)),nVersion=1,
                dwFlags=DrawToWindow|SupportOpenGL|DoubleBuffer,cColorBits=32,cAlphaBits=8,cStencilBits=8};
            int format=ChoosePixelFormat(dc,ref pfd);
            if(format==0 || !SetPixelFormat(dc,format,ref pfd))return IntPtr.Zero;
            var rc=wglCreateContext(dc);
            if(rc==IntPtr.Zero)return IntPtr.Zero;
            if(!wglMakeCurrent(dc,rc)){wglDeleteContext(rc);return IntPtr.Zero;}
            var swap=wglGetProcAddress("wglSwapIntervalEXT");
            long address=swap.ToInt64();
            if(address!=-1 && (address<0 || address>3))Marshal.GetDelegateForFunctionPointer<SwapIntervalProc>(swap)(1);
            return rc;
        }
        [DllImport(L)] static extern IntPtr glGetString(int name);
        [DllImport(L)] static extern void glGetFloatv(int name,out float value);
        [DllImport(L)] static extern void glTexParameterf(int target,int name,float value);
        internal static float TrackAnisotropy(){
            string extensions=" "+Marshal.PtrToStringAnsi(glGetString(0x1f03))+" ";
            if(!extensions.Contains(" GL_EXT_texture_filter_anisotropic ") &&
                !extensions.Contains(" GL_ARB_texture_filter_anisotropic "))return 1;
            float limit;glGetFloatv(0x84ff,out limit);return Math.Min(4,limit);
        }
        internal static int Upload(Bitmap bmp,bool repeat,float anisotropy=1,bool premultiply=false){
            var d=bmp.LockBits(new Rectangle(0,0,bmp.Width,bmp.Height),ImageLockMode.ReadOnly,premultiply?PixelFormat.Format32bppPArgb:PixelFormat.Format32bppArgb);
            try{
                int id;glGenTextures(1,out id);glBindTexture(TEXTURE_2D,id);
                glTexParameteri(TEXTURE_2D,GENERATE_MIPMAP,1);
                glTexParameteri(TEXTURE_2D,TEXTURE_MIN_FILTER,LINEAR_MIPMAP_LINEAR);glTexParameteri(TEXTURE_2D,TEXTURE_MAG_FILTER,LINEAR);
                if(anisotropy>1)glTexParameterf(TEXTURE_2D,0x84fe,anisotropy);
                int wrap=repeat?REPEAT:CLAMP_TO_EDGE;
                glTexParameteri(TEXTURE_2D,TEXTURE_WRAP_S,wrap);glTexParameteri(TEXTURE_2D,TEXTURE_WRAP_T,wrap);
                glTexImage2D(TEXTURE_2D,0,RGBA,bmp.Width,bmp.Height,0,BGRA,UNSIGNED_BYTE,d.Scan0);
                return id;
            }finally{bmp.UnlockBits(d);}
        }
    }

    // Render small play screens at higher resolution, then resolve on the GPU before
    // SwapBuffers or native fullscreen readback. Large screens keep all their pixels.
    internal sealed class SceneTarget : IDisposable {
        const int Framebuffer=0x8D40,ReadFramebuffer=0x8CA8,DrawFramebuffer=0x8CA9,
            Renderbuffer=0x8D41,ColorAttachment=0x8CE0,Rgba8=0x8058,Complete=0x8CD5;
        delegate void Gen(int count,out int id);
        delegate void Bind(int target,int id);
        delegate void Delete(int count,ref int id);
        delegate void Storage(int target,int format,int w,int h);
        delegate void Attach(int target,int point,int type,int id);
        delegate int Status(int target);
        delegate void Blit(int x0,int y0,int x1,int y1,int dx0,int dy0,int dx1,int dy1,int mask,int filter);
        static T Proc<T>(string name) where T:class {
            var address=GL.wglGetProcAddress(name);long n=address.ToInt64();
            return n==-1 || n>=0 && n<=3?null:Marshal.GetDelegateForFunctionPointer(address,typeof(T)) as T;
        }
        readonly Gen genFrame=Proc<Gen>("glGenFramebuffers"),genBuffer=Proc<Gen>("glGenRenderbuffers");
        readonly Delete deleteFrame=Proc<Delete>("glDeleteFramebuffers"),deleteBuffer=Proc<Delete>("glDeleteRenderbuffers");
        readonly Bind bindFrame=Proc<Bind>("glBindFramebuffer"),bindBuffer=Proc<Bind>("glBindRenderbuffer");
        readonly Storage storage=Proc<Storage>("glRenderbufferStorage");
        readonly Attach attach=Proc<Attach>("glFramebufferRenderbuffer");
        readonly Status status=Proc<Status>("glCheckFramebufferStatus");
        readonly Blit blit=Proc<Blit>("glBlitFramebuffer");
        int frame,buffer,stencil;Size size;
        bool available,active;
        internal SceneTarget(){
            available=genFrame!=null && genBuffer!=null && deleteFrame!=null && deleteBuffer!=null &&
                bindFrame!=null && bindBuffer!=null && storage!=null && attach!=null && status!=null && blit!=null;
        }
        internal Size Begin(Size output){
            active=false;
            if(!available || output.Width<2 || output.Height<2)return output;
            double scale=Math.Min(2,Math.Sqrt((double)GameScene.W*GameScene.H/output.Width/output.Height));
            if(scale<=1){if(frame!=0)Dispose();return output;}
            var wanted=new Size((int)Math.Round(output.Width*scale),(int)Math.Round(output.Height*scale));
            if(wanted!=size){
                if(frame==0){genFrame(1,out frame);genBuffer(1,out buffer);genBuffer(1,out stencil);}
                bindFrame(Framebuffer,frame);bindBuffer(Renderbuffer,buffer);
                storage(Renderbuffer,Rgba8,wanted.Width,wanted.Height);
                attach(Framebuffer,ColorAttachment,Renderbuffer,buffer);
                bindBuffer(Renderbuffer,stencil);
                storage(Renderbuffer,0x8D48,wanted.Width,wanted.Height); // GL_STENCIL_INDEX8 for Cubism masks
                attach(Framebuffer,0x8D20,Renderbuffer,stencil);bindBuffer(Renderbuffer,0);
                if(frame==0 || buffer==0 || status(Framebuffer)!=Complete){
                    bindFrame(Framebuffer,0);Dispose();available=false;return output;
                }
                size=wanted;
            }else bindFrame(Framebuffer,frame);
            active=true;return size;
        }
        internal void Resolve(Size output){
            if(!active)return;
            bindFrame(DrawFramebuffer,0);
            blit(0,0,size.Width,size.Height,0,0,output.Width,output.Height,GL.COLOR_BUFFER_BIT,GL.LINEAR);
            bindFrame(ReadFramebuffer,0);active=false;
        }
        public void Dispose(){
            if(frame!=0){deleteFrame(1,ref frame);frame=0;}
            if(stencil!=0){deleteBuffer(1,ref stencil);stencil=0;}
            if(buffer!=0){deleteBuffer(1,ref buffer);buffer=0;}
            size=Size.Empty;active=false;
        }
    }

    internal sealed class GlTexture {
        public int Id;public float W,H;
        public float GlyphTop,GlyphBottom; // text textures only, in scene pixels
    }
}
