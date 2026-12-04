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
        internal const int Magic=0x31535756,Pixels=128,MaxPixels=3840*2160;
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
        internal Action<int> Wheel {get;set;}
        internal bool Held {get{return held;}}
        bool editing,f11;
        readonly System.Collections.Generic.Queue<int> characters=new System.Collections.Generic.Queue<int>();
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
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern int ToUnicodeEx(uint key,uint scan,byte[] state,System.Text.StringBuilder text,int size,uint flags,IntPtr layout);
        [DllImport("user32")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32")] static extern short GetKeyState(int key);
        bool GameHasFocus(){
            uint pid;GetWindowThreadProcessId(GameWorkspace.GetForegroundWindow(),out pid);return pid==game;
        }
        internal void EditKeys(MemoryMappedViewAccessor view){
            bool active=GameHasFocus();
            bool next=active && view.ReadInt32(88)!=0;
            if(editing!=next){
                var device=new Device{Page=1,Usage=6,Flags=next?0x100u:1u,Target=next?Handle:IntPtr.Zero};
                editing=RegisterRawInputDevices(new[]{device},1,(uint)Marshal.SizeOf(typeof(Device))) && next;
                characters.Clear();
            }
            if(editing && characters.Count>0 && view.ReadInt32(100)==view.ReadInt32(92)){
                view.Write(96,characters.Dequeue());view.Write(92,unchecked(view.ReadInt32(92)+1));
            }
            bool key=active && (GetAsyncKeyState(0x7a)&0x8000)!=0;
            if(key && !f11)view.Write(104,unchecked(view.ReadInt32(104)+1));
            f11=key;
        }
        void TextKey(int header){
            if(!editing || !GameHasFocus() || characters.Count>64 || (Marshal.ReadInt16(buffer,header+2)&1)!=0)return;
            uint key=(ushort)Marshal.ReadInt16(buffer,header+6);
            if(key==8){characters.Enqueue(-3);return;}
            if((GetAsyncKeyState(17)&0x8000)!=0){
                if(key==86)characters.Enqueue(-1);else if(key==65)characters.Enqueue(-2);
                return;
            }
            if(key<32 || key>=112 && key<=135 || (GetAsyncKeyState(18)&0x8000)!=0)return;
            var state=new byte[256];state[16]=(byte)((GetAsyncKeyState(16)&0x8000)!=0?128:0);state[20]=(byte)(GetKeyState(20)&1);
            var text=new System.Text.StringBuilder(8);uint pid;
            uint thread=GetWindowThreadProcessId(GameWorkspace.GetForegroundWindow(),out pid);
            int n=ToUnicodeEx(key,(ushort)Marshal.ReadInt16(buffer,header),state,text,text.Capacity,4,GetKeyboardLayout(thread));
            for(int i=0;i<n && i<text.Length;i++)if(!char.IsControl(text[i]))characters.Enqueue(text[i]);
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
                    if((buttons&0x400)!=0 && Wheel!=null && GameHasFocus())Wheel(Marshal.ReadInt16(buffer,(int)header+6));
                }else if(received!=uint.MaxValue && received>=header+16 && Marshal.ReadInt32(buffer)==1)TextKey((int)header);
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
            if(player!=null){
                // This process owns only the closed overlay. A blocked modal or graphics
                // driver must not leave a hidden renderer competing with the next one.
                var closing=player;player=null;
                ThreadPool.QueueUserWorkItem(delegate{
                    using(closing)try{if(!closing.WaitForExit(8000))closing.Kill();}
                    catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                });
            }
        }
        public void Dispose(){Close();if(guard!=null)guard.Dispose();request.Dispose();view.Dispose();map.Dispose();}
    }
}
