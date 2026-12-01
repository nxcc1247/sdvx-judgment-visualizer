using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoltexScope {
    // DWM composites the existing game surface. There is no capture or per-frame bitmap copy.
    internal sealed class GamePicture : IDisposable {
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int L,T,R,B; }
        [StructLayout(LayoutKind.Sequential)] struct Thumbnail {
            public uint Flags;public Rect Dest,Source;public byte Opacity;public int Visible,ClientOnly;
        }
        [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr source,out IntPtr thumb);
        [DllImport("dwmapi")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb,ref Thumbnail props);
        [DllImport("user32")] static extern bool GetClientRect(IntPtr h,out Rect r);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        readonly Form owner;readonly Control surface;
        IntPtr thumb,source;
        public bool Active {get{return thumb!=IntPtr.Zero;}}
        public GamePicture(Form owner,Control surface){this.owner=owner;this.surface=surface;surface.Resize+=Resized;owner.Resize+=Resized;}
        void Resized(object sender,EventArgs e){Place();}
        public bool Open(){
            Close();
            using(var game=GameRecorder.FindGame()){
                source=game==null?IntPtr.Zero:ScreenPair.Find(game.Id,"- Main Screen",true);
                if(source==IntPtr.Zero || IsIconic(source) || DwmRegisterThumbnail(owner.Handle,source,out thumb)!=0)return false;
            }
            if(Place())return true;Close();return false;
        }
        bool Place(){
            if(!Active)return false;
            Rect src;if(!GetClientRect(source,out src) || src.R<=0 || src.B<=0)return false;
            var origin=owner.PointToClient(surface.PointToScreen(Point.Empty));var area=surface.ClientSize;
            double scale=Math.Min(area.Width/(double)src.R,area.Height/(double)src.B);
            int w=(int)(src.R*scale),h=(int)(src.B*scale),x=origin.X+(area.Width-w)/2,y=origin.Y+(area.Height-h)/2;
            var props=new Thumbnail{Flags=1|4|8|16,Dest=new Rect{L=x,T=y,R=x+w,B=y+h},Opacity=255,Visible=1,ClientOnly=1};
            return DwmUpdateThumbnailProperties(thumb,ref props)==0;
        }
        public void Close(){if(Active)DwmUnregisterThumbnail(thumb);thumb=source=IntPtr.Zero;}
        public void Dispose(){Close();surface.Resize-=Resized;owner.Resize-=Resized;}
    }
}
