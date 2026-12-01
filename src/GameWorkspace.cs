using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml;

namespace VoltexScope {
    internal sealed class GameWorkspace : NativeWindow, IDisposable {
        [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
        [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h,int id);
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string caption);
        [DllImport("user32")] static extern bool ChangeWindowMessageFilterEx(IntPtr h,uint msg,uint action,IntPtr previous);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32")] static extern bool AllowSetForegroundWindow(uint pid);
        const string ControlsTitle="VoltexStudio game controls", StudioTitle="SDVX 判定工作台";
        internal static readonly uint EnterGameView=RegisterWindowMessage("VoltexStudio.EnterInteractiveView.1");
        internal static readonly uint LeaveGameView=RegisterWindowMessage("VoltexStudio.LeaveInteractiveView.1");
        internal static readonly uint ViewUnavailable=RegisterWindowMessage("VoltexStudio.InteractiveViewUnavailable.1");
        static readonly uint Viewport=RegisterWindowMessage("VoltexStudio.InteractiveViewport.1");
        static readonly string AppPath=Application.ExecutablePath;
        static string KeyFile {get{return Path.Combine(LocalTakes.Root,"workspace-hotkey.txt");}}
        internal static string Shortcut(){
            try{if(File.Exists(KeyFile))return File.ReadAllText(KeyFile);}catch(IOException){}
            return "后台就绪后可用";
        }
        internal static bool SetViewport(IntPtr caller,IntPtr surface){
            IntPtr controls=FindWindowEx(new IntPtr(-3),IntPtr.Zero,null,ControlsTitle);
            if(controls==IntPtr.Zero)return false;
            uint pid;GetWindowThreadProcessId(controls,out pid);AllowSetForegroundWindow(pid);
            return PostMessage(controls,Viewport,caller,surface);
        }

        internal static IntPtr GameWindow(string root){
            using(var game=GameRecorder.FindGame())try{
                if(game!=null && string.Equals(Path.GetDirectoryName(game.MainModule.FileName),Path.GetFullPath(root).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
                    return GamePicture.Find(game.Id,"- Main Screen",true);
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            return IntPtr.Zero;
        }
        internal static bool FocusGame(string root){
            IntPtr h=GameWindow(root);
            if(h==IntPtr.Zero)return false;
            if(GamePicture.IsIconic(h))GamePicture.ShowWindow(h,9);
            SetForegroundWindow(h);
            return GetForegroundWindow()==h;
        }
        internal static string LatestGame(){return LocalTakes.List().FirstOrDefault(p=>Path.GetFileName(p).Contains("  游戏  "));}
        readonly GamePicture picture=new GamePicture();
        readonly System.Windows.Forms.Timer monitor=new System.Windows.Forms.Timer{Interval=350};
        readonly GameRecorder recorder;
        IntPtr shown,surface; Process game,starting;
        bool enterPending,focusOnEnter,reportedUnavailable;
        bool? windowed;
        long nextProbe;
        internal GameWorkspace(){
            CreateHandle(new CreateParams{Caption=ControlsTitle,Parent=new IntPtr(-3)});
            ChangeWindowMessageFilterEx(Handle,Viewport,1,IntPtr.Zero);
            recorder=new GameRecorder();monitor.Tick+=delegate{RefreshWindows(false);};BindHotkey();
        }
        void BindHotkey(){
            var used=new HashSet<int>();
            string config=ControllerBindings.FindFile();
            if(config!=null)try{
                var doc=new XmlDocument{XmlResolver=null};
                using(var r=XmlReader.Create(config,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit}))doc.Load(r);
                foreach(XmlElement b in doc.SelectNodes("//game[@name='Sound Voltex']//*[@vkey] | //overlay//*[@vkey] | //keypad//*[@vkey]")){
                    int k;if(int.TryParse(b.GetAttribute("vkey"),out k))used.Add(k);
                }
            }catch(XmlException){}catch(IOException){}catch(UnauthorizedAccessException){}
            string label="没有可用组合键";
            foreach(var chord in new[]{new {Mods=6u,Text="Ctrl + Shift + ",Keys=new[]{16,160,161,17,162,163}},
                                       new {Mods=3u,Text="Ctrl + Alt + ",Keys=new[]{17,162,163,18,164,165}},
                                       new {Mods=5u,Text="Alt + Shift + ",Keys=new[]{16,160,161,18,164,165}}}){
                if(chord.Keys.Any(used.Contains))continue;
                foreach(char key in "JUYK"){
                    if(used.Contains((int)key) || !RegisterHotKey(Handle,1,chord.Mods|0x4000,key))continue;
                    label=chord.Text+key;break;
                }
                if(label!="没有可用组合键")break;
            }
            File.WriteAllText(KeyFile,label);
        }
        static IntPtr FindStudio(IntPtr preferred){
            foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppPath))){
                using(p)try{
                    if(!p.MainModule.FileName.Equals(AppPath,StringComparison.OrdinalIgnoreCase))continue;
                    IntPtr h=GamePicture.Find(p.Id,StudioTitle,false);
                    if(h!=IntPtr.Zero && (preferred==IntPtr.Zero || preferred==h))return h;
                }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            }
            return IntPtr.Zero;
        }
        void ForgetGame(){
            picture.Release();
            if(game!=null){game.Dispose();game=null;}
            windowed=null;nextProbe=0;
        }
        void Leave(bool minimize){
            IntPtr main=picture.Main,sub=picture.Sub;
            ForgetGame();monitor.Stop();
            if(GamePicture.IsWindow(shown)){
                PostMessage(shown,LeaveGameView,IntPtr.Zero,IntPtr.Zero);
                if(minimize)GamePicture.ShowWindow(shown,7);
            }
            if(minimize && GamePicture.IsWindow(main)){GamePicture.RaiseGame(main,sub);SetForegroundWindow(main);}
            shown=surface=IntPtr.Zero;enterPending=focusOnEnter=reportedUnavailable=false;
        }
        // The D3D9 parameters printed before spice2x overrides them still say Windowed: 0.
        // Read the effective launcher switch or the final swap-chain mode instead.
        static bool? ReadWindowMode(Process p){
            try{
                var file=Path.Combine(Path.GetDirectoryName(p.MainModule.FileName),"log.txt");
                if(File.GetLastWriteTime(file)<p.StartTime.AddSeconds(-2))return null;
                using(var fs=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var r=new StreamReader(fs)){
                    string line;for(int i=0;i<6000 && (line=r.ReadLine())!=null;i++){
                        if(line.Trim()=="-w" || line.Contains("swap chain for windowed mode") || line.Contains("disabling adapter group device in windowed mode"))return true;
                        if(line.Contains("swap chain for fullscreen mode"))return false;
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            return null;
        }
        void RefreshWindows(bool force){
            if(starting!=null){
                shown=GamePicture.Find(starting.Id,StudioTitle,false);
                if(shown==IntPtr.Zero && !starting.HasExited)return;
                starting.Dispose();starting=null;
            }
            if(!GamePicture.IsWindow(shown) || GamePicture.IsIconic(shown)){Leave(false);return;}
            if(game!=null && game.HasExited){ForgetGame();reportedUnavailable=false;}
            if(game==null)game=GameRecorder.FindGame();
            IntPtr main=game==null?IntPtr.Zero:GamePicture.Find(game.Id,"- Main Screen",true);
            if(enterPending){
                enterPending=false;SetForegroundWindow(shown);
                PostMessage(shown,EnterGameView,main,IntPtr.Zero);
                return;
            }
            if(main!=IntPtr.Zero && !windowed.HasValue && Stopwatch.GetTimestamp()>=nextProbe){
                windowed=ReadWindowMode(game);nextProbe=Stopwatch.GetTimestamp()+5*Stopwatch.Frequency;
            }
            if(main==IntPtr.Zero || windowed==false){
                picture.Release();
                if(!reportedUnavailable){PostMessage(shown,ViewUnavailable,main,IntPtr.Zero);reportedUnavailable=true;}
                return;
            }
            if(reportedUnavailable){reportedUnavailable=false;PostMessage(shown,EnterGameView,main,IntPtr.Zero);}
            if(surface!=IntPtr.Zero || picture.Main!=IntPtr.Zero){
                picture.Display(main,GamePicture.Find(game.Id,"- Sub Screen",true),shown,surface,force);
                if(surface!=IntPtr.Zero && focusOnEnter){focusOnEnter=false;SetForegroundWindow(main);}
            }
        }
        protected override void WndProc(ref Message m){
            if((uint)m.Msg==Viewport){
                if(shown!=IntPtr.Zero && m.WParam==shown && (m.LParam==IntPtr.Zero || GamePicture.GetAncestor(m.LParam,2)==shown)){
                    surface=m.LParam;RefreshWindows(true);
                }
                return;
            }
            if(m.Msg!=0x312){base.WndProc(ref m);return;}
            if(starting!=null)return;
            if(shown!=IntPtr.Zero && !GamePicture.IsIconic(shown)){Leave(true);return;}
            if(shown!=IntPtr.Zero)Leave(false);
            shown=FindStudio(IntPtr.Zero);
            if(shown==IntPtr.Zero)starting=Process.Start(new ProcessStartInfo(AppPath,"--game-view"){UseShellExecute=false});
            else if(GamePicture.IsIconic(shown))GamePicture.ShowWindow(shown,9);
            enterPending=focusOnEnter=true;monitor.Start();RefreshWindows(true);
        }
        internal static void Run(){
            bool owner;using(var single=new Mutex(true,@"Local\VoltexStudio.AutomaticRecorder",out owner)){
                if(!owner)return;Directory.CreateDirectory(LocalTakes.Root);
                using(var window=new GameWorkspace())Application.Run();
            }
        }
        public void Dispose(){
            Leave(false);monitor.Dispose();if(starting!=null)starting.Dispose();
            UnregisterHotKey(Handle,1);DestroyHandle();recorder.Dispose();
        }
    }
}
