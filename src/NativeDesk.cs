using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace VoltexScope {
    internal partial class Studio {
        // Only the transport is specific to spice2x. Studio owns every page, layout and dialog.
        internal sealed class NativeDesk : IDisposable {
            readonly Studio studio;
            readonly MemoryMappedViewAccessor view;
            readonly Mutex pixels;
            readonly int generation;
            readonly Timer timer=new Timer{Interval=16};
            readonly Control renderThread;
            GameView reader;
            GameSkin readerSkin;
            Bitmap canvas,framebuffer,scene;
            byte[] bytes;
            int click,wheel;
            IntPtr pressed,hover,previousTarget;
            int previousClickTime;
            Point previousClick;
            Frame lastScene; Chart lastChart; HudInfo lastInfo;
            Point lastPoint;
            long lastPaint;
            bool dirty=true;
            readonly List<Layer> layers=new List<Layer>();
            sealed class Layer {internal IntPtr Window;internal Rectangle Bounds;internal Point Origin;}
            [StructLayout(LayoutKind.Sequential)] struct Rect {internal int Left,Top,Right,Bottom;}
            delegate bool EnumWindow(IntPtr window,IntPtr data);
            [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,uint flags,uint access,IntPtr security);
            [DllImport("user32",SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desktop);
            [DllImport("user32")] static extern bool CloseDesktop(IntPtr desktop);
            [DllImport("kernel32")] static extern uint GetCurrentThreadId();
            [DllImport("user32")] static extern bool EnumThreadWindows(uint thread,EnumWindow callback,IntPtr data);
            [DllImport("user32")] static extern bool IsWindowVisible(IntPtr window);
            [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr window);
            [DllImport("user32")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
            [DllImport("user32")] static extern bool GetClientRect(IntPtr window,out Rect rect);
            [DllImport("user32")] static extern bool GetWindowRect(IntPtr window,out Rect rect);
            [DllImport("user32")] static extern bool ScreenToClient(IntPtr window,ref Point p);
            [DllImport("user32")] static extern IntPtr ChildWindowFromPointEx(IntPtr parent,Point point,uint flags);
            [DllImport("user32")] static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
            [DllImport("user32")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
            [DllImport("user32")] static extern bool PostMessage(IntPtr window,int message,IntPtr w,IntPtr l);
            [DllImport("user32")] static extern IntPtr GetFocus();
            static IntPtr XY(Point point){return (IntPtr)((point.X&65535)|(point.Y<<16));}
            static bool Current(MemoryMappedViewAccessor v,int id){return v.ReadInt32(0)==NativeDeskMap.Magic && v.ReadInt32(4)!=0 && v.ReadInt32(68)==id;}
            internal static void Run(int pid,int generation){
                try{
                    using(var game=Process.GetProcessById(pid))
                    using(var map=MemoryMappedFile.OpenExisting(NativeDeskMap.Name(pid)))
                    using(var v=map.CreateViewAccessor())
                    using(var pixelMutex=new Mutex(false,NativeDeskMap.Name(pid)+".pixels"))
                    using(var renderThread=new Control()){
                        var dispatch=renderThread.Handle;
                        if(v.Capacity<NativeDeskMap.Pixels+4*NativeDeskMap.MaxPixels || !Current(v,generation))return;
                        var desktop=CreateDesktop("VoltexStudio-"+Guid.NewGuid().ToString("N"),IntPtr.Zero,IntPtr.Zero,0,0xc7,IntPtr.Zero);
                        if(desktop==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
                        try{
                            // The original UI runs on an undisplayed desktop. Its dialogs and focus stay there.
                            var ui=new Thread(delegate(){
                                try{
                                    if(!SetThreadDesktop(desktop))throw new System.ComponentModel.Win32Exception();
                                    using(var desk=new NativeDesk(v,pixelMutex,generation,renderThread)){desk.timer.Start();Application.Run();}
                                }catch(Exception e){Report(e);}
                            });
                            ui.SetApartmentState(ApartmentState.STA);
                            using(var mouse=new DeskMouse(pid,delegate(int x,int y){
                                if(Current(v,generation)){v.Write(48,x);v.Write(52,y);v.Write(44,unchecked(v.ReadInt32(44)+1));}
                            }))
                            using(var input=new Timer{Interval=16}){
                                if(mouse.Registered)v.Write(76,generation);
                                mouse.Wheel=delta=>v.Write(84,unchecked(v.ReadInt32(84)+delta));
                                ui.Start();
                                input.Tick+=delegate{
                                    if(!ui.IsAlive){input.Stop();if(Current(v,generation))v.Write(4,0);Application.ExitThread();return;}
                                    if(game.HasExited && Current(v,generation))v.Write(4,0);
                                    if(Current(v,generation)){
                                        mouse.Poll();v.Write(80,mouse.Held?1:0);
                                        mouse.EditKeys(v);
                                    }
                                };
                                input.Start();Application.Run();ui.Join();
                            }
                        }finally{CloseDesktop(desktop);}
                    }
                }catch(Exception e){Report(e);}
            }
            static void Report(Exception e){
                try{Directory.CreateDirectory(LocalTakes.Root);File.WriteAllText(Path.Combine(LocalTakes.Root,"native-workbench-error.txt"),e.ToString());}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            NativeDesk(MemoryMappedViewAccessor view,Mutex pixels,int generation,Control renderThread){
                this.renderThread=renderThread;
                this.view=view;this.pixels=pixels;this.generation=generation;
                click=view.ReadInt32(44);wheel=view.ReadInt32(84);view.Write(88,0);keySerial=view.ReadInt32(92);view.Write(100,keySerial);fullSerial=view.ReadInt32(104);
                studio=new Studio(null,true){StartPosition=FormStartPosition.Manual,Location=new Point(16,16),ShowInTaskbar=false,MinimumSize=Size.Empty};
                studio.nativeSnapshot=()=>canvas==null?null:new Bitmap(canvas);
                studio.FormClosed+=delegate{if(Current(view,generation))view.Write(4,0);};
                timer.Tick+=delegate{Tick();};
            }
            void Tick(){
                if(!Current(view,generation)){timer.Stop();Application.ExitThread();return;}
                view.Write(12,Environment.TickCount);
                try{
                    int dw=view.ReadInt32(16),dh=view.ReadInt32(20);if(dw<2 || dh<2)return;
                    double scale=Math.Min(1,Math.Min(1280.0/Math.Max(dw,dh),Math.Sqrt(NativeDeskMap.MaxPixels/((double)dw*dh))));
                    var size=new Size(Math.Max(2,(int)(dw*scale)),Math.Max(2,(int)(dh*scale)));
                    if(framebuffer==null || framebuffer.Size!=size){
                        if(canvas!=null)canvas.Dispose();if(framebuffer!=null)framebuffer.Dispose();
                        framebuffer=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppRgb);
                        // WinForms constrains top-level windows to this desktop's display. Match
                        // its aspect ratio even when the game outputs a different orientation.
                        var bounds=Screen.PrimaryScreen.Bounds;
                        double fit=Math.Min(1,Math.Min((bounds.Width-40.0)/size.Width,(bounds.Height-80.0)/size.Height));
                        canvas=new Bitmap(Math.Max(2,(int)(size.Width*fit)),Math.Max(2,(int)(size.Height*fit)),PixelFormat.Format32bppRgb);
                        bytes=new byte[size.Width*size.Height*4];studio.ClientSize=canvas.Size;dirty=true;
                    }
                    size=canvas.Size;
                    if(!studio.Visible && !studio.IsDisposed){studio.Show();studio.ClientSize=size;dirty=true;}
                    if(studio.IsDisposed || studio.WindowState==FormWindowState.Minimized){view.Write(4,0);return;}
                    Rect client,outer;
                    if(GetClientRect(studio.Handle,out client) && (client.Right!=size.Width || client.Bottom!=size.Height) && GetWindowRect(studio.Handle,out outer)){
                        SetWindowPos(studio.Handle,IntPtr.Zero,0,0,size.Width+outer.Right-outer.Left-client.Right,
                            size.Height+outer.Bottom-outer.Top-client.Bottom,0x16);
                        studio.PerformLayout();studio.PlaceWindowButtons();
                    }
                    CollectLayers();Input();
                    long now=Stopwatch.GetTimestamp();
                    int refresh=studio.running || layers.Count>1?60:12;
                    if(!dirty && now-lastPaint<Stopwatch.Frequency/refresh)return;
                    Capture();
                    dirty=!Publish();lastPaint=now;
                }catch(Exception e){Report(e);if(Current(view,generation))view.Write(4,0);}
            }
            void CollectLayers(){
                layers.Clear();var origin=studio.PointToScreen(Point.Empty);
                var windows=new List<IntPtr>();
                EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr w,IntPtr unused){
                    if(w!=studio.Handle && IsWindowVisible(w))windows.Add(w);return true;
                },IntPtr.Zero);
                layers.Add(new Layer{Window=studio.Handle,Bounds=new Rectangle(Point.Empty,canvas.Size),Origin=origin});
                windows.Reverse();
                foreach(var w in windows){
                    Rect r;if(!GetWindowRect(w,out r))continue;
                    int width=r.Right-r.Left,height=r.Bottom-r.Top;if(width<2 || height<2)continue;
                    int x=Math.Max(0,Math.Min(canvas.Width-width,r.Left-origin.X)),y=Math.Max(0,Math.Min(canvas.Height-height,r.Top-origin.Y));
                    layers.Add(new Layer{Window=w,Bounds=new Rectangle(x,y,width,height),Origin=new Point(r.Left,r.Top)});
                }
            }
            void Capture(){
                using(var g=Graphics.FromImage(canvas)){
                    IntPtr dc=g.GetHdc();try{PrintWindow(studio.Handle,dc,1);}finally{g.ReleaseHdc(dc);}
                    DrawGame(g);
                    for(int i=1;i<layers.Count;i++){
                        var layer=layers[i];var r=layer.Bounds;
                        var shutter=Control.FromHandle(layer.Window) as ShutterTransition;
                        if(shutter!=null){shutter.DrawInto(g,r.Location);continue;}
                        using(var surface=new Bitmap(Math.Min(r.Width,canvas.Width),Math.Min(r.Height,canvas.Height)))
                        using(var graphics=Graphics.FromImage(surface)){
                            dc=graphics.GetHdc();try{PrintWindow(layer.Window,dc,0);}finally{graphics.ReleaseHdc(dc);}
                            g.DrawImageUnscaled(surface,r.Location);
                        }
                    }
                }
            }
            void DrawGame(Graphics g){
                var game=studio.gameView;
                if(game==null || !game.Visible || game.Current==null || game.Width<2 || game.Height<2)return;
                if(scene==null || scene.Size!=game.Size){
                    if(scene!=null)scene.Dispose();lastScene=null;scene=new Bitmap(game.Width,game.Height,PixelFormat.Format32bppRgb);
                }
                // WGL needs a device context on the physical display. The visible layout and
                // the frame both come from the original GameView on the private desktop.
                var frame=game.Current;var skin=studio.gameSkin;var chart=game.Chart;var info=game.Info;
                if(lastScene==null || frame.Moving || frame.Time!=lastScene.Time || frame.Strict!=lastScene.Strict || frame.HiSpeed!=lastScene.HiSpeed || frame.FixedLane!=lastScene.FixedLane || chart!=lastChart || info!=lastInfo){
                    bool read=(bool)renderThread.Invoke((Func<bool>)delegate{
                        if(reader==null || skin!=readerSkin){
                            if(reader!=null)reader.Dispose();readerSkin=skin;reader=new GameView(skin);
                        }
                        reader.Chart=chart;reader.Info=info;return reader.ReadScene(scene,frame);
                    });
                    if(!read){game.UseStraightTrack();return;}
                    lastScene=frame;lastChart=chart;lastInfo=info;
                }
                var saved=g.Save();
                try{
                    for(Control c=game;c!=studio;c=c.Parent){
                        var parent=c.Parent;if(parent==null)return;
                        g.IntersectClip(studio.RectangleToClient(parent.RectangleToScreen(parent.ClientRectangle)));
                        foreach(Control sibling in parent.Controls){
                            if(sibling==c)break;
                            if(sibling.Visible)g.ExcludeClip(studio.RectangleToClient(parent.RectangleToScreen(sibling.Bounds)));
                        }
                    }
                    var box=studio.RectangleToClient(game.RectangleToScreen(game.ClientRectangle));
                    g.DrawImage(scene,new[]{new Point(box.Left,box.Bottom),new Point(box.Right,box.Bottom),new Point(box.Left,box.Top)});
                }finally{g.Restore(saved);}
            }
            IntPtr Target(Point canvasPoint,out Point screen){
                screen=Point.Empty;
                for(int i=layers.Count-1;i>=0;i--){
                    var layer=layers[i];if(!layer.Bounds.Contains(canvasPoint))continue;
                    if(!IsWindowEnabled(layer.Window))return IntPtr.Zero;
                    screen=new Point(canvasPoint.X-layer.Bounds.X+layer.Origin.X,canvasPoint.Y-layer.Bounds.Y+layer.Origin.Y);
                    var w=layer.Window;
                    while(true){
                        var p=screen;ScreenToClient(w,ref p);var child=ChildWindowFromPointEx(w,p,7);
                        if(child==IntPtr.Zero || child==w)return w;
                        w=child;
                    }
                }
                return IntPtr.Zero;
            }
            int keySerial,fullSerial;
            bool explicitEdit;
            void Input(){
                var focus=Control.FromHandle(GetFocus()) as TextBoxBase;
                view.Write(88,explicitEdit && focus!=null && focus.FindForm()==studio && !focus.ReadOnly && focus.Visible && focus.Enabled?1:0);
                if(view.ReadInt32(104)!=fullSerial){fullSerial=view.ReadInt32(104);studio.SetTrackFullscreen(!studio.trackFullscreen);dirty=true;}
                int key=view.ReadInt32(92);
                if(key!=keySerial){keySerial=key;view.Write(100,key);if(explicitEdit && focus!=null && !focus.ReadOnly){
                    int c=view.ReadInt32(96);
                    if(c==-1)focus.Paste();else if(c==-2)focus.SelectAll();
                    else if(c==-3){if(focus.SelectionLength==0 && focus.SelectionStart>0)focus.Select(focus.SelectionStart-1,1);focus.SelectedText="";}
                    else if(c>0)focus.SelectedText=((char)c).ToString();
                }}
                var point=Position(36);Point screen;var target=Target(point,out screen);
                if(target!=hover || point!=lastPoint){
                    if(hover!=target && hover!=IntPtr.Zero)PostMessage(hover,0x2a3,IntPtr.Zero,IntPtr.Zero);
                    var w=pressed!=IntPtr.Zero?pressed:target;if(w!=IntPtr.Zero)SendMouse(w,0x200,screen,pressed==IntPtr.Zero?0:1);
                    hover=target;lastPoint=point;dirty=true;
                }
                int serial=view.ReadInt32(44);
                if(serial!=click){
                    click=serial;point=Position(48);target=Target(point,out screen);
                    if(target!=IntPtr.Zero){
                        if(pressed!=IntPtr.Zero)Release(pressed,screen);
                        explicitEdit=Control.FromHandle(target) is TextBoxBase;
                        pressed=target;var btn=Control.FromHandle(target) as Button;
                        if(btn==null && !(Control.FromHandle(target) is WindowButtons)){
                            if(target!=studio.Handle && SendMessage(target,0x84,IntPtr.Zero,XY(screen)).ToInt32()==20){
                                pressed=IntPtr.Zero;PostMessage(target,0x10,IntPtr.Zero,IntPtr.Zero);
                            }else{
                                int now=Environment.TickCount;
                                bool twice=previousTarget==target && unchecked((uint)(now-previousClickTime))<=SystemInformation.DoubleClickTime &&
                                    Math.Abs(screen.X-previousClick.X)<=SystemInformation.DoubleClickSize.Width/2 && Math.Abs(screen.Y-previousClick.Y)<=SystemInformation.DoubleClickSize.Height/2;
                                previousTarget=twice?IntPtr.Zero:target;previousClick=screen;previousClickTime=now;
                                SendMouse(target,twice?0x203:0x201,screen,1);
                            }
                        }
                    }
                    dirty=true;
                }
                if(pressed!=IntPtr.Zero && view.ReadInt32(80)==0){
                    var w=pressed;pressed=IntPtr.Zero;Release(w,screen);dirty=true;
                }
                int next=view.ReadInt32(84),delta=unchecked(next-wheel);wheel=next;
                if(delta!=0 && target!=IntPtr.Zero){
                    PostMessage(target,0x20a,(IntPtr)(delta<<16),XY(screen));dirty=true;
                }
            }
            Point Position(int offset){return new Point(view.ReadInt32(offset)*canvas.Width/10000,view.ReadInt32(offset+4)*canvas.Height/10000);}
            static void Release(IntPtr w,Point screen){
                var control=Control.FromHandle(w);
                var caption=control as WindowButtons;
                if(caption!=null){var point=caption.PointToClient(screen);caption.BeginInvoke((Action)delegate{caption.ActivateAt(point);});return;}
                var btn=control as Button;
                if(btn!=null){
                    if(btn.Enabled && btn.Visible && btn.RectangleToScreen(btn.ClientRectangle).Contains(screen))
                        btn.BeginInvoke((Action)btn.PerformClick);
                }else SendMouse(w,0x202,screen,0);
            }
            static void SendMouse(IntPtr w,int message,Point screen,int flags){
                var p=screen;ScreenToClient(w,ref p);PostMessage(w,message,(IntPtr)flags,XY(p));
            }
            bool Publish(){
                var output=canvas;
                if(framebuffer.Size!=canvas.Size){
                    using(var g=Graphics.FromImage(framebuffer))g.DrawImage(canvas,new Rectangle(Point.Empty,framebuffer.Size));
                    output=framebuffer;
                }
                var data=output.LockBits(new Rectangle(Point.Empty,output.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                try{Marshal.Copy(data.Scan0,bytes,0,bytes.Length);}finally{output.UnlockBits(data);}
                try{if(!pixels.WaitOne(0))return false;}catch(AbandonedMutexException){}
                try{
                    if(!Current(view,generation))return false;
                    int seq=(view.ReadInt32(24)&~1)+2;
                    view.Write(24,seq-1);Thread.MemoryBarrier();
                    view.Write(28,output.Width);view.Write(32,output.Height);view.Write(72,generation);
                    view.WriteArray(NativeDeskMap.Pixels,bytes,0,bytes.Length);
                    Thread.MemoryBarrier();view.Write(24,seq);return true;
                }finally{pixels.ReleaseMutex();}
            }
            public void Dispose(){
                timer.Dispose();if(reader!=null)renderThread.Invoke((Action)reader.Dispose);
                if(!studio.IsDisposed)studio.Close();studio.Dispose();
                if(canvas!=null)canvas.Dispose();if(framebuffer!=null)framebuffer.Dispose();if(scene!=null)scene.Dispose();
            }
        }
    }
}
