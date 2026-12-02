using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoltexScope {
    internal class Studio : Form, IMessageFilter {
        readonly Highway highway=new Highway{WorkbenchCanvas=true};
        readonly ReviewTimeline timeline;
        readonly Panel trackHost=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0,0,12,0),BackColor=Palette.Bg};
        readonly TableLayoutPanel root=new TableLayoutPanel();
        readonly TableLayoutPanel content=new TableLayoutPanel();
        readonly Panel scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Palette.Panel,Margin=Padding.Empty};
        readonly Button settings=new Button();
        readonly SongBrowser browser;
        GameSkin gameSkin;
        bool gameDesk,showingGame;
        readonly FlowLayoutPanel gameTools=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            WrapContents=false,Padding=new Padding(4),BackColor=Palette.Panel};
        IntPtr gameWindow;
        long showToolsUntil;
        Rectangle normalBounds,toolsBounds;
        FormWindowState normalState;
        readonly Button pictureButton=new Button();
        readonly SongAudio music=new SongAudio();
        bool musicPlaying;
        PracticeDialog practiceDialog;
        double previewFrom,previewUntil;
        string songTitle;
        double Duration {get{return Math.Max(chart.EndOfTake,Math.Max(chart.Duration,music.Length));}}
        double Earliest {get{return chart.Keys.Count==0?0:Math.Min(0,chart.Keys[0].Time);}}
        readonly Label title=new Label(), source=new Label(), detail=new Label(), recent=new Label();
        readonly TrackBar seek=new TrackBar();
        readonly NumericUpDown speed=new NumericUpDown();readonly ComboBox speedMode=new ComboBox();
        readonly Label speedCaption=Caption("");bool loadingSpeed;
        readonly Button eventsButton=new Button();
        bool stored;
        readonly ComboBox judgment=new ComboBox(),inputSide=new ComboBox();
        readonly ComboBox replayView=new ComboBox(),previewView=new ComboBox();
        readonly CheckBox lockInput=new CheckBox{Text="进入工作台时锁定手台",Dock=DockStyle.Fill};
        readonly CheckBox muteGame=new CheckBox{Text="进入工作台时静音游戏",Dock=DockStyle.Fill};
        readonly Label guardStatus=Hint("");
        readonly Label liveGuardStatus=new Label{AutoSize=true,Margin=new Padding(7,11,7,0),ForeColor=Palette.Muted};
        WorkspaceGuard guard;
        static string OptionsFile {get{return Path.Combine(LocalTakes.Root,"workspace-options.txt");}}
        int GuardOptions {get{return (lockInput.Checked?WorkspaceGuard.Input:0)|(muteGame.Checked?WorkspaceGuard.Audio:0);}}
        void GuardState(){
            if(guard!=null)guard.Update(GuardOptions|(gameDesk?WorkspaceGuard.Desk:0)|(Visible && !showingGame && WindowState!=FormWindowState.Minimized?WorkspaceGuard.VisibleWindow:0));
        }
        void SaveOptions(){
            GuardState();
            try{Directory.CreateDirectory(LocalTakes.Root);File.WriteAllLines(OptionsFile,new[]{GuardOptions.ToString(),replayView.SelectedIndex.ToString(),previewView.SelectedIndex.ToString()});}
            catch(IOException e){message=e.Message;}
            UpdateView();
        }
        long lastMusicPoll,lastUi;
        static string SpeedFile {get{return Path.Combine(LocalTakes.Root,"speed.txt");}}
        static string JudgeFile {get{return Path.Combine(LocalTakes.Root,"judgment.txt");}}
        static string SideFile {get{return Path.Combine(LocalTakes.Root,"input-side.txt");}}
        readonly Button play=new Button(), overlay=new Button(), save=new Button();
        readonly ComboBox corner=new ComboBox(), monitor=new ComboBox();
        readonly Label reviewLegend=Hint("");
        readonly Timer timer=new Timer();
        Chart chart=Chart.Demo();
        string mode="演示回放",message="";
        double baseTime=0,clockRate=1; long origin;
        bool running,adjusting;
        FrameChannel channel; Process hud;
        System.Threading.EventWaitHandle hudStop;
        string token;
        static readonly double Hz=Stopwatch.Frequency;
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        string lastGameTake;
        readonly Label autoStatus=Hint(""),shortcut=Hint("");
        long statusChecked;
        bool OpenLatestGame(){
            string path=GameWorkspace.LatestGame();
            if(path==null)return false;
            if(path!=lastGameTake || browser.Visible)LoadPath(path,true);
            return true;
        }
        protected override void WndProc(ref Message m){
            if(browser!=null && (uint)m.Msg==GameWorkspace.EnterGameView){
                if(!gameDesk){
                    normalState=WindowState;normalBounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
                }
                gameDesk=true;GuardState();pictureButton.Visible=true;gameWindow=m.WParam;
                if(m.WParam!=IntPtr.Zero){
                    WindowState=FormWindowState.Normal;FormBorderStyle=FormBorderStyle.None;
                    Bounds=Screen.FromHandle(m.WParam).Bounds;
                }
                if(practiceDialog==null){ClosePicture();if(!OpenLatestGame())OpenLibrary();}
                return;
            }
            if(browser!=null && (uint)m.Msg==GameWorkspace.LeaveGameView){
                gameDesk=false;GuardState();gameWindow=IntPtr.Zero;ClosePicture();pictureButton.Visible=false;
                FormBorderStyle=FormBorderStyle.Sizable;
                if(!normalBounds.IsEmpty)Bounds=normalBounds;
                if(WindowState!=FormWindowState.Minimized)WindowState=normalState;
                return;
            }
            if(browser!=null && (uint)m.Msg==GameWorkspace.ViewUnavailable){
                ClosePicture();message=m.WParam==IntPtr.Zero?"等待 SDVX 启动。":"当前为独占全屏。请用窗口模式重新启动 SDVX。";UpdateView();return;
            }
            base.WndProc(ref m);
        }
        [STAThread] static void Main(string[] args){
            int parent;if(args.Length==2 && args[0]=="--workspace-guard" && int.TryParse(args[1],out parent)){WorkspaceGuard.Run(parent);return;}
            if(args.Length==1 && args[0]=="--detect-library"){Environment.ExitCode=Library.DiscoverRoot(System.Threading.CancellationToken.None)==null?1:0;return;}
            SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==1 && args[0]=="--background"){GameWorkspace.Run();return;}
            Application.Run(new Studio(args.Length==1?args[0]:null));
        }
        public Studio(string file) {
            timeline=new ReviewTimeline(PauseAt);
            Text="SDVX 判定工作台";BackColor=Palette.Bg;ForeColor=Palette.Text;
            Font=new Font("Microsoft YaHei UI",9); AutoScaleMode=AutoScaleMode.Dpi;
            StartPosition=FormStartPosition.CenterScreen;MinimumSize=new Size(700,575);
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize=new Size(Math.Min(1128,area.Width-36),Math.Min(957,area.Height-72));
            root.Padding=new Padding(16);root.ColumnCount=1;root.RowCount=5;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,62));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,0));root.RowStyles.Add(new RowStyle(SizeType.Absolute,52));root.RowStyles.Add(new RowStyle(SizeType.Absolute,30));Controls.Add(root);
            Resize+=delegate{LayoutPage();};LayoutPage();
            var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=5,RowCount=1,Margin=Padding.Empty};
            header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,112));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,80));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,88));header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,80));
            var titles=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=2,Margin=Padding.Empty};
            titles.RowStyles.Add(new RowStyle(SizeType.Absolute,33));titles.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            LabelStyle(title,16,Palette.Text);LabelStyle(source,9,Palette.Muted);
            title.Text="SDVX 判定工作台";titles.Controls.Add(title,0,0);titles.Controls.Add(source,0,1);
            header.Controls.Add(titles,0,0);
            header.Controls.Add(Btn("本地选曲",delegate{OpenLibrary();}),1,0);
            header.Controls.Add(Btn("演示",delegate{SetChart(Chart.Demo(),"演示回放",true);}),2,0);
            header.Controls.Add(Btn("我的回放",delegate{BrowseTakes();}),3,0);
            StyleButton(settings,"设置",delegate{ShowSettings(!scroll.Visible);});header.Controls.Add(settings,4,0);
            root.Controls.Add(header,0,0);
            content.Dock=DockStyle.Fill;content.ColumnCount=2;content.Margin=Padding.Empty;
            content.RowCount=1;content.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,0));
            trackHost.AccessibleName="谱面轨道";highway.AccessibleName="谱面与实际按键双轨";trackHost.Controls.Add(highway);trackHost.Resize+=delegate{
                highway.Bounds=Highway.WorkbenchBounds(trackHost.ClientSize);
            };
            content.Controls.Add(trackHost,0,0);
            scroll.Visible=false;
            var controls=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                ColumnCount=1,Padding=new Padding(12,8,12,12),BackColor=Palette.Panel};
            scroll.Controls.Add(controls); content.Controls.Add(scroll,1,0);root.Controls.Add(content,0,1);
            var speedRow=Pair(105);speed.Dock=DockStyle.Fill;speed.AccessibleName="游戏流速";
            SetCombo(speedMode,new[]{"HI-SPEED 倍率","曲首 LANE-SPEED","练习固定 LANE","游戏 LANE-SPEED"});ConfigureSpeed(3,5);
            try{if(File.Exists(SpeedFile)){var s=File.ReadAllLines(SpeedFile);int m;double v;
                if(s.Length==2 && int.TryParse(s[0],out m) && m>=0 && m<=3 && double.TryParse(s[1],System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,out v) && v>0 && v<=3000)ConfigureSpeed(m,v);}}catch(IOException){}
            preferredMode=speedMode.SelectedIndex;preferredValue=(double)speed.Value;
            speedMode.AccessibleName="流速模式";
            speedMode.SelectedIndexChanged+=delegate{if(!loadingSpeed){
                double first=chart.Tempo==null?120:chart.Tempo.BpmAt(0);
                double hi=previousSpeedMode==3?(double)speed.Value*100/ReferenceBpm:previousSpeedMode==0?(double)speed.Value:(double)speed.Value/first;
                int next=speedMode.SelectedIndex;
                ConfigureSpeed(next,next==3?hi*ReferenceBpm/100:next==0?hi:hi*first);RememberSpeed();
                if(next==3)ApplyChartSpeed(false);UpdateView();}};
            speed.ValueChanged+=delegate{if(!loadingSpeed){RememberSpeed();UpdateView();}};
            speedRow.Controls.Add(speed,0,0);speedRow.Controls.Add(speedMode,1,0);
            Add(controls,Caption("游玩设置"),28);
            Add(controls,speedCaption,24);Add(controls,speedRow,32);
            var judgeRow=Pair(77);judgeRow.Controls.Add(Hint("判定显示"),0,0);
            SetCombo(judgment,new[]{"普通判定","严判"});judgment.AccessibleName="判定显示";
            try{if(File.Exists(JudgeFile) && File.ReadAllText(JudgeFile)=="strict")judgment.SelectedIndex=1;}catch(IOException){}
            judgment.SelectedIndexChanged+=delegate{
                try{Directory.CreateDirectory(LocalTakes.Root);File.WriteAllText(JudgeFile,judgment.SelectedIndex==1?"strict":"normal");}
                catch(IOException e){message=e.Message;}UpdateView();
            };
            judgeRow.Controls.Add(judgment,1,0);Add(controls,judgeRow,33);
            var sideRow=Pair(77);sideRow.Controls.Add(Hint("副轨位置"),0,0);
            SetCombo(inputSide,new[]{"右侧","左侧","隐藏"});inputSide.AccessibleName="副轨位置";
            try{
                InputSide saved;
                if(File.Exists(SideFile) && Enum.TryParse(File.ReadAllText(SideFile),out saved) && Enum.IsDefined(typeof(InputSide),saved))
                    inputSide.SelectedIndex=(int)saved;
            }catch(IOException){}
            inputSide.SelectedIndexChanged+=delegate{
                try{Directory.CreateDirectory(LocalTakes.Root);File.WriteAllText(SideFile,((InputSide)inputSide.SelectedIndex).ToString());}
                catch(IOException e){message=e.Message;}UpdateView();
            };
            sideRow.Controls.Add(inputSide,1,0);Add(controls,sideRow,33);
            var viewRow=Pair(77);viewRow.Controls.Add(Hint("回放轨道"),0,0);
            SetCombo(replayView,new[]{"直轨","斜轨（谱面演示）"});replayView.AccessibleName="回放轨道";
            viewRow.Controls.Add(replayView,1,0);Add(controls,viewRow,33);
            var previewRow=Pair(77);previewRow.Controls.Add(Hint("演示轨道"),0,0);
            SetCombo(previewView,new[]{"直轨","斜轨"});previewView.SelectedIndex=1;
            previewRow.Controls.Add(previewView,1,0);Add(controls,previewRow,33);
            Add(controls,Caption("游戏"),28);
            int flags=3;
            try{if(File.Exists(OptionsFile)){
                var lines=File.ReadAllLines(OptionsFile);int value;
                if(lines.Length>0 && int.TryParse(lines[0],out value) && value>=0 && value<=3)flags=value;
                if(lines.Length>1 && lines[1]=="1")replayView.SelectedIndex=1;
                if(lines.Length>2 && lines[2]=="0")previewView.SelectedIndex=0;
            }}catch(IOException){}
            lockInput.Checked=(flags&1)!=0;muteGame.Checked=(flags&2)!=0;
            Add(controls,lockInput,26);Add(controls,muteGame,26);Add(controls,guardStatus,24);
            lockInput.CheckedChanged+=delegate{SaveOptions();};muteGame.CheckedChanged+=delegate{SaveOptions();};
            replayView.SelectedIndexChanged+=delegate{SaveOptions();};
            previewView.SelectedIndexChanged+=delegate{SaveOptions();};
            Add(controls,autoStatus,24);Add(controls,shortcut,22);
            StyleButton(pictureButton,"游戏画面",delegate{if(showingGame)ClosePicture();else ShowGame();UpdateView();});
            Add(controls,pictureButton,32);pictureButton.Visible=false;
            Add(controls,Caption("打击判定"),28);LabelStyle(recent,10,Palette.Text);Add(controls,recent,66);
            Add(controls,reviewLegend,23);
            Add(controls,Caption("本机回放"),28);
            StyleButton(save,"保存到本机",delegate{SaveLocal();});Add(controls,save,36);
            StyleButton(eventsButton,"按键明细 / 定位",delegate{ShowActions();});Add(controls,eventsButton,34);
            StyleButton(overlay,"打开悬浮窗",delegate{ToggleHud();});Add(controls,overlay,35);
            var advanced=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Margin=Padding.Empty,Visible=false};
            var extra=new Button();Add(controls,extra,34);
            int extraRow=controls.RowStyles.Count;controls.RowStyles.Add(new RowStyle(SizeType.AutoSize));controls.RowCount=extraRow+1;
            controls.Controls.Add(advanced,0,extraRow);
            StyleButton(extra,"更多设置 ▸",delegate{advanced.Visible=!advanced.Visible;extra.Text=advanced.Visible?"收起设置 ▾":"更多设置 ▸";});
            Add(advanced,Caption("悬浮窗位置"),26);
            var placement=Pair(95);SetCombo(corner,new[]{"右上","左上","右下","左下"});
            SetCombo(monitor,Screen.AllScreens.Select((s,i)=>"显示器 "+(i+1)+(s.Primary?" · 主":"")).ToArray());
            placement.Controls.Add(corner,0,0);placement.Controls.Add(monitor,1,0);Add(advanced,placement,32);
            var transport=Pair(88);StyleButton(play,"暂停",delegate{TogglePlay();});
            seek.AccessibleName="回放进度";seek.Dock=DockStyle.Fill;seek.Maximum=10000;seek.TickStyle=TickStyle.None;seek.BackColor=Palette.Bg;
            seek.ValueChanged+=delegate{if(!adjusting)Seek(Earliest+(Duration-Earliest)*seek.Value/10000.0);};
            transport.Controls.Add(play,0,0);transport.Controls.Add(seek,1,0);root.Controls.Add(timeline,0,2);root.Controls.Add(transport,0,3);
            LabelStyle(detail,9,Palette.Muted);root.Controls.Add(detail,0,4);
            // The song select page paints with the local game's own textures; without them it falls back to flat shapes.
            try{gameSkin=GameSkin.Open(Library.DefaultRoot());}
            catch(IOException e){message="未能读取游戏素材："+e.Message;}
            catch(UnauthorizedAccessException e){message="未能读取游戏素材："+e.Message;}
            UiSkin.Skin=gameSkin;if(gameSkin!=null)FormClosed+=delegate{gameSkin.Dispose();};
            browser=new SongBrowser(PickSong,delegate{CloseLibrary();UpdateView();},OpenFile){Visible=false};Controls.Add(browser);
            AddGameTool("本地选曲",OpenLibrary);
            AddGameTool("我的回放",delegate{ClosePicture();BrowseTakes();});
            AddGameTool("谱面预览",delegate{ClosePicture();UpdateView();});
            AddGameTool("工作台设置",delegate{ClosePicture();CloseLibrary();ShowSettings(true);scroll.ScrollControlIntoView(lockInput);lockInput.Focus();});
            gameTools.Controls.Add(liveGuardStatus);
            gameTools.Visible=false;Controls.Add(gameTools);
            Application.AddMessageFilter(this);FormClosed+=delegate{Application.RemoveMessageFilter(this);};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(practiceDialog!=null && practiceDialog.Writing && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;return;}
                timer.Stop();if(guard!=null){guard.Dispose();guard=null;}ClosePicture();StopMusic();music.Dispose();CloseHud();
            };
            Resize+=delegate{GuardState();};VisibleChanged+=delegate{GuardState();};
            Activated+=delegate{if(guard!=null)guard.FocusChanged();};
            Deactivate+=delegate{if(guard!=null)guard.FocusChanged();};
            Shown+=delegate{guard=new WorkspaceGuard();GuardState();if(!gameDesk && file!="--game-view"){
                SetChart(chart,mode,false);if(file!=null && file!="--standalone")LoadPath(file);else if(!OpenLatestGame())OpenLibrary();}
                try{LocalTakes.MigrateLast();}catch(Exception e){message="旧回放迁移失败 · "+e.Message;}};
            timer.Interval=16;timer.Tick+=delegate{UpdateView();};timer.Start();
        }
        void LayoutPage(){
            int width=Math.Min(1128,ClientSize.Width),height=Math.Min(957,ClientSize.Height);
            root.SetBounds((ClientSize.Width-width)/2,(ClientSize.Height-height)/2,width,height);
        }
        void ShowSettings(bool open){
            content.SuspendLayout();scroll.Visible=open;content.ColumnStyles[1].Width=open?304:0;
            trackHost.Margin=open?new Padding(0,0,12,0):Padding.Empty;
            settings.Text=open?"收起设置":"设置";content.ResumeLayout(true);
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
        static TableLayoutPanel Pair(int first){
            var t=new TableLayoutPanel{ColumnCount=2,RowCount=1,Dock=DockStyle.Fill,Margin=Padding.Empty};
            t.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,first));t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));return t;
        }
        static void SetCombo(ComboBox c,string[] options){
            c.DropDownStyle=ComboBoxStyle.DropDownList;c.Dock=DockStyle.Fill;c.Items.AddRange(options);c.SelectedIndex=0;
        }
        static void LabelStyle(Label l,int size,Color color){
            l.AutoEllipsis=true;l.Dock=DockStyle.Fill;l.TextAlign=ContentAlignment.MiddleLeft;l.Font=new Font("Microsoft YaHei UI",size);
            l.ForeColor=color;l.Margin=Padding.Empty;
        }
        static Label Caption(string s){var l=new Label();LabelStyle(l,11,Palette.Mint);l.Text=s;return l;}
        static Label Hint(string s){var l=new Label();LabelStyle(l,8,Palette.Muted);l.Text=s;return l;}
        static void Add(TableLayoutPanel t,Control c,int h){
            int row=t.RowStyles.Count;t.RowCount=row+1;t.RowStyles.Add(new RowStyle(SizeType.Absolute,h));t.Controls.Add(c,0,row);
        }
        static Button Btn(string text,EventHandler action){var b=new Button();StyleButton(b,text,action);return b;}
        int previousSpeedMode,preferredMode;
        double preferredValue;
        string speedSource="";
        double ReferenceBpm {get{return chart.ReferenceBpm>0?chart.ReferenceBpm:chart.Tempo==null?120:chart.Tempo.BpmAt(0);}}
        void ApplyChartSpeed(bool useTake){
            speedSource="";
            if(useTake && chart.SpeedMode>=0){ConfigureSpeed(chart.SpeedMode,chart.SpeedValue);
                speedSource=chart.SpeedOrigin=="hud"?"本局画面":chart.SpeedOrigin=="previous"?"上次游戏画面":chart.SpeedOrigin=="profile"?"游戏存档":"本局记录";return;}
            if(useTake && (chart.FixedLane>0 || chart.HiSpeed!=3)){ConfigureSpeed(chart.FixedLane>0?2:0,chart.FixedLane>0?chart.FixedLane:chart.HiSpeed);speedSource="本局记录";return;}
            ConfigureSpeed(preferredMode,preferredValue);
            if(preferredMode!=3)return;
            string root=browser.LibraryRoot??Library.DefaultRoot();
            double? hud=GameSpeed.Last(root),saved=hud??GameSpeed.Read(root);
            if(saved.HasValue)ConfigureSpeed(3,saved.Value);
            speedSource=hud.HasValue?"上次游戏画面":saved.HasValue?"游戏存档":"本机设置";
        }
        void ConfigureSpeed(int mode,double amount){
            loadingSpeed=true;
            previousSpeedMode=mode;speedMode.SelectedIndex=mode;speed.Minimum=.05m;speed.Maximum=3000;
            bool integer=mode==1 || mode==2;
            speed.Value=(decimal)Math.Round(Math.Max(mode==0?.05:1,Math.Min(integer?3000:mode==3?10:20,amount)),integer?0:2);
            speed.Minimum=mode==0?.05m:1;speed.Maximum=integer?3000:mode==3?10:20;speed.DecimalPlaces=integer?0:2;speed.Increment=integer?1:mode==3?.01m:.05m;
            loadingSpeed=false;
        }
        void RememberSpeed(){
            preferredMode=speedMode.SelectedIndex;preferredValue=(double)speed.Value;speedSource=preferredMode==3?"本机设置":"";
            try{Directory.CreateDirectory(Path.GetDirectoryName(SpeedFile));
                File.WriteAllLines(SpeedFile,new[]{speedMode.SelectedIndex.ToString(),speed.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)});}
            catch(IOException){}
        }
        void ShowActions(){
            if(chart.Actions.Count==0)return;
            if(running)TogglePlay();
            using(var f=new Form{Text="本局按键明细",Size=new Size(570,600),StartPosition=FormStartPosition.CenterParent,Font=Font}){
                var list=new ListBox{Dock=DockStyle.Fill,IntegralHeight=false};
                var filter=new CheckBox{Dock=DockStyle.Top,Height=32,Text="只看空按、疑似错轨和长条异常"};
                var jump=new Button{Dock=DockStyle.Bottom,Text="定位到选中操作",Height=36};
                Action show=delegate{list.BeginUpdate();list.Items.Clear();list.Items.AddRange(chart.Actions.Where(a=>!filter.Checked || a.Problem).ToArray());list.EndUpdate();};
                Action go=delegate{var a=list.SelectedItem as KeyAction;if(a!=null){Seek(a.Time);UpdateView();f.Close();}};
                filter.CheckedChanged+=delegate{show();};jump.Click+=delegate{go();};list.DoubleClick+=delegate{go();};
                f.Controls.Add(list);f.Controls.Add(filter);f.Controls.Add(jump);show();f.ShowDialog(this);
            }
        }
        static void StyleButton(Button b,string text,EventHandler action){
            b.Text=text;b.Dock=DockStyle.Fill;b.FlatStyle=FlatStyle.Flat;b.BackColor=Palette.Panel;b.ForeColor=Palette.Text;
            b.Margin=new Padding(2,3,2,3);b.FlatAppearance.BorderColor=Palette.Edge;b.Cursor=Cursors.Hand;b.Click+=action;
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
        void OpenLibrary(){
            ClosePicture();

            if(running)TogglePlay();
            root.Visible=false;browser.EnterLibrary();
        }
        void CloseLibrary(){browser.LeaveLibrary();root.Visible=true;}
        void PickSong(Song song,SongChart selection,bool practiceInGame){
            try{
                var next=Readers.Load(selection.Path);
                next.SongId=song.Id;next.Difficulty=selection.Kind;
                SetChart(next,"谱面预览",false);
                songTitle=song.Title+"  ·  "+selection;
                string audioIssue="";
                try{music.Open(selection.Audio);}catch(Exception e){audioIssue=e.Message;}
                CloseLibrary();
                if(practiceInGame)OpenPractice(song,selection);else TogglePlay();
                if(audioIssue.Length>0)message=audioIssue;
                UpdateView();
            }catch(Exception e){MessageBox.Show(this,e.Message,"载入曲目失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        void OpenPractice(Song song,SongChart selection){
            if(chart.Measures.Length<2){message="这份谱面缺少小节时间。";return;}
            using(var box=new PracticeDialog(browser.LibraryRoot,song,selection,chart,Font)){
                practiceDialog=box;
                try{
                    var result=box.ShowDialog(this);
                    if(result==DialogResult.Retry){
                        previewFrom=chart.Measures[box.First-1];previewUntil=Math.Min(Duration,chart.Measures[box.Last]);
                        mode="片段演示";running=true;Seek(previewFrom);
                    }else if(result==DialogResult.Yes){
                        if(gameDesk){WindowState=FormWindowState.Minimized;GameWorkspace.FocusGame(browser.LibraryRoot);}
                        else if(GameWorkspace.FocusGame(browser.LibraryRoot))WindowState=FormWindowState.Minimized;
                        else message="片段已写入，请点击 SDVX 主窗口。";
                    }else if(box.Summary!=null)message=box.Summary;
                }finally{practiceDialog=null;}
            }
        }
        void LoadPath(string file,bool privateTake=false){
            try{var c=privateTake?LocalTakes.Open(file):Readers.Load(file);
                bool oldTiming=privateTake && c.ReferenceBpm==0 && c.Estimated;
                CloseLibrary();SetChart(c,c.AutoTiming=="scene"?"游戏回放 · 场景粗对时":c.AutoTiming=="matched"?"游戏回放 · 打击估算对时":c.Estimated?"估算回放":c.Replay?"判定记录":"谱面预览",false);
                stored=privateTake;lastGameTake=privateTake?file:null;
                if(c.PracticeSound!=""){string track=LocalTakes.PracticeAudioPath(c.PracticeSound);if(File.Exists(track))music.Open(track);else message="本机缺少这次练习的音轨。";}
                else if(c.SongId!=0){var s=browser.FindSong(c.SongId);var d=s==null?null:s.Charts.FirstOrDefault(x=>x.Kind==c.Difficulty);
                    if(d!=null){
                        songTitle=s.Title+"  ·  "+d;
                        if(oldTiming)try{
                            var originChart=Readers.Load(d.Path);
                            if(c.Notes.Count==originChart.Notes.Count && c.Notes.Zip(originChart.Notes,(a,b)=>a.Lane==b.Lane && a.Time==b.Time && a.End==b.End).All(match=>match)){
                                c.Scroll=originChart.Scroll;c.ReferenceBpm=originChart.ReferenceBpm;
                            }
                        }catch(IOException){}catch(FormatException){}
                        if(d.Audio!=null)music.Open(d.Audio);
                    }else message="本局回放已载入，本机曲库未找到对应音轨。";}
            }
            catch(Exception e){MessageBox.Show(this,e.Message,"打开失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        void SetChart(Chart value,string name,bool autoPlay){
            ClosePicture();ShowSettings(false);
            clockRate=1;
            previewFrom=previewUntil=0;lastGameTake=null;StopMusic();music.Dispose();musicPlaying=false;songTitle=null;chart=value;stored=false;mode=name;baseTime=value.Replay && name!="演示回放"?value.ReviewStart:Earliest;running=autoPlay;origin=Stopwatch.GetTimestamp();
            if(value.ReferenceBpm==0 && value.Tempo!=null)value.ReferenceBpm=value.Tempo.DominantBpm(value.Duration);
            ApplyChartSpeed(value.Estimated && value.Keys.Count!=0);
            message="轨道上滚回看，下滚前进 · Shift + 滚轮精调";
            UpdateView();
        }
        double At(long stamp){return Math.Max(Earliest,baseTime+(running?(stamp-origin)/Hz*clockRate:0));}
        void StopMusic(){
            if(!musicPlaying)return;
            musicPlaying=false;
            try{music.Pause();}catch(IOException e){message=e.Message;}
        }
        void Seek(double t){
            StopMusic();
            if(running && music.IsOpen && t>=0 && t<music.Length){
                try{music.Play(t,previewUntil);musicPlaying=true;}catch(IOException e){message=e.Message;}
            }
            baseTime=t;origin=Stopwatch.GetTimestamp();clockRate=1;lastMusicPoll=0;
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
            if(running){ReadMusicClock();baseTime=At(Stopwatch.GetTimestamp());running=false;StopMusic();}
            else{running=true;Seek(previewUntil>0 && (baseTime<previewFrom || baseTime>=previewUntil-.001)?previewFrom:baseTime>=Duration-.001?Earliest:baseTime);}
            UpdateView();
        }
        void SaveLocal(){
            try{LocalTakes.Save(chart,songTitle??chart.Title);stored=true;message="已保存到「我的回放」。";}
            catch(Exception e){message="保存失败 · "+e.Message;}
            UpdateView();
        }
        void BrowseTakes(){
            try{
                LocalTakes.MigrateLast();
                var paths=LocalTakes.List();
                if(paths.Length==0){message="还没有本机回放。启用自动录制后，在游戏里完成一局即可查看。";UpdateView();return;}
                using(var f=new Form{Text="我的回放",Size=new Size(510,400),StartPosition=FormStartPosition.CenterParent,Font=Font}){
                    var list=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true};
                    list.Items.AddRange(paths.Select(LocalTakes.DisplayName).ToArray());list.SelectedIndex=0;
                    var open=new Button{Dock=DockStyle.Bottom,Height=36,Text="观看回放",DialogResult=DialogResult.OK};
                    f.Controls.Add(list);f.Controls.Add(open);f.AcceptButton=open;list.DoubleClick+=delegate{f.DialogResult=DialogResult.OK;};
                    if(f.ShowDialog(this)==DialogResult.OK && list.SelectedIndex>=0)LoadPath(paths[list.SelectedIndex],true);
                }
            }catch(Exception e){message="无法读取本机回放 · "+e.Message;}
        }
        void UpdateView(){
            if(showingGame){timer.Interval=150;UpdateGameTools();return;}
            timer.Interval=running?24:180;
            if(!running && (WindowState==FormWindowState.Minimized || !root.Visible) && channel==null)return;
            if(Stopwatch.GetTimestamp()-statusChecked>Hz*2){
                statusChecked=Stopwatch.GetTimestamp();
                shortcut.Text="游戏中呼出 / 收起  "+GameWorkspace.Shortcut();
                guardStatus.Text=guard==null?"":guard.Status(GuardOptions);
                try{autoStatus.Text=File.Exists(GameRecorder.StatusFile)?File.ReadAllText(GameRecorder.StatusFile):"自动录制 · 尚未启用后台";}
                catch(IOException){}
            }
            ReadMusicClock();
            long frameStamp=Stopwatch.GetTimestamp();double now=At(frameStamp);
            if(running && previewUntil>0 && now>=previewUntil-.01){running=false;StopMusic();now=baseTime=previewUntil;}
            if(running && baseTime<0 && now>=0 && !musicPlaying && music.IsOpen)Seek(now);
            if(now>=Duration && mode=="演示回放" && running){Seek(0);now=0;}
            if(now>=Duration){
                running=false;StopMusic();now=baseTime=Duration;
            }
            double bpm=chart.Tempo==null?120:chart.Tempo.BpmAt(now);
            int speedType=speedMode.SelectedIndex;
            double hi=speedType==3?(double)speed.Value*100/ReferenceBpm:speedType==0?(double)speed.Value:(double)speed.Value/(speedType==2?bpm:chart.Tempo==null?120:chart.Tempo.BpmAt(0));
            double lane=hi*(speedType!=2 && chart.Scroll!=null?chart.Scroll.BpmAt(now):bpm);
            var frame=new Frame{Time=now,Stamp=frameStamp,ClockRate=clockRate,Moving=running,Tempo=chart.Tempo,Scroll=chart.Scroll,HiSpeed=hi,Side=(InputSide)inputSide.SelectedIndex,
                Perspective=(chart.Replay || chart.Estimated?replayView:previewView).SelectedIndex==1,Strict=judgment.SelectedIndex==1,KnobTargets=!chart.Replay && !chart.Estimated,
                FixedLane=speedType==2 || chart.Tempo==null?lane:0,Source=mode,
                Knobs=chart.KnobsAt(now),Mask=chart.MaskAt(now),Corner=corner.SelectedIndex,Monitor=monitor.SelectedIndex};
            var visible=chart.Visible(now-Math.Max(1.5,frame.Behind),now+frame.Ahead+.15).Take(4096).ToList();
            if(frame.KnobTargets)frame.Knobs=chart.TargetKnobsAt(now);
            frame.Notes=visible;
            bool review=(chart.Replay || chart.Estimated);
            frame.Review=review;frame.ReplayChart=review?chart:null;var actions=chart.RecentActions(now,128);
            if(running)foreach(var a in actions)if(a.Down && a.Time>=now-.09)frame.TapMask|=1<<a.Lane;
            frame.ReadInputTrack(chart,false);
            var feedback=visible.Where(n=>n.Lane<6 && (frame.MissedHeads.Contains(n) || n.Hit.HasValue && n.Feedback(frame.Strict)!=""))
                .Select(n=>new {At=n.Hit??n.Time,Target=n.Time,Text=Chart.Lanes[n.Lane]+"   "+
                    (frame.MissedHeads.Contains(n)?"MISS":n.Feedback(frame.Strict)+(n.Offset.HasValue?"   "+Chart.TimingLabel(n.Offset.Value):""))})
                .Concat(frame.LaserMisses.Select(m=>new {At=m.Time,Target=m.Time,Text=Chart.Lanes[m.Lane]+"   MISS"})).ToArray();
            var hits=feedback.Where(h=>h.At<=now && h.At>=now-1.5).OrderByDescending(h=>h.At).Take(3).ToArray();
            frame.Latest=hits.Length==0?"":hits[0].Text;
            frame.KeyActions=review?frame.InputEdges.Where(a=>a.Problem).Take(4096).ToArray():actions;
            reviewLegend.Text=!review?"":chart.Keys.Count==0?"此记录仅含谱面判定":"主轨看 NEAR / MISS，副轨看实际按键";
            timeline.Visible=review;
            float overviewHeight=review?64:0;
            if(root.RowStyles[2].Height!=overviewHeight)root.RowStyles[2].Height=overviewHeight;
            timeline.SetTake(review?chart:null,Earliest,Duration,now);
            highway.Current=frame;
            if(hud!=null && hud.HasExited)CloseHud();
            if(channel!=null)channel.Write(frame);
            if(frame.Stamp-lastUi<Hz*.09 && running)return;lastUi=frame.Stamp;
            speedCaption.Text="LANE "+(lane/100).ToString("0.00")+"   ·   BPM "+bpm.ToString("0.##")+"  "+speedSource;
            source.Text=(songTitle??chart.Title)+"   /   "+mode+"   /   "+Chart.Clock(Duration)+"   ·   LANE "+(lane/100).ToString("0.00");
            detail.Text=message; recent.Text=hits.Length==0?"—":string.Join(Environment.NewLine,hits.Select(h=>h.Text));
            if(review && !running){
                var nearest=feedback.OrderBy(h=>Math.Abs(h.Target-now)).Take(3).OrderBy(h=>h.Target).ToArray();
                if(nearest.Length>0)recent.Text=string.Join(Environment.NewLine,nearest.Select(h=>Chart.Clock(h.Target)+"  "+h.Text));
            }
            eventsButton.Enabled=chart.Actions.Count>0;
            play.Text=running?"暂停":"播放";
            save.Enabled=(chart.Replay || chart.Estimated) && mode!="演示回放" && !stored;
            if(!seek.Capture){adjusting=true;seek.Value=Math.Max(0,Math.Min(10000,(int)(10000*(now-Earliest)/(Duration-Earliest))));adjusting=false;}
        }
        void ToggleHud(){
            if(hud!=null){CloseHud();return;}
            try{
                token=Guid.NewGuid().ToString("N");channel=new FrameChannel(token,true);
                hudStop=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,@"Local\VoltexStop-"+token);
                string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"VoltexOverlay.exe");
                hud=Process.Start(new ProcessStartInfo(path,token+" "+Process.GetCurrentProcess().Id){UseShellExecute=false});
                overlay.Text="关闭悬浮窗";
            }catch(Exception e){CloseHud();message="悬浮窗启动失败 · "+e.Message;}
        }
        void CloseHud(){
            if(hudStop!=null){hudStop.Set();hudStop.Dispose();hudStop=null;}
            if(hud!=null){hud.Dispose();hud=null;}
            if(channel!=null){channel.Dispose();channel=null;}
            overlay.Text="打开悬浮窗";
        }
    }
}
