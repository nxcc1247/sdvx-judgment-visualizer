using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoltexScope {
    internal partial class Studio : Form, IMessageFilter {
        readonly Highway highway=new Highway{WorkbenchCanvas=true,DetachedInputs=true};
        readonly Highway gameInputs=new Highway{InputOnly=true,Visible=false,AccessibleName="悬浮实际按键副轨",Text="悬浮实际按键副轨"};
        GameSkin gameSkin;GameView gameView;string skinRoot;
        object hudChart;string hudTitle,hudMode;bool hudStored;
        readonly Panel trackHost=new Panel{BackColor=Color.Black};
        readonly ReplayPage root=new ReplayPage();
        readonly GameButton settings=new GameButton("设置"),softwareButton=new GameButton("软件设置");
        readonly SongBrowser browser;
        bool gameDesk,showingGame;
        readonly FlowLayoutPanel gameTools=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            WrapContents=false,Padding=new Padding(4),BackColor=Palette.Panel};
        IntPtr gameWindow;
        long showToolsUntil;
        Rectangle normalBounds,toolsBounds;
        FormWindowState normalState;
        readonly Button pictureButton=new GameButton("");
        readonly SongAudio music=new SongAudio();
        bool musicPlaying;
        PracticeDialog practiceDialog;
        double previewFrom,previewUntil,timelineStart;
        string songTitle;
        Song currentSong;
        double Duration {get{return Math.Max(chart.EndOfTake,Math.Max(chart.Duration,music.Length));}}
        double Earliest {get{return Math.Min(chart.PlaybackStart,chart.Keys.Count==0?0:Math.Min(0,chart.Keys[0].Time));}}
        readonly TimelineBar seek=new TimelineBar();
        readonly SpeedStepper speed=new SpeedStepper();
        readonly ChoiceStrip speedMode=new ChoiceStrip("流速来源",new[]{"跟随游戏","自定义"});
        bool loadingSpeed;
        readonly Button eventsButton=new GameButton("");
        bool stored;
        readonly ChoiceStrip judgment=new ChoiceStrip("判定显示",new[]{"不显示 S-CRITICAL","显示 S-CRITICAL"}),inputSide=new ChoiceStrip("副轨位置",new[]{"右侧","左侧","隐藏"});
        readonly ChoiceStrip replayLabels=new ChoiceStrip("主轨判定文字",new[]{"隐藏","显示"}),
            timingWord=new ChoiceStrip("EARLY / LATE",new[]{"关闭","NEAR 以下","CRIT 以下"}),
            timingMs=new ChoiceStrip("毫秒偏差",new[]{"关闭","NEAR 以下","CRIT 以下","全部"}),
            timingPlace=new ChoiceStrip("偏移位置",new[]{"下方","标准","上方","最上方"}),
            scorePanel=new ChoiceStrip("右上角计分",new[]{"普通分","EX SCORE"}),
            constantSpeed=new ChoiceStrip("变速处理",new[]{"跟随变速","固定流速"}),
            chainDisplay=new ChoiceStrip("连击显示",new[]{"隐藏","显示"});
        readonly VolumeSlider studioVolume=new VolumeSlider();
        readonly System.Windows.Forms.Timer studioVolumeSave=new System.Windows.Forms.Timer{Interval=150};
        bool syncingStudioVolume;
        void ConfigureReplayDisplay(){
            var choices=new[]{replayLabels,timingWord,timingMs,timingPlace,scorePanel,constantSpeed,chainDisplay};
            string path=Path.Combine(LocalTakes.Root,"replay-display.txt");
            timingWord.SelectedIndex=timingMs.SelectedIndex=(int)TimingRange.Near;
            timingPlace.SelectedIndex=(int)TimingPosition.Standard;
            constantSpeed.SelectedIndex=0;
            chainDisplay.SelectedIndex=1;
            try{
                if(File.Exists(path)){
                    var values=File.ReadAllLines(path);
                    for(int i=0;i<Math.Min(values.Length,choices.Length);i++){
                        int value;if(int.TryParse(values[i],out value))choices[i].SelectedIndex=value;
                    }
                }
            }catch(IOException e){message=e.Message;}catch(UnauthorizedAccessException e){message=e.Message;}
            foreach(var choice in choices)choice.SelectedIndexChanged+=delegate{
                try{SoftwareOptions.WriteSettings(path,choices.Select(c=>c.SelectedIndex.ToString()).ToArray());}
                catch(IOException e){message=e.Message;}catch(UnauthorizedAccessException e){message=e.Message;}
                UpdateView();
            };
        }
        static readonly string[] TrackViews={"俯视直轨","游戏视角"};
        readonly ChoiceStrip replayView=new ChoiceStrip("回放轨道",TrackViews),previewView=new ChoiceStrip("演示轨道",TrackViews);
        readonly CheckBox lockInput=new ToggleSwitch("锁定手台"){AccessibleDescription="进入工作台时锁定手台"};
        readonly CheckBox muteGame=new ToggleSwitch("静音游戏"){AccessibleDescription="进入工作台时静音游戏"};
        readonly Label liveGuardStatus=new Label{AutoSize=true,Margin=new Padding(7,11,7,0),ForeColor=Palette.Muted};
        WorkspaceGuard guard;
        static string OptionsFile {get{return Path.Combine(LocalTakes.Root,"workspace-options.txt");}}
        int GuardOptions {get{return (lockInput.Checked?WorkspaceGuard.Input:0)|(muteGame.Checked?WorkspaceGuard.Audio:0);}}
        void GuardState(){
            if(guard!=null)guard.Update(GuardOptions|(Visible && !showingGame && WindowState!=FormWindowState.Minimized?WorkspaceGuard.VisibleWindow:0));
        }
        void OpenSoftwareSettings(){using(var dialog=new SoftwareDialog()){Motion.FadeIn(dialog);if(dialog.ShowDialog(this)==DialogResult.Abort)Close();else UpdateView();}}
        static void LoadFrameLimit(){
            try{var options=SoftwareOptions.Load();FrameCadence.Unlimited=options.UnlimitedFrames;GameScene.StageMode=options.StageMode;}
            catch(IOException){FrameCadence.Unlimited=false;}catch(UnauthorizedAccessException){FrameCadence.Unlimited=false;}
        }
        void SaveOptions(){
            GuardState();
            try{Directory.CreateDirectory(LocalTakes.Root);File.WriteAllLines(OptionsFile,new[]{GuardOptions.ToString(),(replayView.SelectedIndex==0?"0":"2"),(previewView.SelectedIndex==0?"0":"2")});}
            catch(IOException e){message=e.Message;}
            UpdateView();
        }
        long lastMusicPoll,lastUi;
        Action playbackFrame;
        static string SpeedFile {get{return Path.Combine(LocalTakes.Root,"speed.txt");}}
        static string JudgeFile {get{return Path.Combine(LocalTakes.Root,"judgment.txt");}}
        static string SideFile {get{return Path.Combine(LocalTakes.Root,"input-side.txt");}}
        readonly Button play=new PlayButton();readonly GameButton overlay=new GameButton(""),save=new GameButton("");
        readonly ChoiceStrip corner=new ChoiceStrip("悬浮窗位置",new[]{"右上","左上","右下","左下"});readonly GameCombo monitor=new GameCombo();
        readonly Timer timer=new Timer();
        Chart chart=Chart.Empty;
        bool Reviewing {get{return chart.Replay || chart.Estimated;}}
        string mode="本地选曲",message="";
        double baseTime=0,clockRate=1; long origin;
        bool running,adjusting,resumeAfterScrub;
        FrameChannel channel; Process hud;
        System.Threading.EventWaitHandle hudStop;
        string token;
        static readonly double Hz=Stopwatch.Frequency;
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        string lastGameTake;
        long statusChecked;
        readonly Dictionary<string,string> unreadableTakes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        bool choosingTake;
        Chart waitingForCatalog;
        bool OpenLatestGame(){
            if(choosingTake)return true;
            string path=GameWorkspace.LatestGame();
            if(path==null)return false;
            if(path==lastGameTake && !browser.Visible)return true;
            if(!unreadableTakes.ContainsKey(path) && LoadPath(path,true))return true;
            BrowseTakes();
            return lastGameTake!=null;
        }
        [StructLayout(LayoutKind.Sequential)] struct NativeRect {public int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
        WindowButtons windowButtons;
        readonly List<CaptionPassThrough> captionAreas=new List<CaptionPassThrough>();
        float Scale96 {get{return DeviceDpi/96f;}}
        int CaptionHeight {get{return browser!=null && browser.Visible?browser.HeaderBottom:root.HeaderBottom;}}
        // The system caption is folded into the client area; the side and bottom frames stay for resizing and snapping.
        bool ChromeMessage(ref Message m){
            if(FormBorderStyle==FormBorderStyle.None)return false;
            if(m.Msg==Chrome.WM_NCCALCSIZE && m.WParam!=IntPtr.Zero){
                var before=(NativeRect)Marshal.PtrToStructure(m.LParam,typeof(NativeRect));
                base.WndProc(ref m);
                var after=(NativeRect)Marshal.PtrToStructure(m.LParam,typeof(NativeRect));
                // A maximized window hangs its frame off every screen edge; the top keeps the same inset as the sides, which
                // DefWindowProc has just computed for this window's DPI. WindowState still reads Normal at this point of a maximize.
                after.Top=before.Top+(IsZoomed(Handle)?after.Left-before.Left:0);
                Marshal.StructureToPtr(after,m.LParam,false);m.Result=IntPtr.Zero;
                return true;
            }
            if(m.Msg==Chrome.WM_NCHITTEST){
                base.WndProc(ref m);
                if(m.Result.ToInt32()!=1)return true; // only client hits are reinterpreted
                var p=PointToClient(Chrome.Screen(m));int edge=(int)(6*Scale96);
                if(!IsZoomed(Handle) && p.Y<edge)
                    m.Result=(IntPtr)(p.X<edge?Chrome.HitTopLeft:p.X>=ClientSize.Width-edge?Chrome.HitTopRight:Chrome.HitTop);
                else if(p.Y<CaptionHeight)m.Result=(IntPtr)Chrome.HitCaption;
                return true;
            }
            return false;
        }
        void PlaceWindowButtons(){
            if(windowButtons==null)return;
            int w=(int)(138*Scale96),h=(int)(32*Scale96);
            windowButtons.SetBounds(ClientSize.Width-w,0,w,h);
            windowButtons.Visible=(nativePlayback || FormBorderStyle!=FormBorderStyle.None) && !trackFullscreen;windowButtons.BringToFront();windowButtons.Invalidate();
        }
        protected override void WndProc(ref Message m){
            // The renderer's private desktop can have a different orientation than
            // the game monitor. Allow its logical window to cover the entire target.
            if(nativePlayback && m.Msg==0x24 && m.LParam!=IntPtr.Zero){
                base.WndProc(ref m);
                Marshal.WriteInt32(m.LParam,24,0);Marshal.WriteInt32(m.LParam,28,0);
                Marshal.WriteInt32(m.LParam,32,8192);Marshal.WriteInt32(m.LParam,36,8192);
                return;
            }
            if(ChromeMessage(ref m))return;
            if(browser!=null && (uint)m.Msg==GameWorkspace.EnterGameView){
                if(trackFullscreen)SetTrackFullscreen(false);
                if(!gameDesk){
                    normalState=WindowState;normalBounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
                }
                gameDesk=true;GuardState();pictureButton.Visible=true;gameWindow=m.WParam;LayoutReplay();
                if(m.WParam!=IntPtr.Zero){
                    WindowState=FormWindowState.Normal;FormBorderStyle=FormBorderStyle.None;PlaceWindowButtons();
                    Bounds=Screen.FromHandle(m.WParam).Bounds;
                }
                if(practiceDialog==null){ClosePicture();if(!OpenLatestGame())ShowLibrary(false);}
                return;
            }
            if(browser!=null && (uint)m.Msg==GameWorkspace.LeaveGameView){
                if(trackFullscreen)SetTrackFullscreen(false);
                gameDesk=false;GuardState();gameWindow=IntPtr.Zero;ClosePicture();pictureButton.Visible=false;LayoutReplay();
                FormBorderStyle=FormBorderStyle.Sizable;PlaceWindowButtons();
                if(!normalBounds.IsEmpty)Bounds=normalBounds;
                if(WindowState!=FormWindowState.Minimized)WindowState=normalState;
                return;
            }
            if(browser!=null && (uint)m.Msg==GameWorkspace.ViewUnavailable){
                ClosePicture();message=m.WParam==IntPtr.Zero?"等待 SDVX 启动。":"当前为独占全屏。可在工作台查看回放，切回 SDVX 后使用副屏。";UpdateView();return;
            }
            base.WndProc(ref m);
            if(trackFullscreen && (m.Msg==0x007e || m.Msg==0x02e0) && !Disposing && IsHandleCreated){
                // Fit the borderless window after Windows applies the new display mode or DPI.
                BeginInvoke((Action)delegate{
                    if(trackFullscreen && !IsDisposed)Bounds=FullscreenScreen().Bounds;
                });
            }
        }
        [STAThread] static void Main(string[] args){
            int parent;if(args.Length==2 && args[0]=="--workspace-guard" && int.TryParse(args[1],out parent)){WorkspaceGuard.Run(parent);return;}
            if(args.Length==1 && args[0]=="--detect-library"){Environment.ExitCode=Library.DiscoverRoot(System.Threading.CancellationToken.None)==null?1:0;return;}
            if(args.Length==2 && args[0]=="--software-maintenance"){
                try{BackgroundTask.Configure(args[1]);}
                catch(Exception e){SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);GameMessage.Show(null,"软件维护",e.Message);Environment.ExitCode=1;}
                return;
            }
            SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            int gameId,generation;if(args.Length==3 && args[0]=="--native-workbench" && int.TryParse(args[1],out gameId) && int.TryParse(args[2],out generation)){NativeDesk.Run(gameId,generation);return;}
            if(args.Length==1 && args[0]=="--background"){GameWorkspace.Run();return;}
            Application.Run(new Studio(args.Length==1?args[0]:null));
        }
        readonly bool nativePlayback;
        Func<Bitmap> nativeSnapshot;
        public Studio(string file,bool nativePlayback=false) {
            this.nativePlayback=nativePlayback;
            highway.HostPaintsPlayback=gameInputs.HostPaintsPlayback=nativePlayback;LoadFrameLimit();
            SongAudio.MasterVolume=SoftwareOptions.Load().Volume; // one volume for previews, demos and replays
            uiScale=DeviceDpi/96f; // fixed pixel sizes below are written for 96 DPI
            if(file=="--game-started"){WindowState=FormWindowState.Minimized;file=null;}
            Text="SDVX 判定工作台";BackColor=ReplayArt.Page;ForeColor=Palette.Text;
            // The window and taskbar icon; build.ps1 embeds assets/logo/VoltexStudio.ico (a form without one shows the WinForms default).
            using(var s=typeof(Studio).Assembly.GetManifestResourceStream("VoltexStudio.ico"))if(s!=null)Icon=new Icon(s);
            Font=new Font("Microsoft YaHei UI",9); AutoScaleMode=AutoScaleMode.Dpi;
            StartPosition=FormStartPosition.CenterScreen;MinimumSize=new Size(700,575);
            // The replay page is laid out on a 16:9 design, so the first window is a 16:9 share of the screen.
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            float startWidth=Math.Min(area.Width-36,(area.Height-72)*16/9f)*.9f;
            ClientSize=new Size(Math.Max(700,(int)startWidth),Math.Max(575,(int)(startWidth*9/16)));
            // The play screen is drawn from the local game's own textures; without them the original tracks remain.
            trackHost.AccessibleName=trackHost.Text="谱面轨道";highway.AccessibleName=highway.Text="谱面与实际按键双轨";trackHost.Controls.AddRange(new Control[]{highway,gameInputs});
            trackHost.Resize+=delegate{LayoutTrackViews();};
            LoadSkin(Library.DefaultRoot());
            // A combo can still receive WM_PAINT while its parent handle is being torn down. The
            // font collection must outlive those controls, including on the private desktop.
            Disposed+=delegate{
                if(gameSkin==null)return;
                if(ReferenceEquals(UiSkin.Skin,gameSkin))UiSkin.Skin=null;
                gameSkin.Dispose();gameSkin=null;
            };
            libraryButton=Btn("本地选曲",delegate{OpenLibrary();});
            takesButton=Btn("我的回放",delegate{BrowseTakes();});
            StyleButton(softwareButton,"软件设置",delegate{OpenSoftwareSettings();});
            StyleButton(settings,"设置",delegate{ShowSettings(drawer!=1);});
            speed.Minimum=1;speed.Maximum=10;speed.DecimalPlaces=2;speed.Increment=.01m;
            speedMode.SelectedIndexChanged+=delegate{
                if(loadingSpeed)return;
                RememberSpeed(true);ApplyChartSpeed();UpdateView();
            };
            speed.ValueChanged+=delegate{if(!loadingSpeed && speedMode.SelectedIndex==1){RememberSpeed();UpdateView();}};
            ConfigureReplayDisplay();
            try{if(File.Exists(JudgeFile) && File.ReadAllText(JudgeFile)=="strict")judgment.SelectedIndex=1;}catch(IOException){}
            judgment.SelectedIndexChanged+=delegate{
                try{Directory.CreateDirectory(LocalTakes.Root);File.WriteAllText(JudgeFile,judgment.SelectedIndex==1?"strict":"normal");}
                catch(IOException e){message=e.Message;}UpdateView();
            };
            try{
                InputSide saved;
                if(File.Exists(SideFile) && Enum.TryParse(File.ReadAllText(SideFile),out saved) && Enum.IsDefined(typeof(InputSide),saved))
                    inputSide.SelectedIndex=(int)saved;
            }catch(IOException){}
            inputSide.SelectedIndexChanged+=delegate{
                landscapeSide=portraitSide=null;
                try{Directory.CreateDirectory(LocalTakes.Root);File.WriteAllText(SideFile,((InputSide)inputSide.SelectedIndex).ToString());}
                catch(IOException e){message=e.Message;}UpdateView();
            };
            previewView.SelectedIndex=1;
            int flags=3;bool savedView=false;
            try{if(File.Exists(OptionsFile)){
                var lines=File.ReadAllLines(OptionsFile);int value;
                if(lines.Length>0 && int.TryParse(lines[0],out value) && value>=0 && value<=3)flags=value;
                if(lines.Length>1 && int.TryParse(lines[1],out value) && value>=0 && value<=2){savedView=true;replayView.SelectedIndex=value==0?0:1;}
                if(lines.Length>2 && int.TryParse(lines[2],out value) && value>=0 && value<=2)previewView.SelectedIndex=value==0?0:1;
            }}catch(IOException){}
            if(!savedView)replayView.SelectedIndex=1;
            lockInput.Checked=(flags&1)!=0;muteGame.Checked=(flags&2)!=0;
            lockInput.CheckedChanged+=delegate{SaveOptions();};muteGame.CheckedChanged+=delegate{SaveOptions();};
            replayView.SelectedIndexChanged+=delegate{SaveOptions();};
            previewView.SelectedIndexChanged+=delegate{SaveOptions();};
            StyleButton(pictureButton,"游戏画面",delegate{if(showingGame)ClosePicture();else ShowGame();UpdateView();});pictureButton.Visible=false;
            StyleButton(save,"保存到本机",delegate{SaveLocal();});
            StyleButton(eventsButton,"按键明细 / 定位",delegate{ShowActions();});
            StyleButton(overlay,"打开悬浮窗",delegate{ToggleHud();});
            monitor.AccessibleName="悬浮窗显示器";
            monitor.Items.AddRange(Screen.AllScreens.Select((s,i)=>"显示器 "+(i+1)+(s.Primary?"（主）":"")).ToArray());monitor.SelectedIndex=0;
            StyleButton(play,"暂停",delegate{TogglePlay();});
            seek.ScrubbingChanged+=ScrubPlayback;
            seek.ValueChanged+=delegate{if(!adjusting)Seek(timelineStart+(Duration-timelineStart)*seek.Value/seek.Maximum);};
            BuildReplayPage();
            browser=new SongBrowser(PickSong,delegate{Transition(null,delegate{CloseLibrary();UpdateView();});},OpenFile,OpenSoftwareSettings){Visible=false};Controls.Add(browser);
            browser.LibraryLoaded+=delegate(string path){
                LoadSkin(path);
                if(chart.SongId!=0){
                    currentSong=browser.IndexedSong(chart.SongId);hudChart=null;
                    if(waitingForCatalog==chart){
                        waitingForCatalog=null;
                        AttachReplaySong(chart,currentSong,stored);UpdateView();
                    }
                }
            };
            browser.LibraryUnavailable+=delegate{
                if(waitingForCatalog==chart){message="未能匹配本机曲库，可继续观看回放。";UpdateView();}
            };
            AddGameTool("本地选曲",OpenLibrary);
            AddGameTool("我的回放",delegate{ClosePicture();BrowseTakes();});
            AddGameTool("谱面预览",delegate{ClosePicture();UpdateView();});
            AddGameTool("软件设置",OpenSoftwareSettings);
            AddGameTool("游戏联动设置",delegate{ClosePicture();CloseLibrary();ShowSettings(true,true);lockInput.Focus();});
            gameTools.Controls.Add(liveGuardStatus);
            gameTools.Visible=false;Controls.Add(gameTools);
            Application.AddMessageFilter(this);FormClosed+=delegate{Application.RemoveMessageFilter(this);};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(practiceDialog!=null && practiceDialog.Writing && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;return;}
                timer.Stop();DisplayClock.Remove(playbackFrame);if(guard!=null){guard.Dispose();guard=null;}ClosePicture();StopMusic();music.Dispose();CloseHud();
            };
            windowButtons=new WindowButtons(this){PageBelow=()=>browser.Visible?(Control)browser:root};Controls.Add(windowButtons);
            Resize+=delegate{GuardState();PlaceWindowButtons();};VisibleChanged+=delegate{GuardState();};
            browser.VisibleChanged+=delegate{PlaceWindowButtons();};
            Activated+=delegate{LoadFrameLimit();if(guard!=null)guard.FocusChanged();};
            Deactivate+=delegate{if(guard!=null)guard.FocusChanged();};
            // The start-up screen: the shutter is shut before the window first shows and opens on the first page.
            Load+=delegate{
                if(nativePlayback || gameDesk || file=="--game-view")return;
                if(StartPosition==FormStartPosition.CenterScreen)CenterToScreen(); // the cover is placed over the final position
                bootCover=ShutterTransition.Cover(this);
            };
            Shown+=delegate{if(!nativePlayback)guard=new WorkspaceGuard();GuardState();if(!gameDesk && file!="--game-view"){
                SetChart(chart,mode);if(file!=null && file!="--standalone")LoadPath(file);else if(!OpenLatestGame())ShowLibrary(false);}
                try{LocalTakes.MigrateLast();}catch(Exception e){message="旧回放迁移失败："+e.Message;}
                RevealWhenReady();};
            timer.Interval=16;timer.Tick+=delegate{UpdateView();};timer.Start();
            playbackFrame=PlaybackFrame;
        }
        ShutterTransition bootCover;
        // Opens the start-up shutter once the first page has painted under it. When that page is the song list still
        // reading the library, the doors wait for the library (at most 6 s), so they open on a finished page.
        void RevealWhenReady(){
            var cover=bootCover;bootCover=null;
            if(cover==null || cover.IsDisposed)return;
            Action open=delegate{if(!IsDisposed)Refresh();cover.Reveal();};
            if(!browser.Visible || !browser.Loading){open();return;}
            var limit=new Timer{Interval=6000};
            Action<string> loaded=null;Action unavailable=null;bool opened=false;
            Action done=delegate{
                if(opened)return;opened=true;
                limit.Stop();limit.Dispose();browser.LibraryLoaded-=loaded;browser.LibraryUnavailable-=unavailable;open();
            };
            loaded=delegate{done();};unavailable=delegate{done();};
            browser.LibraryLoaded+=loaded;browser.LibraryUnavailable+=unavailable;limit.Tick+=delegate{done();};limit.Start();
        }
        void LoadSkin(string path){
            if(string.IsNullOrEmpty(path) || (gameSkin!=null && string.Equals(path,skinRoot,StringComparison.OrdinalIgnoreCase)))return;
            GameSkin skin=null;
            try{skin=GameSkin.Open(path);}
            catch(IOException e){message="未能读取游戏素材："+e.Message;}
            catch(UnauthorizedAccessException e){message="未能读取游戏素材："+e.Message;}
            if(gameView!=null){gameView.Dispose();gameView=null;}
            if(gameSkin!=null)gameSkin.Dispose();
            UiSkin.Skin=gameSkin=skin;skinRoot=path;hudChart=null;
            if(gameSkin!=null){
                gameView=new GameView(gameSkin,nativePlayback){Visible=false,AccessibleName="游戏画面回放",Text="游戏画面回放"};
                trackHost.Controls.Add(gameView);
                LayoutTrackViews();
            }
            root.Relayout();
        }
        void AddGameTool(string name,Action action){
            var button=Btn(name,delegate{action();});
            button.Dock=DockStyle.None;button.AutoSize=true;button.MinimumSize=new Size(86,32);gameTools.Controls.Add(button);
        }
        void SetToolsVisible(bool visible){
            if(visible)gameTools.Location=new Point((ClientSize.Width-gameTools.Width)/2,0);
            if(gameTools.Visible==visible && Region!=null && (!visible || gameTools.Bounds==toolsBounds))return;
            gameTools.Visible=visible;
            if(visible)gameTools.BringToFront();
            toolsBounds=gameTools.Bounds;
            // The live screen underneath keeps native hit testing everywhere except the open toolbar.
            Region=new Region(visible?toolsBounds:Rectangle.Empty);TopMost=visible;
        }
        void UpdateGameTools(){
            if(WindowState==FormWindowState.Minimized)return;
            var bounds=Screen.FromHandle(gameWindow).Bounds;
            if(Bounds!=bounds)Bounds=bounds;
            IntPtr foreground=GameWorkspace.GetForegroundWindow();
            var mouse=PointToClient(Cursor.Position);
            long now=Stopwatch.GetTimestamp();
            if(ClientRectangle.Contains(mouse) && mouse.Y<8)showToolsUntil=Math.Max(showToolsUntil,now+Stopwatch.Frequency);
            if(guard!=null && (now<showToolsUntil || gameTools.Visible))liveGuardStatus.Text=guard.Status(GuardOptions);
            SetToolsVisible((foreground==gameWindow || foreground==Handle) &&
                (now<showToolsUntil || (gameTools.Visible && gameTools.Bounds.Contains(mouse))));
        }
        void ShowGame(){
            if(!gameDesk)return;
            if(running)TogglePlay();
            browser.LeaveLibrary();root.Visible=false;showingGame=true;GuardState();
            showToolsUntil=Stopwatch.GetTimestamp()+3*Stopwatch.Frequency;
            SetToolsVisible(true);GameWorkspace.SetGameView(Handle,true);UpdateView();
        }
        static float uiScale=1;
        static Button Btn(string text,EventHandler action){var b=new GameButton(text);StyleButton(b,text,action);return b;}
        string speedSource="";
        double fixedRecordedLane;
        double? manualSpeed;
        string ContextSpeedFile {get{return Path.Combine(LocalTakes.Root,Reviewing?"replay-speed.txt":"preview-speed.txt");}}
        double ReferenceBpm {get{return chart.ReferenceBpm>0?chart.ReferenceBpm:chart.Tempo==null?120:chart.Tempo.BpmAt(0);}}
        double LaneSetting(int mode,double value){
            double first=chart.Tempo==null?ReferenceBpm:chart.Tempo.BpmAt(0);
            return mode==0?value*ReferenceBpm/100:mode==1?value*ReferenceBpm/(100*first):mode==2?value/100:value;
        }
        void ApplyChartSpeed(){
            bool manual=false;
            double amount=5;manualSpeed=null;fixedRecordedLane=0;
            try{
                string file=File.Exists(ContextSpeedFile)?ContextSpeedFile:SpeedFile;
                if(File.Exists(file)){
                    var lines=File.ReadAllLines(file);double value;int legacy;
                    if(lines.Length>=2 && double.TryParse(lines[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out value) && value>0 && value<=3000){
                        if(int.TryParse(lines[0],out legacy) && legacy>=0 && legacy<=3){amount=LaneSetting(legacy,value);manual=legacy!=3;}
                        else{amount=value;manual=lines[0]=="manual";}
                        manualSpeed=amount;
                    }
                }
            }catch(IOException){}
            speedSource=manual?"自定义":"本机备用值";
            if(!manual){
                if(Reviewing && (chart.SpeedMode>=0 || chart.FixedLane>0 || chart.HiSpeed!=3)){
                    int mode=chart.SpeedMode>=0?chart.SpeedMode:chart.FixedLane>0?2:0;
                    double value=chart.SpeedMode>=0?chart.SpeedValue:chart.FixedLane>0?chart.FixedLane:chart.HiSpeed;
                    amount=LaneSetting(mode,value);if(mode==2)fixedRecordedLane=value;
                    speedSource="本局记录";
                }else{
                    string path=browser.LibraryRoot??Library.DefaultRoot();
                    double? hud=GameSpeed.Last(path),saved=hud??GameSpeed.Read(path);
                    if(saved.HasValue){amount=saved.Value;speedSource=hud.HasValue?"上次游戏画面":"游戏存档";}
                }
            }
            loadingSpeed=true;
            try{speedMode.SelectedIndex=manual?1:0;speed.Value=(decimal)Math.Round(Math.Max(1,Math.Min(10,amount)),2);speed.Enabled=manual;}
            finally{loadingSpeed=false;}
        }
        void RememberSpeed(bool changingMode=false){
            bool manual=speedMode.SelectedIndex==1;
            double value=changingMode && manual?manualSpeed??(double)speed.Value:(double)speed.Value;
            manualSpeed=value;
            try{Directory.CreateDirectory(LocalTakes.Root);File.WriteAllLines(ContextSpeedFile,new[]{manual?"manual":"auto",value.ToString("R",System.Globalization.CultureInfo.InvariantCulture)});}
            catch(IOException e){message=e.Message;}
        }
        void ShowActions(){
            if(chart.Actions.Count==0)return;
            if(running)TogglePlay();
            using(var f=new KeyLogDialog(chart.Actions)){
                Motion.FadeIn(f);
                if(f.ShowDialog(this)==DialogResult.OK && f.Chosen!=null){Seek(f.Chosen.Time);UpdateView();}
            }
        }
        static void StyleButton(Button b,string text,EventHandler action){
            b.Text=text;b.Cursor=Cursors.Hand;b.Click+=action;
            if(b is GameButton)return; // painted with the game's button frames
            b.FlatStyle=FlatStyle.Flat;b.BackColor=Palette.Panel;b.ForeColor=Palette.Text;b.FlatAppearance.BorderColor=Palette.Edge;
        }
        void OpenFile(){
            using(var dialog=new OpenFileDialog{Title="打开 SDVX 谱面或逐音符记录",Filter="谱面与记录|*.vox;*.csv|VOX 谱面|*.vox|CSV 记录|*.csv",
                RestoreDirectory=true}){
                string library=Library.DefaultRoot();
                if(library!=null)dialog.InitialDirectory=Path.Combine(library,"data","music");
                if(dialog.ShowDialog(this)==DialogResult.OK)LoadPath(dialog.FileName);
            }
        }
        void ClosePicture(){
            if(!showingGame)return;
            showingGame=false;gameTools.Visible=false;TopMost=false;Region=null;root.Visible=true;GuardState();
            if(gameDesk && !Disposing && WindowState!=FormWindowState.Minimized)GameWorkspace.SetGameView(Handle,false);
        }
        void OpenLibrary(){ShowLibrary(true);}
        void ShowLibrary(bool animate){
            ClosePicture();
            if(running)TogglePlay();
            // EnterLibrary brings the page to the front, so the window buttons are raised again afterwards.
            Action change=delegate{root.Visible=false;browser.EnterLibrary();PlaceWindowButtons();};
            if(animate && root.Visible)Transition(null,change);else change();
        }
        void CloseLibrary(){browser.LeaveLibrary();root.Visible=true;}
        void PickSong(Song song,SongChart selection,bool sectionOnly){
            try{
                var next=Readers.Load(selection.Path);
                next.CatalogChain=PreviewChain.CatalogChain(next,selection.MaxExScore);
                Action open=delegate{
                    next.SongId=song.Id;next.Background=song.Background;next.Difficulty=selection.Kind;
                    SetChart(next,"谱面预览",song);
                    songTitle=song.Title+"  ·  "+selection;
                    string audioIssue="";
                    try{music.Open(selection.Audio);}catch(Exception e){audioIssue=e.Message;}
                    CloseLibrary();
                    if(sectionOnly)OpenSectionPreview(song,selection);else TogglePlay();
                    if(audioIssue.Length>0)message=audioIssue;
                    UpdateView();
                };
                if(sectionOnly)open();
                else Transition(new ShutterCard{Title=song.Title,Artist=song.Artist??"",Kind=selection.Kind,
                    Level=selection.Level>0?selection.Level.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture):""},open);
            }catch(Exception e){GameMessage.Show(this,"载入曲目失败",e.Message);}
        }
        void OpenSectionPreview(Song song,SongChart selection){
            if(chart.Measures.Length<2){message="这份谱面缺少小节时间。";return;}
            using(var box=new PracticeDialog(browser.LibraryRoot,song,selection,chart,Font)){
                practiceDialog=box;
                try{
                    Motion.FadeIn(box);var result=box.ShowDialog(this);
                    if(result==DialogResult.Retry){
                        previewFrom=chart.Measures[box.First-1];previewUntil=Math.Min(Duration,chart.Measures[box.Last]);
                        mode="片段演示";running=true;Seek(previewFrom);
                    }
                }finally{practiceDialog=null;}
            }
        }
        bool LoadPath(string file,bool privateTake=false,bool playFromStart=false){
            Chart c;
            try{c=privateTake?LocalTakes.Open(file):Readers.Load(file);}
            catch(Exception e){
                if(privateTake){unreadableTakes[file]=e.Message;message="回放无法读取："+e.Message;}
                else GameMessage.Show(this,"打开失败",e.Message);
                return false;
            }
            unreadableTakes.Remove(file);
            if(!privateTake && c.SongId==0)Library.MatchInstalledVox(skinRoot,file,c);
            var song=c.SongId==0?null:browser.IndexedSong(c.SongId);
            CloseLibrary();SetChart(c,c.AutoTiming=="game"?"游戏逐拍判定":c.AutoTiming=="scene"?"游戏回放（场景粗对时）":c.AutoTiming=="matched"?"游戏回放（打击估算对时）":c.Estimated?"估算回放":c.Replay?"判定记录":"谱面预览",song);
            stored=privateTake;lastGameTake=privateTake?file:null;
            if(c.PracticeSound!="")OpenReplayAudio(LocalTakes.PracticeAudioPath(c.PracticeSound));
            if(c.SongId!=0 && browser.NeedsSong(c.SongId)){
                waitingForCatalog=c;message="正在后台匹配本机曲库…";browser.EnsureSong(c.SongId);
            }else AttachReplaySong(c,song,privateTake);
            if(playFromStart)TogglePlay();else UpdateView();
            return true;
        }
        void OpenReplayAudio(string path){
            if(string.IsNullOrEmpty(path))return;
            try{
                music.Open(path);
                if(running)Seek(At(Stopwatch.GetTimestamp()));
            }catch(Exception e){message="仅播放谱面，本机音轨无法打开。"+e.Message;}
        }
        void AttachReplaySong(Chart c,Song song,bool privateTake){
            var difficulty=song==null?null:song.Charts.FirstOrDefault(x=>x.Kind==c.Difficulty);
            // A take keeps the play times of the installed chart, so its lane camera and laser widths apply as they are.
            // Practice takes play a cut of the chart and keep the camera traced from their own lasers.
            Chart source=null;
            if(c.Replay && c.PracticeSound=="" && difficulty!=null)try{
                source=Readers.Load(difficulty.Path);
                if(!c.RestoreCameraFrom(source))source=null;
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(FormatException){} // the take still plays with the default camera
            if(privateTake && c.Estimated && source!=null){
                // Older takes lack the VOX judgement grid. Only restore it from an identical chart.
                if(c.Measures.Length==0 && c.Notes.Count==source.Notes.Count && c.Notes.Zip(source.Notes,(a,b)=>a.Lane==b.Lane && a.Time==b.Time && a.End==b.End && a.X==b.X && a.EndX==b.EndX).All(same=>same)){
                    c.Measures=source.Measures;
                    for(int i=0;i<c.Notes.Count;i++)c.Notes[i].TickBeats=source.Notes[i].TickBeats;
                    if(c.ReferenceBpm==0){c.Scroll=source.Scroll;c.ReferenceBpm=source.ReferenceBpm;}
                }
            }
            if(privateTake && c.Estimated && source!=null)c.CatalogChain=PreviewChain.CatalogChain(c,difficulty.MaxExScore);
            if(difficulty!=null){
                if(song.Background>=0)c.Background=song.Background;
                songTitle=song.Title+"  ·  "+difficulty;
                if(c.PracticeSound=="")OpenReplayAudio(difficulty.Audio);
            }
            if(c.PracticeSound=="" && c.SongId!=0 && (difficulty==null || string.IsNullOrEmpty(difficulty.Audio)))
                message="仅播放谱面，本机曲库未找到对应音轨。";
            else if(message=="正在后台匹配本机曲库…")message="已匹配本机曲库。";
            hudChart=null;
        }
        void SetChart(Chart value,string name,Song song=null){
            waitingForCatalog=null;ClosePicture();ShowSettings(false);
            clockRate=1;
            previewFrom=previewUntil=0;lastGameTake=null;StopMusic();music.Dispose();musicPlaying=false;songTitle=null;chart=value;stored=false;mode=name;
            currentSong=song;timelineStart=baseTime=value.PlaybackStart;running=false;origin=Stopwatch.GetTimestamp();
            if(value.ReferenceBpm==0 && value.Tempo!=null)value.ReferenceBpm=value.Tempo.DominantBpm(value.Duration);
            ApplyChartSpeed();LayoutReplay();
            message="在轨道上滚动滚轮可回看或前进，按住 Shift 可精细调整。";
            UpdateView();
        }
        double At(long stamp){return Math.Max(Earliest,baseTime+(running?(stamp-origin)/Hz*clockRate:0));}
        void StopMusic(){
            if(!musicPlaying)return;
            musicPlaying=false;
            try{music.Pause();}catch(IOException e){message=e.Message;}
        }
        void Seek(double t){
            // Widen the timeline when the player explicitly inspects an input recorded before the normal opening.
            if(t<timelineStart)timelineStart=Math.Min(Earliest,t);
            StopMusic();
            if(running && music.IsOpen && t>=0 && t<music.Length){
                try{music.Play(t,previewUntil);musicPlaying=true;}catch(IOException e){message=e.Message;}
            }
            baseTime=t;origin=Stopwatch.GetTimestamp();clockRate=1;lastMusicPoll=0;
        }
        void ScrubPlayback(bool starting){
            if(!trackFullscreen)return;
            if(starting){
                resumeAfterScrub=running;
                if(running){ReadMusicClock();baseTime=At(Stopwatch.GetTimestamp());running=false;StopMusic();}
                timer.Interval=24;
            }else{
                double end=previewUntil>0?previewUntil:Duration;
                if(resumeAfterScrub && baseTime<end){running=true;Seek(baseTime);}
                resumeAfterScrub=false;UpdateView();
            }
        }
        void ReadMusicClock(){
            if(!musicPlaying)return;
            try{
                long stamp=Stopwatch.GetTimestamp();if(stamp-lastMusicPoll<Hz*.16)return;
                double position=music.Position;stamp=Stopwatch.GetTimestamp();
                double predicted=At(stamp);
                // MCI reports discrete positions. Steer the continuous display clock
                // towards the audio without jumping a note backwards on a refresh.
                baseTime=predicted;origin=stamp;lastMusicPoll=stamp;
                clockRate=Math.Max(.5,Math.Min(1.15,1+(position-predicted)*.8));
                if(position>=music.Length-.025){musicPlaying=false;clockRate=1;}
            }catch(IOException e){StopMusic();message=e.Message;}
        }
        public bool PreFilterMessage(ref Message m){
            const int MouseWheel=0x020a;
            if(m.Msg!=MouseWheel || showingGame || !Enabled || !trackHost.Visible)return false;
            var target=Control.FromChildHandle(m.HWnd);
            if(target==null || target.FindForm()!=this)return false;
            long xy=m.LParam.ToInt64();
            var pointer=new Point(unchecked((short)xy),unchecked((short)(xy>>16)));
            if(!trackHost.RectangleToScreen(trackHost.ClientRectangle).Contains(pointer))return false;
            long buttons=m.WParam.ToInt64();
            double steps=unchecked((short)(buttons>>16))/120.0;
            if(steps==0)return false;
            double increment=(buttons&4)!=0?.025:.25;
            ReadMusicClock();double now=At(Stopwatch.GetTimestamp());
            PauseAt(now-steps*increment);return true;
        }
        void PauseAt(double t){
            running=false;Seek(Math.Max(Earliest,Math.Min(Duration,t)));UpdateView();
        }
        void TogglePlay(){
            if(chart==Chart.Empty)return;
            if(running){ReadMusicClock();baseTime=At(Stopwatch.GetTimestamp());running=false;StopMusic();}
            else{
                if(previewUntil>0 && (baseTime<previewFrom || baseTime>=previewUntil-.001))baseTime=previewFrom;
                else if(baseTime>=Duration-.001)timelineStart=baseTime=chart.PlaybackStart;
                running=true;Seek(baseTime);
            }
            UpdateView();
        }
        void SaveLocal(){
            try{LocalTakes.Save(chart,songTitle??chart.Title);stored=true;message="已保存到「我的回放」。";}
            catch(Exception e){message="保存失败："+e.Message;}
            UpdateView();
        }
        void BrowseTakes(){
            if(choosingTake)return;choosingTake=true;
            try{
                LocalTakes.MigrateLast();
                var paths=LocalTakes.List();
                if(paths.Length==0){message="还没有本机回放。启用自动录制后，在游戏里完成一局即可查看。";UpdateView();return;}
                using(var f=new ReplayListDialog(paths,unreadableTakes,p=>LoadPath(p,true,true),browser.TakeChartOf)){
                    Action<string> onLoaded=delegate{if(!f.IsDisposed)f.RefreshCatalog();};
                    browser.LibraryLoaded+=onLoaded;
                    browser.EnsureCatalog();
                    try{Motion.FadeIn(f);f.ShowDialog(this);}
                    finally{browser.LibraryLoaded-=onLoaded;}
                }
            }catch(Exception e){message="无法读取本机回放："+e.Message;}finally{choosingTake=false;}
        }
        uint foregroundPid;
        bool foregroundIsGame;
        bool GameHasDesktopFocus(){
            if(nativePlayback)return false;
            uint pid;GameWorkspace.GetWindowThreadProcessId(GameWorkspace.GetForegroundWindow(),out pid);
            if(pid!=foregroundPid){
                foregroundPid=pid;foregroundIsGame=false;
                if(pid!=0)try{
                    using(var p=Process.GetProcessById((int)pid)){
                        string name=p.ProcessName;
                        foregroundIsGame=(name.Equals("spice64",StringComparison.OrdinalIgnoreCase) || name.Equals("spice",StringComparison.OrdinalIgnoreCase)) && GameRecorder.GameRoot(p)!=null;
                    }
                }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            }
            return foregroundIsGame;
        }
        void UpdateView(){
            if(showingGame){timer.Interval=150;UpdateGameTools();return;}
            bool offscreen=WindowState==FormWindowState.Minimized || !root.Visible || GameHasDesktopFocus();
            timer.Interval=!offscreen && (running || (trackFullscreen && seek.Capture))?24:180;
            if(offscreen && channel==null){
                highway.SuspendPlayback();gameInputs.SuspendPlayback();
                if(gameView!=null)gameView.SuspendPlayback();
                DisplayClock.Remove(playbackFrame);
                if(!running)return;
            }
            if(Stopwatch.GetTimestamp()-statusChecked>Hz*2){
                statusChecked=Stopwatch.GetTimestamp();
                linkStatus.Set(0,guard==null?"":StatusValue(guard.Status(GuardOptions),""));
                try{linkStatus.Set(1,StatusValue(File.Exists(GameRecorder.StatusFile)?File.ReadAllText(GameRecorder.StatusFile):"尚未启用后台","自动录制"));}
                catch(IOException){} // the recorder is rewriting its status file; the next refresh reads it
                linkStatus.Set(2,StatusValue(GameWorkspace.Shortcut(),""));
            }
            ReadMusicClock();
            long frameStamp=Stopwatch.GetTimestamp();double now=At(frameStamp);
            if(running && previewUntil>0 && now>=previewUntil-.01){running=false;StopMusic();now=baseTime=previewUntil;}
            if(running && baseTime<0 && now>=0 && !musicPlaying && music.IsOpen)Seek(now);
            if(now>=Duration){
                running=false;StopMusic();now=baseTime=Duration;
            }
            if(offscreen && channel==null)return;
            double bpm=chart.Tempo==null?120:chart.Tempo.BpmAt(now);
            bool fixedScroll=constantSpeed.SelectedIndex==1;
            double hi=(double)speed.Value*100/ReferenceBpm;
            double lane=fixedScroll?(double)speed.Value*100:hi*(chart.Scroll==null?bpm:chart.Scroll.BpmAt(now));
            if(!fixedScroll && fixedRecordedLane>0){hi=fixedRecordedLane/bpm;lane=fixedRecordedLane;}
            bool review=Reviewing;
            bool game=(review?replayView:previewView).SelectedIndex==1 && gameView!=null && !gameView.Failed;
            var frame=new Frame{Time=now,Stamp=frameStamp,ClockRate=clockRate,Moving=running,Tempo=chart.Tempo,Scroll=chart.Scroll,HiSpeed=hi,Side=(InputSide)inputSide.SelectedIndex,
                Strict=judgment.SelectedIndex==1,KnobTargets=!chart.Replay && !chart.Estimated,
                HideReplayLabels=review && replayLabels.SelectedIndex==0,ExScoreMain=review && scorePanel.SelectedIndex==1,
                ShowChain=chainDisplay.SelectedIndex==1,
                TimingWord=(TimingRange)timingWord.SelectedIndex,TimingMs=(TimingRange)timingMs.SelectedIndex,
                TimingPlace=(TimingPosition)timingPlace.SelectedIndex,
                FixedLane=fixedScroll || fixedRecordedLane>0 || chart.Tempo==null?lane:0,Source=mode,
                Knobs=chart.KnobsAt(now),Mask=chart.MaskAt(now),Corner=corner.SelectedIndex,Monitor=monitor.SelectedIndex};
            var visible=chart.Visible(now-Math.Max(1.5,frame.Behind),now+frame.Ahead+.15).Take(4096).ToList();
            if(frame.KnobTargets){
                frame.PreviewChart=chart;frame.Mask=chart.PreviewMaskAt(now);frame.Knobs=chart.TargetKnobsAt(now);
            }
            frame.Notes=visible;
            if(!review && chart.PreviewChain.CatalogVerified)frame.PreviewChain=chart.PreviewChain;
            frame.Review=review;frame.ReplayChart=review?chart:null;var actions=chart.RecentActions(now,128);
            if(running)foreach(var a in actions)if(a.Down && a.Time>=now-.09)frame.TapMask|=1<<a.Lane;
            frame.ReadInputTrack(chart,false);
            var feedback=visible.Where(n=>n.Lane<6)
                .Select(n=>new {Note=n,Grade=frame.MissedHeads.Contains(n)?"MISS":n.Hit.HasValue?n.Feedback(frame.Strict):""})
                .Where(hit=>hit.Grade!="")
                .Select(hit=>new {hit.Note,Near=hit.Grade=="NEAR",Caption=hit.Grade=="NEAR"?hit.Note.NearTimingText():hit.Grade+
                    (hit.Grade=="MISS" && hit.Note.Offset.HasValue?"   "+Chart.TimingLabel(hit.Note.Offset.Value):"")})
                .Where(hit=>hit.Caption.Length>0)
                .Select(hit=>new {At=hit.Note.Hit??hit.Note.Time,hit.Near,Text=Chart.Lanes[hit.Note.Lane]+"   "+hit.Caption})
                .Concat(frame.LaserMisses.Select(m=>new {At=m.Time,Near=false,Text=Chart.Lanes[m.Lane]+"   MISS"}));
            var latest=feedback.Where(h=>h.At<=now && h.At>=now-1.5).OrderByDescending(h=>h.At).FirstOrDefault();
            frame.Latest=latest==null?"":latest.Text;
            frame.LatestIsNear=latest!=null && latest.Near;
            frame.KeyActions=review?frame.InputEdges.Where(a=>a.Problem).Take(4096).ToArray():actions;
            RefreshReview(review,frame.Strict);
            seek.SetTake(digest,review,timelineStart,Duration);
            var side=review?frame.Side:InputSide.Hidden;
            if(gameView!=null && gameView.Visible!=game)gameView.Visible=game;
            if(highway.Visible==game)highway.Visible=!game;
            if(gameInputs.Visible!=(side!=InputSide.Hidden))gameInputs.Visible=side!=InputSide.Hidden;
            if(game!=layoutGame || side!=gameSide){layoutGame=game;gameSide=side;LayoutReplay();LayoutTrackViews();}
            if(hudChart!=chart || hudTitle!=songTitle || hudMode!=mode || hudStored!=stored){
                var info=MakeHudInfo();if(gameView!=null)gameView.Info=info;
                hudChart=chart;hudTitle=songTitle;hudMode=mode;hudStored=stored;
                summary.SetSong(info,info.Bpm,ModeTags());
            }
            if(side!=InputSide.Hidden)gameInputs.Current=frame;
            if(game){gameView.Chart=chart;gameView.Current=frame;}
            else highway.Current=frame;
            if(running)DisplayClock.Add(playbackFrame);else DisplayClock.Remove(playbackFrame);
            if(hud!=null && hud.HasExited)CloseHud();
            if(channel!=null)channel.Write(frame);
            if(frame.Stamp-lastUi<Hz*.09 && running)return;lastUi=frame.Stamp;
            speed.SetReadout(bpm.ToString("0.##"),speedSource);
            clockText.Set(Chart.Clock(now),Chart.Clock(Duration));statusLine.Text=game && gameView.Scene!=null && gameView.Scene.StageError!=null
                ?"Live2D 加载失败，继续播放舞台和谱面。":message;
            problems.SetTime(now);
            eventsButton.Enabled=chart.Actions.Count>0;
            play.Text=running?"暂停":"播放";
            fullButton.Enabled=play.Enabled=seek.Enabled=chart!=Chart.Empty;
            save.Enabled=Reviewing && !stored;
            UpdateTimelinePosition(now);
        }
        void UpdateTimelinePosition(double now){
            if(seek.Capture)return;
            double span=Duration-timelineStart;
            adjusting=true;seek.Value=span>0?Math.Max(0,Math.Min(seek.Maximum,(int)Math.Round(seek.Maximum*(now-timelineStart)/span))):0;adjusting=false;
        }
        // While playing, the progress bar and the clock follow the display refresh like the play screen does; the rest of
        // the page keeps its slower refresh in UpdateView.
        void PlaybackFrame(){
            if(!running || showingGame || !root.Visible || WindowState==FormWindowState.Minimized){DisplayClock.Remove(playbackFrame);return;}
            double now=Math.Min(Duration,At(Stopwatch.GetTimestamp()));
            clockText.Set(Chart.Clock(now),Chart.Clock(Duration));
            UpdateTimelinePosition(now);
        }
        HudInfo MakeHudInfo(){
            var info=new HudInfo{Title=chart.Title};
            if(currentSong!=null){
                info.Title=currentSong.Title;info.Artist=currentSong.Artist??"";
                var c=currentSong.Charts.FirstOrDefault(x=>x.Kind==chart.Difficulty);
                if(c!=null){info.Kind=c.Kind;info.Level=c.Level>0?c.Level.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture):"";info.Jacket=c.Jacket;}
                info.Bpm=currentSong.Bpm??"";
            }
            if(info.Bpm.Length==0 && chart.Tempo!=null)info.Bpm=ReferenceBpm.ToString("0.##");
            return info;
        }
        void ToggleHud(){
            if(hud!=null){CloseHud();return;}
            try{
                token=Guid.NewGuid().ToString("N");channel=new FrameChannel(token,true);
                hudStop=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,@"Local\VoltexStop-"+token);
                string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"VoltexOverlay.exe");
                hud=Process.Start(new ProcessStartInfo(path,token+" "+Process.GetCurrentProcess().Id){UseShellExecute=false});
                overlay.Text="关闭悬浮窗";
            }catch(Exception e){CloseHud();message="悬浮窗启动失败："+e.Message;}
        }
        void CloseHud(){
            if(hudStop!=null){hudStop.Set();hudStop.Dispose();hudStop=null;}
            if(hud!=null){hud.Dispose();hud=null;}
            if(channel!=null){channel.Dispose();channel=null;}
            overlay.Text="打开悬浮窗";
        }
    }
}
