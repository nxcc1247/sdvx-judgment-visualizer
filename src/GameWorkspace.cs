using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class GameWorkspace : NativeWindow, IDisposable {
        [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
        [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h,int id);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr h,int mode);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [StructLayout(LayoutKind.Sequential)] struct Bounds {public int Left,Top,Right,Bottom;}
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out Bounds rect);
        [DllImport("user32")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string caption);
        [DllImport("user32")] static extern bool ChangeWindowMessageFilterEx(IntPtr h,uint msg,uint action,IntPtr previous);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32")] static extern bool AllowSetForegroundWindow(uint pid);
        const string ControlsTitle="VoltexStudio game controls";
        internal static readonly uint OpenReview=RegisterWindowMessage("VoltexStudio.OpenGameReview.1");
        static readonly uint ArrangePractice=RegisterWindowMessage("VoltexStudio.ShowPracticeWindows.1");
        internal static bool FocusGame(){
            IntPtr controls=FindWindowEx(new IntPtr(-3),IntPtr.Zero,null,ControlsTitle);
            if(controls!=IntPtr.Zero){
                uint pid;GetWindowThreadProcessId(controls,out pid);AllowSetForegroundWindow(pid);
                if(PostMessage(controls,ArrangePractice,IntPtr.Zero,IntPtr.Zero))return true;
            }
            using(var game=GameRecorder.FindGame()){
                if(game==null || game.MainWindowHandle==IntPtr.Zero)return false;
                IntPtr h=game.MainWindowHandle;if(IsIconic(h))ShowWindow(h,9);
                return SetForegroundWindow(h);
            }
        }
        internal static string LatestGame(){
            return LocalTakes.List().FirstOrDefault(p=>Path.GetFileName(p).Contains("  游戏  "));
        }
        static readonly string AppPath=Application.ExecutablePath;
        IntPtr shown,dockedGame;Bounds original;
        readonly System.Windows.Forms.Timer restoreTimer=new System.Windows.Forms.Timer{Interval=800};
        bool busy;
        readonly GameRecorder recorder;
        internal GameWorkspace(){
            CreateHandle(new CreateParams{Caption=ControlsTitle,Parent=new IntPtr(-3)});
            ChangeWindowMessageFilterEx(Handle,ArrangePractice,1,IntPtr.Zero);
            recorder=new GameRecorder();
            restoreTimer.Tick+=delegate{if(shown!=IntPtr.Zero && (!IsWindow(shown) || IsIconic(shown))){RestoreGame();shown=IntPtr.Zero;restoreTimer.Stop();}};
            if(!RegisterHotKey(Handle,1,0x4003,0x79))File.WriteAllText(Path.Combine(LocalTakes.Root,"hotkey-error.txt"),"Ctrl+Alt+F10 已被其他程序占用。");
        }
        void RestoreGame(){
            if(dockedGame!=IntPtr.Zero && IsWindow(dockedGame))
                SetWindowPos(dockedGame,IntPtr.Zero,original.Left,original.Top,original.Right-original.Left,original.Bottom-original.Top,0x14);
            dockedGame=IntPtr.Zero;
        }
        protected override void WndProc(ref Message m){
            bool practice=(uint)m.Msg==ArrangePractice;
            if((m.Msg==0x312 || practice) && !busy){busy=true;try{ShowWorkspace(practice);}finally{busy=false;}return;}
            base.WndProc(ref m);
        }
        void ShowWorkspace(bool practice){
            using(var game=GameRecorder.FindGame()){
                IntPtr gameWindow=game==null?IntPtr.Zero:game.MainWindowHandle;
                if(practice && gameWindow==IntPtr.Zero)return;
                if(practice && gameWindow!=IntPtr.Zero && IsIconic(gameWindow))ShowWindow(gameWindow,9);
                if(shown!=IntPtr.Zero && IsWindow(shown) && !IsIconic(shown)){
                    if(practice){if(gameWindow!=IntPtr.Zero)SetForegroundWindow(gameWindow);return;}
                    SetWindowPos(shown,new IntPtr(-2),0,0,0,0,0x13);ShowWindow(shown,6);shown=IntPtr.Zero;
                    RestoreGame();restoreTimer.Stop();
                    if(gameWindow!=IntPtr.Zero)SetForegroundWindow(gameWindow);return;
                }
                IntPtr window=IntPtr.Zero;
                foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppPath))){
                    using(p){try{if(p.MainWindowHandle!=IntPtr.Zero && p.MainModule.FileName.Equals(AppPath,StringComparison.OrdinalIgnoreCase)){
                        window=p.MainWindowHandle;break;}}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}}
                }
                if(window==IntPtr.Zero){
                    using(var p=Process.Start(new ProcessStartInfo(AppPath,"--game-view"){UseShellExecute=false})){
                        for(int i=0;i<80 && !p.HasExited;i++){p.Refresh();window=p.MainWindowHandle;if(window!=IntPtr.Zero)break;Thread.Sleep(50);}
                    }
                }
                if(window==IntPtr.Zero)return;
                var monitor=gameWindow==IntPtr.Zero?Screen.PrimaryScreen:Screen.FromHandle(gameWindow);
                var other=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName!=monitor.DeviceName);
                Rectangle area=(other??monitor).WorkingArea;
                bool portrait=area.Height>area.Width;
                int width=Math.Min(area.Width,other!=null?1060:portrait?area.Width:Math.Max(700,area.Width*55/100));
                int height=Math.Min(area.Height,other!=null?895:portrait?Math.Max(575,area.Height*42/100):area.Height);
                if(other==null && gameWindow!=IntPtr.Zero && !IsIconic(gameWindow) && GetWindowRect(gameWindow,out original)){
                    var gameArea=portrait?new Rectangle(area.X,area.Y,area.Width,area.Height-height):
                        new Rectangle(area.X,area.Y,area.Width-width,area.Height);
                    int ow=original.Right-original.Left,oh=original.Bottom-original.Top;
                    if(ow>0 && oh>0 && gameArea.Width>=180 && gameArea.Height>=180){
                        double scale=Math.Min(gameArea.Width/(double)ow,gameArea.Height/(double)oh);
                        int gw=(int)(ow*scale),gh=(int)(oh*scale);
                        if(SetWindowPos(gameWindow,IntPtr.Zero,gameArea.X+(gameArea.Width-gw)/2,gameArea.Y+(gameArea.Height-gh)/2,gw,gh,0x14))dockedGame=gameWindow;
                    }
                }
                ShowWindow(window,9);
                SetWindowPos(window,new IntPtr(-1),area.Right-width,area.Bottom-height,width,height,0x40);
                if(practice && gameWindow!=IntPtr.Zero)SetForegroundWindow(gameWindow);
                else{SetForegroundWindow(window);PostMessage(window,OpenReview,IntPtr.Zero,IntPtr.Zero);}
                shown=window;restoreTimer.Start();
            }
        }
        internal static void Run(){
            bool owner;
            using(var single=new Mutex(true,@"Local\VoltexStudio.AutomaticRecorder",out owner)){
                if(!owner)return;
                Directory.CreateDirectory(LocalTakes.Root);
                using(var window=new GameWorkspace())Application.Run();
            }
        }
        public void Dispose(){restoreTimer.Dispose();RestoreGame();UnregisterHotKey(Handle,1);DestroyHandle();recorder.Dispose();}
    }
}
