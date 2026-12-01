using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace VoltexScope {
    internal static class GamePicture {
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
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h,int index);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h,int index,int value);
        [StructLayout(LayoutKind.Sequential)] struct Bounds {public int L,T,R,B;}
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
        internal static void Fullscreen(IntPtr main){
            if(!IsWindow(main) || IsIconic(main))return;
            Rectangle bounds=Screen.FromHandle(main).Bounds;
            const int frameBits=0x00c00000 | 0x00040000 | 0x00080000 | 0x00030000;
            int style=GetWindowLong(main,-16);
            if((style&frameBits)==0 && Area(main)==bounds)return;
            if(IsZoomed(main))ShowWindow(main,9);
            style=GetWindowLong(main,-16);
            uint flags=0x0214; // Keep focus and Z order, including the spice2x overlay.
            if((style&frameBits)!=0){
                SetWindowLong(main,-16,style&~frameBits);flags|=0x0020;
            }
            SetWindowPos(main,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,flags);
        }
    }
}
