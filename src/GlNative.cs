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
                dwFlags=DrawToWindow|SupportOpenGL|DoubleBuffer,cColorBits=32,cAlphaBits=8};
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
        internal static int Upload(Bitmap bmp,bool repeat){
            var d=bmp.LockBits(new Rectangle(0,0,bmp.Width,bmp.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try{
                int id;glGenTextures(1,out id);glBindTexture(TEXTURE_2D,id);
                glTexParameteri(TEXTURE_2D,GENERATE_MIPMAP,1);
                glTexParameteri(TEXTURE_2D,TEXTURE_MIN_FILTER,LINEAR_MIPMAP_LINEAR);glTexParameteri(TEXTURE_2D,TEXTURE_MAG_FILTER,LINEAR);
                int wrap=repeat?REPEAT:CLAMP_TO_EDGE;
                glTexParameteri(TEXTURE_2D,TEXTURE_WRAP_S,wrap);glTexParameteri(TEXTURE_2D,TEXTURE_WRAP_T,wrap);
                glTexImage2D(TEXTURE_2D,0,RGBA,bmp.Width,bmp.Height,0,BGRA,UNSIGNED_BYTE,d.Scan0);
                return id;
            }finally{bmp.UnlockBits(d);}
        }
    }

    internal sealed class GlTexture {
        public int Id;public float W,H;
        public float GlyphTop,GlyphBottom; // text textures only, in scene pixels
    }
}
