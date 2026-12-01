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
        [DllImport("user32")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string caption);
        [DllImport("user32")] static extern bool ChangeWindowMessageFilterEx(IntPtr h,uint msg,uint action,IntPtr previous);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32")] static extern bool AllowSetForegroundWindow(uint pid);
        const string ControlsTitle="VoltexStudio game controls", StudioTitle="SDVX 判定工作台";
        internal static readonly uint OpenReview=RegisterWindowMessage("VoltexStudio.OpenGameReview.1");
        static readonly uint ArrangePractice=RegisterWindowMessage("VoltexStudio.ShowPracticeWindows.1");
        static readonly uint PairDesk=RegisterWindowMessage("VoltexStudio.PairVisibleWorkbench.1");
        static readonly string AppPath=Application.ExecutablePath;
        static string KeyFile {get{return Path.Combine(LocalTakes.Root,"workspace-hotkey.txt");}}
        internal static string Shortcut(){
            try{if(File.Exists(KeyFile))return File.ReadAllText(KeyFile);}catch(IOException){}
            return "后台就绪后可用";
        }
        static bool Request(uint msg,IntPtr caller){
            IntPtr controls=FindWindowEx(new IntPtr(-3),IntPtr.Zero,null,ControlsTitle);
            if(controls==IntPtr.Zero)return false;
            uint pid;GetWindowThreadProcessId(controls,out pid);AllowSetForegroundWindow(pid);
            return PostMessage(controls,msg,caller,IntPtr.Zero);
        }
        internal static bool Pair(IntPtr ui){return Request(PairDesk,ui);}
        internal static bool FocusGame(){
            if(Request(ArrangePractice,IntPtr.Zero))return true;
            using(var game=GameRecorder.FindGame()){
                IntPtr h=game==null?IntPtr.Zero:ScreenPair.Find(game.Id,"- Main Screen",true);
                if(h==IntPtr.Zero)return false;
                if(ScreenPair.IsIconic(h))ScreenPair.ShowWindow(h,9);return SetForegroundWindow(h);
            }
        }
        internal static string LatestGame(){return LocalTakes.List().FirstOrDefault(p=>Path.GetFileName(p).Contains("  游戏  "));}
        readonly ScreenPair pair=new ScreenPair();
        readonly System.Windows.Forms.Timer monitor=new System.Windows.Forms.Timer{Interval=850};
        readonly GameRecorder recorder;
        IntPtr shown; Process game,starting;
        bool reviewOnOpen;
        bool? windowed;
        long nextProbe;
        internal GameWorkspace(){
            CreateHandle(new CreateParams{Caption=ControlsTitle,Parent=new IntPtr(-3)});
            ChangeWindowMessageFilterEx(Handle,ArrangePractice,1,IntPtr.Zero);
            ChangeWindowMessageFilterEx(Handle,PairDesk,1,IntPtr.Zero);
            recorder=new GameRecorder();
            monitor.Tick+=delegate{RefreshWindows(false);};
            BindHotkey();
            shown=FindStudio(IntPtr.Zero);
            if(shown!=IntPtr.Zero && !ScreenPair.IsIconic(shown)){monitor.Start();RefreshWindows(true);}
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
                    IntPtr h=ScreenPair.Find(p.Id,StudioTitle,false);
                    if(h!=IntPtr.Zero && (preferred==IntPtr.Zero || preferred==h))return h;
                }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            }
            return IntPtr.Zero;
        }
        void ForgetGame(bool restoreStudio){
            pair.Release(restoreStudio);
            if(game!=null){game.Dispose();game=null;}
            windowed=null;nextProbe=0;
        }
        void StopWatching(){
            ForgetGame(false);shown=IntPtr.Zero;monitor.Stop();reviewOnOpen=false;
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
                shown=ScreenPair.Find(starting.Id,StudioTitle,false);
                if(shown==IntPtr.Zero && !starting.HasExited)return;
                starting.Dispose();starting=null;
            }
            if(shown==IntPtr.Zero || !ScreenPair.IsWindow(shown) || ScreenPair.IsIconic(shown)){StopWatching();return;}
            if(game!=null && game.HasExited)ForgetGame(true);
            if(game==null)game=GameRecorder.FindGame();
            if(game!=null){
                IntPtr main=ScreenPair.Find(game.Id,"- Main Screen",true);
                if(main!=IntPtr.Zero){
                    if(!windowed.HasValue && Stopwatch.GetTimestamp()>=nextProbe){
                        windowed=ReadWindowMode(game);nextProbe=Stopwatch.GetTimestamp()+5*Stopwatch.Frequency;
                    }
                    if(windowed!=false)pair.Arrange(main,ScreenPair.Find(game.Id,"- Sub Screen",true),shown,force);
                }
            }
            if(reviewOnOpen){
                reviewOnOpen=false;SetForegroundWindow(shown);PostMessage(shown,OpenReview,IntPtr.Zero,IntPtr.Zero);
            }
        }
        protected override void WndProc(ref Message m){
            if((uint)m.Msg==PairDesk){
                IntPtr ui=FindStudio(m.WParam);
                if(ui!=IntPtr.Zero){shown=ui;monitor.Start();RefreshWindows(true);}
                return;
            }
            bool practice=(uint)m.Msg==ArrangePractice;
            if(m.Msg!=0x312 && !practice){base.WndProc(ref m);return;}
            if(!practice && shown!=IntPtr.Zero && ScreenPair.IsWindow(shown) && !ScreenPair.IsIconic(shown)){
                IntPtr main=pair.Main,sub=pair.Sub;pair.Release(true);
                ScreenPair.ShowWindow(shown,7);StopWatching();
                if(ScreenPair.IsWindow(main)){ScreenPair.RaiseGame(main,sub);SetForegroundWindow(main);}
                return;
            }
            shown=FindStudio(IntPtr.Zero);
            if(shown==IntPtr.Zero && starting==null)starting=Process.Start(new ProcessStartInfo(AppPath,"--game-view"){UseShellExecute=false});
            if(shown!=IntPtr.Zero && ScreenPair.IsIconic(shown))ScreenPair.ShowWindow(shown,9);
            reviewOnOpen=!practice;monitor.Start();RefreshWindows(true);
            if(practice && pair.Main!=IntPtr.Zero)SetForegroundWindow(pair.Main);
        }
        internal static void Run(){
            bool owner;using(var single=new Mutex(true,@"Local\VoltexStudio.AutomaticRecorder",out owner)){
                if(!owner)return;Directory.CreateDirectory(LocalTakes.Root);
                using(var window=new GameWorkspace())Application.Run();
            }
        }
        public void Dispose(){
            monitor.Dispose();ForgetGame(true);if(starting!=null)starting.Dispose();
            UnregisterHotKey(Handle,1);DestroyHandle();recorder.Dispose();
        }
    }
}
