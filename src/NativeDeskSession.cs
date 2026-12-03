using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VoltexScope {
    // Offsets are the LONG fields of Header in setup/native/WorkbenchOverlay.c.
    internal static class NativeDeskMap {
        internal const int Magic=0x31535756,Pixels=128,MaxPixels=1280*720;
        internal static string Name(int game){return @"Local\VoltexStudio.NativeDesk.1."+game;}
    }

    // A message-only window in the playback worker receives complete mouse transitions
    // even when a short click falls between two Direct3D frames.
    internal sealed class DeskMouse : NativeWindow, IDisposable {
        [StructLayout(LayoutKind.Sequential)]
        struct Device { public ushort Page,Usage; public uint Flags; public IntPtr Target; }
        [DllImport("user32")] static extern bool RegisterRawInputDevices(Device[] devices,uint count,uint size);
        [DllImport("user32")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32")] static extern uint GetRawInputData(IntPtr raw,uint command,IntPtr data,ref uint size,uint header);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
        [DllImport("user32")] static extern bool GetClientRect(IntPtr window,out Rect area);
        [DllImport("user32")] static extern bool ScreenToClient(IntPtr window,ref System.Drawing.Point point);
        [StructLayout(LayoutKind.Sequential)]
        struct Rect {public int Left,Top,Right,Bottom;}
        readonly Action<int,int> clicked;
        readonly int game;
        int lastClick,lastX,lastY;
        bool lastWasRaw,held;
        const int Size=64,Input=0xff;
        readonly IntPtr buffer=Marshal.AllocHGlobal(Size);
        internal readonly bool Registered;
        internal DeskMouse(int game,Action<int,int> clicked){
            this.game=game;this.clicked=clicked;
            CreateHandle(new CreateParams{Parent=new IntPtr(-3)});
            Registered=RegisterRawInputDevices(new[]{new Device{Page=1,Usage=2,Flags=0x100,Target=Handle}},1,
                (uint)Marshal.SizeOf(typeof(Device)));
        }
        void Click(bool raw){
            IntPtr window=GameWorkspace.GetForegroundWindow();uint pid;
            GetWindowThreadProcessId(window,out pid);
            var point=Cursor.Position;Rect area;
            if(pid!=game || !ScreenToClient(window,ref point) || !GetClientRect(window,out area) ||
                point.X<0 || point.X>=area.Right || point.Y<0 || point.Y>=area.Bottom)return;
            int now=Environment.TickCount;
            if(lastWasRaw!=raw && unchecked((uint)(now-lastClick))<90 &&
                Math.Abs(point.X-lastX)<4 && Math.Abs(point.Y-lastY)<4){lastClick=unchecked(now-90);return;}
            lastWasRaw=raw;lastClick=now;lastX=point.X;lastY=point.Y;
            clicked((int)(10000L*point.X/area.Right),(int)(10000L*point.Y/area.Bottom));
        }
        internal void Poll(){
            if(!Registered)return;
            int state=GetAsyncKeyState(SystemInformation.MouseButtonsSwapped?2:1);
            if(!held && (state&0x8001)!=0)Click(false);
            held=(state&0x8000)!=0;
        }
        protected override void WndProc(ref Message message){
            if(message.Msg==Input){
                uint header=(uint)(8+2*IntPtr.Size),size=Size;
                uint received=GetRawInputData(message.LParam,0x10000003,buffer,ref size,header);
                if(received!=uint.MaxValue && received>=header+8 &&
                    Marshal.ReadInt32(buffer)==0){
                    int buttons=Marshal.ReadInt16(buffer,(int)header+4);
                    if((buttons&(SystemInformation.MouseButtonsSwapped?4:1))!=0)Click(true);
                }
            }
            base.WndProc(ref message);
        }
        public void Dispose(){DestroyHandle();Marshal.FreeHGlobal(buffer);}
    }

    internal sealed class NativeDeskSession : IDisposable {
        readonly int game;
        readonly MemoryMappedFile map;
        readonly MemoryMappedViewAccessor view;
        readonly EventWaitHandle request;
        WorkspaceGuard guard;
        Process player;
        bool requested;
        long opened;
        NativeDeskSession(int game,MemoryMappedFile map,MemoryMappedViewAccessor view,EventWaitHandle request){
            this.game=game;this.map=map;this.view=view;this.request=request;
        }
        internal static NativeDeskSession Connect(int pid){
            MemoryMappedFile m=null;MemoryMappedViewAccessor v=null;EventWaitHandle e=null;
            try{
                string name=NativeDeskMap.Name(pid);
                m=MemoryMappedFile.OpenExisting(name);v=m.CreateViewAccessor(0,NativeDeskMap.Pixels);
                if(v.ReadInt32(0)!=NativeDeskMap.Magic || v.ReadInt32(56)<0)return null;
                e=EventWaitHandle.OpenExisting(name+".open");
                var session=new NativeDeskSession(pid,m,v,e);m=null;v=null;e=null;return session;
            }catch(FileNotFoundException){}catch(WaitHandleCannotBeOpenedException){}catch(UnauthorizedAccessException){}catch(IOException){}
            finally{if(e!=null)e.Dispose();if(v!=null)v.Dispose();if(m!=null)m.Dispose();}
            return null;
        }
        internal bool Available {get{return view.ReadInt32(0)==NativeDeskMap.Magic && view.ReadInt32(56)>=0;}}
        internal bool Visible {get{return requested && view.ReadInt32(4)!=0;}}
        internal void Open(){
            if(requested)Close();
            int options=3;
            try{string file=Path.Combine(LocalTakes.Root,"workspace-options.txt");if(File.Exists(file)){
                using(var r=File.OpenText(file)){int flags;if(int.TryParse(r.ReadLine(),out flags))options=flags&3;}
            }}catch(IOException){}catch(UnauthorizedAccessException){}
            int generation=unchecked(view.ReadInt32(68)+1);view.Write(68,generation);
            opened=Stopwatch.GetTimestamp();view.Write(8,Environment.TickCount);view.Write(12,0);view.Write(24,0);view.Write(60,0);view.Write(4,1);
            requested=true;request.Set();
            try{
                player=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--native-workbench "+game+" "+generation){UseShellExecute=false,CreateNoWindow=true});
                if(options!=0){if(guard==null)guard=new WorkspaceGuard(game);guard.Update(options|WorkspaceGuard.VisibleWindow);}
            }catch{Close();throw;}
        }
        internal void Poll(bool foreground){
            if(!requested)return;
            int beat=view.ReadInt32(12);
            bool stale=beat==0?Stopwatch.GetTimestamp()-opened>20*Stopwatch.Frequency:unchecked((uint)(Environment.TickCount-beat))>15000;
            if(!foreground || !Visible || player==null || player.HasExited || stale || view.ReadInt32(56)<0){Close();return;}
            view.Write(8,Environment.TickCount);
        }
        internal void Close(){
            view.Write(4,0);requested=false;
            if(guard!=null)guard.Update(0);
            if(player!=null){player.Dispose();player=null;}
        }
        public void Dispose(){Close();if(guard!=null)guard.Dispose();request.Dispose();view.Dispose();map.Dispose();}
    }
}
