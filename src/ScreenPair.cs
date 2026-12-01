using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class ScreenPair {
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
            public Saved(IntPtr h){
                Handle=h;original.Length=Marshal.SizeOf(typeof(Placement));GetWindowPlacement(h,ref original);
                if(IsIconic(h) || IsZoomed(h))ShowWindow(h,9);
                Size=Area(h).Size;
            }
            public void Place(Rectangle r,bool raise){
                if(r.Width<=0 || r.Height<=0 || !IsWindow(Handle))return;
                if(IsIconic(Handle) || IsZoomed(Handle))ShowWindow(Handle,9);
                if(raise || Area(Handle)!=r)
                    SetWindowPos(Handle,IntPtr.Zero,r.X,r.Y,r.Width,r.Height,0x210u | (raise?0u:4u));
            }
            public void Restore(bool game){
                if(!IsWindow(Handle) || original.Length==0)return;
                if(game && (original.Show==2 || original.Show==7))original.Show=1;
                SetWindowPlacement(Handle,ref original);
            }
        }
        static Rectangle Fit(Rectangle box,Size source){
            double ratio=source.Width>0 && source.Height>0?(double)source.Width/source.Height:9.0/16;
            int w=Math.Min(box.Width,(int)Math.Round(box.Height*ratio)),h=(int)Math.Round(w/ratio);
            return new Rectangle(box.X+(box.Width-w)/2,box.Y+(box.Height-h)/2,w,h);
        }
        internal static void Split(Rectangle area,bool hasSub,Size mainSize,Size subSize,out Rectangle main,out Rectangle sub,out Rectangle studio){
            bool portrait=area.Height>area.Width;
            int part=portrait?Math.Min(area.Height-1,Math.Max(575,area.Height*42/100)):Math.Min(area.Width-1,Math.Max(700,area.Width*52/100));
            studio=portrait?new Rectangle(area.X,area.Bottom-part,area.Width,part):new Rectangle(area.Right-part,area.Y,part,area.Height);
            Rectangle games=portrait?Rectangle.FromLTRB(area.Left,area.Top,area.Right,studio.Top):Rectangle.FromLTRB(area.Left,area.Top,studio.Left,area.Bottom);
            main=Fit(games,mainSize);sub=Rectangle.Empty;if(!hasSub)return;
            if(games.Width-main.Width>=200){
                main.X=games.Left;
                sub=Fit(Rectangle.FromLTRB(main.Right+2,games.Top,games.Right,games.Bottom),subSize);
            }else{
                int band=Math.Min(games.Height/4,Math.Max(1,(int)(games.Width*.5625)));
                main=Fit(Rectangle.FromLTRB(games.Left,games.Top,games.Right,games.Bottom-band),mainSize);
                sub=Fit(new Rectangle(games.X,games.Bottom-band,games.Width,band),subSize);
            }
        }
        Saved main,sub,studio;
        Screen mainScreen,subScreen;
        internal IntPtr Main {get{return main==null?IntPtr.Zero:main.Handle;}}
        internal IntPtr Sub {get{return sub==null?IntPtr.Zero:sub.Handle;}}
        internal static void RaiseGame(IntPtr mainWindow,IntPtr subWindow){
            if(!IsWindow(mainWindow))return;
            const uint keepBounds=0x0001 | 0x0002 | 0x0010 | 0x0200;
            SetWindowPos(mainWindow,IntPtr.Zero,0,0,0,0,keepBounds);
            if(IsWindow(subWindow) && Area(mainWindow).IntersectsWith(Area(subWindow)))
                SetWindowPos(subWindow,mainWindow,0,0,0,0,keepBounds);
        }
        internal void Release(bool restoreStudio){
            if(sub!=null)sub.Restore(true);
            if(main!=null)main.Restore(true);
            if(restoreStudio && studio!=null)studio.Restore(false);
            main=sub=studio=null;
        }
        internal void Arrange(IntPtr m,IntPtr s,IntPtr ui,bool force){
            if(main==null || main.Handle!=m || studio.Handle!=ui){
                Release(true);mainScreen=Screen.FromHandle(m);main=new Saved(m);studio=new Saved(ui);force=true;
            }
            if(Sub!=s){
                if(sub!=null)sub.Restore(true);
                subScreen=s==IntPtr.Zero?null:Screen.FromHandle(s);sub=s==IntPtr.Zero?null:new Saved(s);force=true;
            }
            Screen other=null;
            foreach(var screen in Screen.AllScreens)
                if(screen.DeviceName!=mainScreen.DeviceName && (other==null || subScreen==null || screen.DeviceName!=subScreen.DeviceName))other=screen;
            Rectangle a,b,c;
            if(other==null){
                Split(mainScreen.WorkingArea,sub!=null,main.Size,sub==null?Size.Empty:sub.Size,out a,out b,out c);
                main.Place(a,force);if(sub!=null)sub.Place(b,force);
            }else{
                c=other.WorkingArea;
                if(sub!=null && subScreen.DeviceName==other.DeviceName){
                    int side=Math.Min(Math.Max(700,c.Width/2),c.Width-1);
                    if(c.Width>=1150){b=new Rectangle(c.X,c.Y,c.Width-side,c.Height);c=Rectangle.FromLTRB(b.Right,c.Top,c.Right,c.Bottom);}
                    else{int height=Math.Min(c.Height/3,Math.Max(1,c.Height-575));b=new Rectangle(c.X,c.Y,c.Width,height);c=Rectangle.FromLTRB(c.Left,b.Bottom,c.Right,c.Bottom);}
                    sub.Place(Fit(b,sub.Size),force);
                }else if(sub!=null && subScreen.DeviceName==mainScreen.DeviceName){
                    var area=mainScreen.WorkingArea;
                    int width=(int)(area.Width*.68);
                    main.Place(Fit(new Rectangle(area.X,area.Y,width,area.Height),main.Size),force);
                    sub.Place(Fit(Rectangle.FromLTRB(area.X+width,area.Top,area.Right,area.Bottom),sub.Size),force);
                }
            }
            studio.Place(c,force);
        }
    }
}
