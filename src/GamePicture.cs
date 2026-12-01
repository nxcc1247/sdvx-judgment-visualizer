using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class GamePicture {
        delegate bool Visit(IntPtr window,IntPtr arg);
        [DllImport("user32")] static extern bool EnumWindows(Visit visit,IntPtr arg);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int length);
        [DllImport("user32")] internal static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] internal static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] internal static extern bool ShowWindow(IntPtr h,int mode);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out Bounds rect);
        [DllImport("user32")] static extern bool GetClientRect(IntPtr h,out Bounds rect);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h,int index);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h,int index,int value);
        [DllImport("user32")] static extern bool GetWindowPlacement(IntPtr h,ref Placement state);
        [DllImport("user32")] static extern bool SetWindowPlacement(IntPtr h,ref Placement state);
        [StructLayout(LayoutKind.Sequential)] struct Bounds {public int L,T,R,B;}
        [StructLayout(LayoutKind.Sequential)] struct Placement {
            public int Length,Flags,Show;public Point Min,Max;public Bounds Normal;
        }
        internal static IntPtr Find(int pid,string title,bool game){
            IntPtr result=IntPtr.Zero;
            EnumWindows(delegate(IntPtr h,IntPtr unused){
                int owner;GetWindowThreadProcessId(h,out owner);
                if(owner!=pid || !IsWindowVisible(h))return true;
                var s=new StringBuilder(160);GetWindowText(h,s,s.Capacity);string name=s.ToString();
                if(game?name.StartsWith("SOUND VOLTEX",StringComparison.OrdinalIgnoreCase) && name.EndsWith(title,StringComparison.OrdinalIgnoreCase):name==title){
                    result=h;return false;
                }
                return true;
            },IntPtr.Zero);
            return result;
        }
        static Rectangle Area(IntPtr h){
            Bounds r;return GetWindowRect(h,out r)?Rectangle.FromLTRB(r.L,r.T,r.R,r.B):Rectangle.Empty;
        }
        sealed class Saved {
            public IntPtr Handle;public Size Size;Placement original;
            const int frameBits=0x00c00000 | 0x00040000 | 0x00080000 | 0x00030000;
            readonly int frameStyle;
            public Saved(IntPtr h){
                Handle=h;original.Length=Marshal.SizeOf(typeof(Placement));GetWindowPlacement(h,ref original);
                if(IsIconic(h) || IsZoomed(h))ShowWindow(h,9);
                Bounds client;Size=GetClientRect(h,out client)?new Size(client.R,client.B):Area(h).Size;
                int style=GetWindowLong(h,-16);frameStyle=style&frameBits;
                if(frameStyle!=0)Frame(style&~frameBits);
            }
            void Frame(int style){
                SetWindowLong(Handle,-16,style);
                SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x237);
            }
            public void Place(Rectangle r,bool raise){
                if(r.Width<=0 || r.Height<=0 || !IsWindow(Handle))return;
                if(IsIconic(Handle) || IsZoomed(Handle))ShowWindow(Handle,9);
                if(raise || Area(Handle)!=r)
                    SetWindowPos(Handle,IntPtr.Zero,r.X,r.Y,r.Width,r.Height,0x210u | (raise?0u:4u));
            }
            public void Restore(bool game){
                if(!IsWindow(Handle) || original.Length==0)return;
                if(frameStyle!=0)Frame((GetWindowLong(Handle,-16)&~frameBits)|frameStyle);
                if(game && (original.Show==2 || original.Show==7))original.Show=1;
                SetWindowPlacement(Handle,ref original);
            }
        }
        static Rectangle Fit(Rectangle box,Size source){
            double ratio=source.Width>0 && source.Height>0?(double)source.Width/source.Height:9.0/16;
            int w=Math.Min(box.Width,(int)Math.Round(box.Height*ratio)),h=(int)Math.Round(w/ratio);
            return new Rectangle(box.X+(box.Width-w)/2,box.Y+(box.Height-h)/2,w,h);
        }
        // Expose only the two live game surfaces through the workbench. Windows
        // hit-tests the original HWNDs here, including spice2x's overlay and touch UI.
        [DllImport("gdi32")] static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
        [DllImport("gdi32")] static extern int CombineRgn(IntPtr dest,IntPtr left,IntPtr right,int mode);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32")] static extern int SetWindowRgn(IntPtr h,IntPtr region,bool redraw);
        [DllImport("user32")] internal static extern IntPtr GetAncestor(IntPtr h,uint mode);
        internal static void Layout(Rectangle box,Size mainSize,Size subSize,out Rectangle a,out Rectangle b){
            a=Fit(box,mainSize);b=Rectangle.Empty;
            if(subSize.IsEmpty || box.Width<12 || box.Height<12)return;
            // Prefer a column on portrait monitors and use the empty side of a wide viewport.
            if(box.Width-a.Width>=Math.Max(140,box.Width/4)){
                a.X=box.Left;b=Fit(Rectangle.FromLTRB(a.Right+4,box.Top,box.Right,box.Bottom),subSize);
            }else{
                int band=Math.Max(1,box.Height/4);
                a=Fit(Rectangle.FromLTRB(box.Left,box.Top,box.Right,box.Bottom-band-4),mainSize);
                b=Fit(new Rectangle(box.X,box.Bottom-band,box.Width,band),subSize);
            }
        }
        Saved main,sub;
        IntPtr studio;
        Rectangle lastFrame,lastMain,lastSub;
        internal IntPtr Main {get{return main==null?IntPtr.Zero:main.Handle;}}
        internal IntPtr Sub {get{return sub==null?IntPtr.Zero:sub.Handle;}}
        internal static void RaiseGame(IntPtr mainWindow,IntPtr subWindow){
            if(!IsWindow(mainWindow))return;
            const uint keepBounds=0x213;
            SetWindowPos(mainWindow,IntPtr.Zero,0,0,0,0,keepBounds);
            if(IsWindow(subWindow) && Area(mainWindow).IntersectsWith(Area(subWindow)))
                SetWindowPos(subWindow,mainWindow,0,0,0,0,keepBounds);
        }
        void Cover(){
            if(lastFrame.IsEmpty)return;
            if(IsWindow(studio))SetWindowRgn(studio,IntPtr.Zero,true);
            lastFrame=Rectangle.Empty;
        }
        internal void Release(){
            Cover();
            if(sub!=null)sub.Restore(false);
            if(main!=null)main.Restore(true);
            main=sub=null;studio=IntPtr.Zero;
        }
        static void PutBehind(IntPtr h,IntPtr desk){
            if(IsWindow(h))SetWindowPos(h,desk,0,0,0,0,0x213);
        }
        internal void Display(IntPtr m,IntPtr s,IntPtr desk,IntPtr surface,bool force){
            if(m!=Main || studio!=desk){
                Release();studio=desk;main=new Saved(m);force=true;
            }
            if(s!=Sub){Cover();if(sub!=null)sub.Restore(false);sub=s==IntPtr.Zero?null:new Saved(s);force=true;}
            if(!IsWindow(surface) || GetAncestor(surface,2)!=desk || !IsWindowVisible(surface)){
                if(force || !lastFrame.IsEmpty){Cover();PutBehind(Main,desk);PutBehind(Sub,desk);}
                return;
            }
            Rectangle frame=Area(desk),box=Rectangle.Intersect(Area(surface),frame),a,b;
            if(box.Width<12 || box.Height<12){Cover();return;}
            Layout(box,main.Size,sub==null?Size.Empty:sub.Size,out a,out b);
            if(!force && frame==lastFrame && a==lastMain && b==lastSub &&
                Area(Main)==a && (sub==null || Area(Sub)==b))return;
            Cover();main.Place(a,false);if(sub!=null)sub.Place(b,false);
            PutBehind(Main,desk);PutBehind(Sub,desk);
            a=Rectangle.Intersect(Area(Main),box);
            b=sub==null?Rectangle.Empty:Rectangle.Intersect(Area(Sub),box);
            IntPtr region=CreateRectRgn(0,0,frame.Width,frame.Height);
            if(region==IntPtr.Zero)return;
            try{
                foreach(var rect in new[]{a,b}){
                    if(rect.Width<=0 || rect.Height<=0)continue;
                    IntPtr hole=CreateRectRgn(rect.Left-frame.Left,rect.Top-frame.Top,rect.Right-frame.Left,rect.Bottom-frame.Top);
                    if(hole==IntPtr.Zero)return;
                    try{if(CombineRgn(region,region,hole,4)==0)return;}finally{DeleteObject(hole);}
                }
                if(SetWindowRgn(desk,region,true)==0)return;
                region=IntPtr.Zero;lastFrame=frame;lastMain=a;lastSub=b;
            }finally{if(region!=IntPtr.Zero)DeleteObject(region);}
        }
    }
}
