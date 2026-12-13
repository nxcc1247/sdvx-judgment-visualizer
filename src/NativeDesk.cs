using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace VoltexScope {
    // A single top-down 32-bit surface is shared by GDI, OpenGL readback and the
    // publisher. Using its own HDC avoids GDI+'s temporary full-frame conversions.
    internal sealed class DeskSurface : IDisposable {
        internal readonly Size Size;
        internal readonly IntPtr Dc,Bits;
        internal readonly Bitmap Image;
        readonly IntPtr dib,previous;
        internal int Width {get{return Size.Width;}}
        internal int Height {get{return Size.Height;}}
        [StructLayout(LayoutKind.Sequential)] struct Header {
            public uint Length; public int W,H; public ushort Planes,Depth;
            public uint Compression,Bytes; public int DpiX,DpiY; public uint Colors,Important;
        }
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc,ref Header header,uint mode,out IntPtr bits,IntPtr section,uint offset);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] internal static extern int SaveDC(IntPtr dc);
        [DllImport("gdi32")] internal static extern bool RestoreDC(IntPtr dc,int state);
        [DllImport("gdi32")] internal static extern bool SetViewportOrgEx(IntPtr dc,int x,int y,IntPtr previous);
        [DllImport("gdi32")] static extern int IntersectClipRect(IntPtr dc,int x,int y,int right,int bottom);
        [DllImport("gdi32")] static extern int ExcludeClipRect(IntPtr dc,int x,int y,int right,int bottom);
        [DllImport("gdi32")] static extern bool BitBlt(IntPtr dc,int x,int y,int w,int h,IntPtr source,int sx,int sy,uint op);
        [DllImport("gdi32")] internal static extern bool GdiFlush();
        [DllImport("msvcrt",CallingConvention=CallingConvention.Cdecl,EntryPoint="memcpy")] internal static extern IntPtr CopyPixels(IntPtr dst,IntPtr src,UIntPtr bytes);
        internal DeskSurface(Size size){
            Size=size;var header=new Header{Length=40,W=size.Width,H=-size.Height,Planes=1,Depth=32};
            Dc=CreateCompatibleDC(IntPtr.Zero);
            try{
                dib=CreateDIBSection(Dc,ref header,0,out Bits,IntPtr.Zero,0);
                if(Dc==IntPtr.Zero || dib==IntPtr.Zero)throw new InvalidOperationException("无法创建工作台原生分辨率画面。");
                previous=SelectObject(Dc,dib);
                Image=new Bitmap(size.Width,size.Height,size.Width*4,System.Drawing.Imaging.PixelFormat.Format32bppRgb,Bits);
            }catch{Dispose();throw;}
        }
        internal void Clip(Rectangle r,bool exclude){
            if(exclude)ExcludeClipRect(Dc,r.Left,r.Top,r.Right,r.Bottom);else IntersectClipRect(Dc,r.Left,r.Top,r.Right,r.Bottom);
        }
        internal void CopyFrom(DeskSurface other,Point p){BitBlt(Dc,p.X,p.Y,other.Width,other.Height,other.Dc,0,0,0x00cc0020);}
        public void Dispose(){
            if(Image!=null)Image.Dispose();if(previous!=IntPtr.Zero)SelectObject(Dc,previous);
            if(dib!=IntPtr.Zero)DeleteObject(dib);if(Dc!=IntPtr.Zero)DeleteDC(Dc);
        }
    }

    internal partial class Studio {
        // Only the transport is specific to spice2x. Studio owns every page, layout and dialog.
        internal sealed class NativeDesk : IDisposable {
            readonly Studio studio;
            readonly MemoryMappedViewAccessor view;
            readonly Mutex pixels;
            readonly int generation;
            readonly Timer timer=new Timer{Interval=16};
            readonly Control renderThread;
            readonly EventWaitHandle displayEvent;
            RegisteredWaitHandle displayWait;
            int pendingFrame;
            bool inFrame;
            GameView reader;
            GameSkin readerSkin;
            DeskSurface canvas,scene;
            readonly int pixelBudget;
            readonly IntPtr destination;
            int click,wheel;
            IntPtr pressed,hover,previousTarget;
            int previousClickTime;
            Point previousClick;
            Frame lastScene; Chart lastChart; HudInfo lastInfo;
            bool stagePending;int lastStageMode=-1;
            Point lastPoint;
            long lastPaint;
            FrameCadence cadence;
            bool dirty=true,wholePage=true,displayPaced;
            bool published;
            long shownAt;
            readonly HashSet<Control> damaged=new HashSet<Control>();
            readonly HashSet<Control> watched=new HashSet<Control>();
            bool wasPopup;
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
                        if(v.Capacity<NativeDeskMap.Pixels+4*1280*720 || !Current(v,generation))return;
                        var desktop=CreateDesktop("VoltexStudio-"+Guid.NewGuid().ToString("N"),IntPtr.Zero,IntPtr.Zero,0,0xc7,IntPtr.Zero);
                        if(desktop==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
                        try{
                            // The original UI runs on an undisplayed desktop. Its dialogs and focus stay there.
                            var ui=new Thread(delegate(){
                                try{
                                    if(!SetThreadDesktop(desktop))throw new System.ComponentModel.Win32Exception();
                                    using(var desk=new NativeDesk(v,pixelMutex,generation,renderThread,pid)){desk.timer.Start();Application.Run();}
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
            NativeDesk(MemoryMappedViewAccessor view,Mutex pixels,int generation,Control renderThread,int gameId){
                this.renderThread=renderThread;
                pixelBudget=(int)Math.Min(NativeDeskMap.MaxPixels,(view.Capacity-NativeDeskMap.Pixels)/4);
                destination=IntPtr.Add(view.SafeMemoryMappedViewHandle.DangerousGetHandle(),checked((int)view.PointerOffset+NativeDeskMap.Pixels));
                this.view=view;this.pixels=pixels;this.generation=generation;
                click=view.ReadInt32(44);wheel=view.ReadInt32(84);view.Write(88,0);keySerial=view.ReadInt32(92);view.Write(100,keySerial);fullSerial=view.ReadInt32(104);
                studio=new Studio(null,true){StartPosition=FormStartPosition.Manual,Location=new Point(16,16),ShowInTaskbar=false,MinimumSize=Size.Empty,FormBorderStyle=FormBorderStyle.None};
                studio.nativeSnapshot=()=>canvas==null?null:new Bitmap(canvas.Image);
                try{displayEvent=EventWaitHandle.OpenExisting(NativeDeskMap.Name(gameId)+".frame");}catch(WaitHandleCannotBeOpenedException){}
                Watch(studio);
                // Studio selects the most recent replay or starts opening the library in Shown.
                studio.Shown+=delegate{shownAt=Stopwatch.GetTimestamp();};
                studio.FormClosed+=delegate{
                    if(Current(view,generation))view.Write(4,0);
                    // Destroy native combo handles before the private desktop tears down their parent.
                    // Otherwise WinForms can hang destroying the parking window in WM_DESTROY.
                    foreach(var c in new List<Control>(watched))if(c is GameCombo && c.IsHandleCreated)c.Dispose();
                };
                timer.Tick+=delegate{Tick(false);};
            }
            void Watch(Control control){
                if(!watched.Add(control))return;
                control.Invalidated+=OnInvalidated;control.VisibleChanged+=OnLayoutChanged;control.SizeChanged+=OnLayoutChanged;
                control.LocationChanged+=OnLayoutChanged;control.ControlAdded+=OnAdded;control.ControlRemoved+=OnRemoved;
                foreach(Control child in control.Controls)Watch(child);
            }
            void OnAdded(object sender,ControlEventArgs e){Watch(e.Control);wholePage=true;}
            void OnRemoved(object sender,ControlEventArgs e){Unwatch(e.Control);wholePage=true;}
            void Unwatch(Control c){
                if(!watched.Remove(c))return;
                c.Invalidated-=OnInvalidated;c.VisibleChanged-=OnLayoutChanged;c.SizeChanged-=OnLayoutChanged;
                c.LocationChanged-=OnLayoutChanged;c.ControlAdded-=OnAdded;c.ControlRemoved-=OnRemoved;
                damaged.Remove(c);foreach(Control child in c.Controls)Unwatch(child);
            }
            void OnLayoutChanged(object sender,EventArgs e){wholePage=true;}
            void OnInvalidated(object sender,InvalidateEventArgs e){
                var c=(Control)sender;
                if(c.Visible && c!=studio.gameView)damaged.Add(c);
            }
            void Pace(bool enable){
                if(enable==displayPaced)return;
                displayPaced=enable;
                if(displayEvent==null){
                    if(enable)DisplayClock.Add(DisplayFrame);else DisplayClock.Remove(DisplayFrame);
                }else if(enable){
                    displayWait=ThreadPool.RegisterWaitForSingleObject(displayEvent,(state,timeout)=>{
                        if(Interlocked.CompareExchange(ref pendingFrame,1,0)!=0)return;
                        try{studio.BeginInvoke((Action)delegate{try{if(displayPaced && !studio.IsDisposed)DisplayFrame();}finally{Interlocked.Exchange(ref pendingFrame,0);}});}
                        catch(InvalidOperationException){Interlocked.Exchange(ref pendingFrame,0);}
                    },null,Timeout.Infinite,false);
                    view.Write(112,1);
                }else{
                    if(Current(view,generation))view.Write(112,0);
                    if(displayWait!=null){displayWait.Unregister(null);displayWait=null;}
                }
            }
            void DisplayFrame(){Tick(true);}
            void Tick(bool displayFrame){
                if(!Current(view,generation)){timer.Stop();Application.ExitThread();return;}
                if(inFrame)return;inFrame=true;
                view.Write(12,Environment.TickCount);
                try{
                    int dw=view.ReadInt32(16),dh=view.ReadInt32(20);if(dw<2 || dh<2)return;
                    double scale=Math.Min(1,Math.Min(8192.0/Math.Max(dw,dh),Math.Sqrt(pixelBudget/((double)dw*dh))));
                    var size=new Size(Math.Max(2,(int)(dw*scale)),Math.Max(2,(int)(dh*scale)));
                    if(canvas==null || canvas.Size!=size){
                        if(canvas!=null)canvas.Dispose();
                        canvas=new DeskSurface(size);studio.ClientSize=size;dirty=true;wholePage=true;
                    }
                    if(!studio.Visible && !studio.IsDisposed){studio.Show();studio.ClientSize=size;dirty=true;}
                    if(studio.IsDisposed || studio.WindowState==FormWindowState.Minimized){view.Write(4,0);return;}
                    Rect client,outer;
                    if(GetClientRect(studio.Handle,out client) && (client.Right!=size.Width || client.Bottom!=size.Height) && GetWindowRect(studio.Handle,out outer)){
                        SetWindowPos(studio.Handle,IntPtr.Zero,0,0,size.Width+outer.Right-outer.Left-client.Right,
                            size.Height+outer.Bottom-outer.Top-client.Bottom,0x16);
                        studio.PerformLayout();studio.PlaceWindowButtons();
                    }
                    long now=Stopwatch.GetTimestamp();
                    if(!published && IsWindowEnabled(studio.Handle)){
                        if(shownAt==0)return;
                        // Leave SDVX visible through the initial scan. A slow drive still exposes
                        // the library controls, and a modal startup error can be dismissed immediately.
                        if((studio.browser.Visible || studio.waitingForCatalog!=null) && studio.browser.Loading &&
                            now-shownAt<3*Stopwatch.Frequency)return;
                    }
                    CollectLayers();
                    if(published)Input();
                    bool animate=studio.running || (layers.Count>1 && Control.FromHandle(layers[layers.Count-1].Window) is ShutterTransition);
                    Pace(animate);
                    // The game requests a frame at Present. Keep polling input and the lease, but do
                    // not start a second animated capture from the input timer between game frames.
                    if(animate && displayEvent!=null && !displayFrame && !wholePage)return;
                    if(!dirty && !wholePage && !displayFrame && now-lastPaint<Stopwatch.Frequency/(animate?12:16))return;
                    if(!animate && !dirty && !wholePage && damaged.Count==0 && layers.Count==1 && !wasPopup &&
                        !stagePending && (studio.gameView==null || !studio.gameView.Visible || lastStageMode==GameScene.StageMode))return;
                    if(!cadence.Due(now))return;
                    Capture();
                    if(studio.gameView!=null && studio.gameView.Visible && studio.gameView.Failed){
                        studio.UpdateView();wholePage=true;return;
                    }
                    if(!published){
                        click=view.ReadInt32(44);wheel=view.ReadInt32(84);fullSerial=view.ReadInt32(104);
                    }
                    dirty=!Publish();lastPaint=now;
                    if(!dirty)published=true;
                }catch(Exception e){Report(e);if(Current(view,generation))view.Write(4,0);}finally{inFrame=false;}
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
                // Paint only the original controls that changed. Rebuild the backing
                // image for geometry changes or a popup, which can cover multiple controls.
                bool popup=layers.Count>1;
                // Highway's refresh pacer uses Win32 invalidation, which does not raise
                // Control.Invalidated. Its two clock-driven views must paint each frame.
                if(studio.running){
                    if(studio.highway.Visible)damaged.Add(studio.highway);
                    if(studio.gameInputs.Visible)damaged.Add(studio.gameInputs);
                }
                if(wholePage || popup || wasPopup || damaged.Contains(studio) || damaged.Contains(studio.root) || damaged.Contains(studio.browser)){
                    PrintWindow(studio.Handle,canvas.Dc,1);
                }else{
                    foreach(var control in new List<Control>(damaged)){
                        if(!control.IsDisposed && control.IsHandleCreated && control.Visible)PaintControl(control);
                    }
                }
                damaged.Clear();wholePage=false;wasPopup=popup;
                DrawGame();
                if(!popup)return;
                using(var g=Graphics.FromImage(canvas.Image)){
                    IntPtr dc;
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
            void ClipTo(Control control){
                for(Control c=control;c!=studio;c=c.Parent){
                    var parent=c.Parent;if(parent==null)break;
                    canvas.Clip(studio.RectangleToClient(parent.RectangleToScreen(parent.ClientRectangle)),false);
                    foreach(Control sibling in parent.Controls){
                        if(sibling==c)break;
                        if(sibling.Visible)canvas.Clip(studio.RectangleToClient(parent.RectangleToScreen(sibling.Bounds)),true);
                    }
                }
            }
            void PaintControl(Control c){
                int saved=DeskSurface.SaveDC(canvas.Dc);
                try{
                    ClipTo(c);
                    var box=studio.RectangleToClient(c.RectangleToScreen(c.ClientRectangle));canvas.Clip(box,false);
                    DeskSurface.SetViewportOrgEx(canvas.Dc,box.X,box.Y,IntPtr.Zero);
                    SendMessage(c.Handle,0x0317,canvas.Dc,(IntPtr)0x1e); // WM_PRINT into the cached page
                }finally{DeskSurface.RestoreDC(canvas.Dc,saved);}
            }
            void DrawGame(){
                var game=studio.gameView;
                if(game==null || !game.Visible || game.Current==null || game.Width<2 || game.Height<2){stagePending=false;return;}
                if(scene==null || scene.Size!=game.Size){
                    if(scene!=null)scene.Dispose();lastScene=null;scene=new DeskSurface(game.Size);
                }
                // WGL needs a device context on the physical display. The visible layout and
                // the frame both come from the original GameView on the private desktop.
                var frame=game.Current;var skin=studio.gameSkin;var chart=game.Chart;var info=game.Info;
                if(lastScene==null || stagePending || lastStageMode!=GameScene.StageMode || frame.Moving || frame.Time!=lastScene.Time || frame.Strict!=lastScene.Strict || frame.HiSpeed!=lastScene.HiSpeed || frame.FixedLane!=lastScene.FixedLane || chart!=lastChart || info!=lastInfo){
                    bool read=(bool)renderThread.Invoke((Func<bool>)delegate{
                        if(reader==null || skin!=readerSkin){
                            if(reader!=null)reader.Dispose();readerSkin=skin;reader=new GameView(skin);
                        }
                        reader.Chart=chart;reader.Info=info;
                        bool ok=reader.ReadScene(scene.Size,scene.Bits,frame);
                        stagePending=ok && reader.Scene.StagePending;lastStageMode=GameScene.StageMode;
                        return ok;
                    });
                    if(!read){game.UseStraightTrack();return;}
                    lastScene=frame;lastChart=chart;lastInfo=info;
                }
                int saved=DeskSurface.SaveDC(canvas.Dc);
                try{
                    ClipTo(game);
                    var box=studio.RectangleToClient(game.RectangleToScreen(game.ClientRectangle));
                    canvas.CopyFrom(scene,box.Location);
                }finally{DeskSurface.RestoreDC(canvas.Dc,saved);}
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
                        pressed=target;var control=Control.FromHandle(target);
                        if(!(control is Button) && !(control is RadioButton) && !(control is WindowButtons)){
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
                var radio=control as RadioButton;
                if(btn!=null || radio!=null){
                    if(control.Enabled && control.Visible && control.RectangleToScreen(control.ClientRectangle).Contains(screen))
                        control.BeginInvoke(btn!=null?(Action)btn.PerformClick:(Action)radio.PerformClick);
                }else SendMouse(w,0x202,screen,0);
            }
            static void SendMouse(IntPtr w,int message,Point screen,int flags){
                var p=screen;ScreenToClient(w,ref p);PostMessage(w,message,(IntPtr)flags,XY(p));
            }
            bool Publish(){
                DeskSurface.GdiFlush();
                try{if(!pixels.WaitOne(0))return false;}catch(AbandonedMutexException){}
                try{
                    if(!Current(view,generation))return false;
                    int seq=(view.ReadInt32(24)&~1)+2;
                    view.Write(24,seq-1);Thread.MemoryBarrier();
                    view.Write(28,canvas.Width);view.Write(32,canvas.Height);view.Write(72,generation);
                    DeskSurface.CopyPixels(destination,canvas.Bits,(UIntPtr)(uint)(canvas.Width*canvas.Height*4));
                    Thread.MemoryBarrier();view.Write(24,seq);return true;
                }finally{pixels.ReleaseMutex();}
            }
            public void Dispose(){
                timer.Dispose();Pace(false);if(displayEvent!=null)displayEvent.Dispose();Unwatch(studio);
                if(reader!=null)renderThread.Invoke((Action)reader.Dispose);
                if(!studio.IsDisposed)studio.Close();studio.Dispose();
                if(canvas!=null)canvas.Dispose();if(scene!=null)scene.Dispose();
            }
        }
    }
}
