using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoltexScope {
    internal class Studio : Form {
        readonly Highway highway=new Highway();
        readonly TableLayoutPanel root=new TableLayoutPanel();
        readonly SongBrowser browser;
        readonly SongAudio music=new SongAudio();
        bool musicPlaying;
        string songTitle;
        double Duration {get{return Math.Max(chart.EndOfTake,Math.Max(chart.Duration,music.Length));}}
        double Earliest {get{return chart.Keys.Count==0?0:Math.Min(0,chart.Keys[0].Time);}}
        readonly Label title=new Label(), source=new Label(), detail=new Label(), network=new Label(), recent=new Label();
        readonly TrackBar seek=new TrackBar();
        readonly NumericUpDown speed=new NumericUpDown();readonly ComboBox speedMode=new ComboBox();
        readonly Label speedCaption=Caption("");bool loadingSpeed;
        readonly Button gameRecord=new Button(),gamePlay=new Button(),eventsButton=new Button();
        readonly List<Sample> preRoll=new List<Sample>();
        GameReplay gameReplay;bool hotkeys,gameCapture;
        Process offlineGame;int offlinePort;string offlinePassword;
        long lastMusicPoll,lastUi;
        static string LastFile {get{return Path.Combine(Environment.GetEnvironmentVariable("VOLTEX_REPLAY_DIR")??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoltexStudio"),"last-take.csv");}}
        static string SpeedFile {get{return Path.Combine(Path.GetDirectoryName(LastFile),"speed.txt");}}
        readonly Button play=new Button(), overlay=new Button(), connect=new Button(), practice=new Button(), save=new Button();
        readonly ComboBox corner=new ComboBox(), monitor=new ComboBox();
        readonly NumericUpDown port=new NumericUpDown(); readonly TextBox password=new TextBox();
        readonly Label mapping=new Label();
        string bindingFile=ControllerBindings.FindFile();
        ControllerBindings bindings;
        readonly Timer timer=new Timer();
        Chart chart=Chart.Demo();
        string mode="演示回放",input="",message="";
        double baseTime=0; long origin;
        bool running,armed,adjusting;
        int mask;
        Knobs liveKnobs;
        IInputReader reader; FrameChannel channel; Process hud;
        System.Threading.EventWaitHandle hudStop;
        string token; Note anchor;
        static readonly double Hz=Stopwatch.Frequency;
        const string LocalMusic=@"D:\sdvx\LAZY_KFC\contents\data\music";
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        static bool GameForeground(){
            uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);
            try{using(var p=Process.GetProcessById((int)pid))return p.ProcessName.Equals("spice64",StringComparison.OrdinalIgnoreCase) ||
                p.ProcessName.Equals("spice",StringComparison.OrdinalIgnoreCase);}catch(ArgumentException){return false;}
        }
        static bool ForegroundProcess(int expected){uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);return pid==expected;}
        bool ArmHotkeys(){
            if(hotkeys)return true;
            if(RegisterHotKey(Handle,701,0x4000,0x77)){
                if(RegisterHotKey(Handle,702,0x4000,0x78)){hotkeys=true;return true;}
                UnregisterHotKey(Handle,701);
            }
            message="F8 / F9 已被其他程序占用。";return false;
        }
        void ReleaseHotkeys(){if(hotkeys){UnregisterHotKey(Handle,701);UnregisterHotKey(Handle,702);hotkeys=false;}}
        protected override void WndProc(ref Message m){
            if(m.Msg==0x312){
                if(m.WParam.ToInt32()==702){if(gameReplay!=null)gameReplay.Cancel();else if(gameCapture)StopInput("游戏手台录制已结束。");}
                else if(m.WParam.ToInt32()==701 && GameForeground()){
                    long stamp=Stopwatch.GetTimestamp();
                    if(gameReplay!=null)gameReplay.Cue(stamp);
                    else if(gameCapture && armed && reader.Status.Contains("已连接")){
                        foreach(var pending in reader.Drain()){if(pending.Mask>=0){mask=pending.Mask;liveKnobs=pending.Knobs;}}
                        armed=false;running=true;baseTime=0;origin=stamp;chart.RecordKeys(0,mask,true);chart.RecordKnobs(0,liveKnobs);
                        message="游戏手台录制中 · F9 结束";
                    }
                }
                return;
            }
            base.WndProc(ref m);
        }
        [STAThread] static void Main(string[] args){
            SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Studio(args.Length==1?args[0]:null));
        }
        public Studio(string file) {
            Text="SDVX 判定工作台";BackColor=Palette.Bg;ForeColor=Palette.Text;
            Font=new Font("Microsoft YaHei UI",9); AutoScaleMode=AutoScaleMode.Dpi;
            StartPosition=FormStartPosition.CenterScreen;MinimumSize=new Size(700,575);
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize=new Size(Math.Min(800,area.Width-36),Math.Min(895,area.Height-72));
            root.Dock=DockStyle.Fill;root.Padding=new Padding(16);root.ColumnCount=1;root.RowCount=4;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,62));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,52));root.RowStyles.Add(new RowStyle(SizeType.Absolute,30));Controls.Add(root);
            var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
            header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,112));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,80));
            var titles=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=2,Margin=Padding.Empty};
            titles.RowStyles.Add(new RowStyle(SizeType.Absolute,33));titles.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            LabelStyle(title,16,Palette.Text);LabelStyle(source,9,Palette.Muted);
            title.Text="SDVX 判定工作台";titles.Controls.Add(title,0,0);titles.Controls.Add(source,0,1);
            header.Controls.Add(titles,0,0);
            header.Controls.Add(Btn("本地选曲",delegate{OpenLibrary();}),1,0);
            header.Controls.Add(Btn("演示",delegate{SetChart(Chart.Demo(),"演示回放",true);}),2,0);
            root.Controls.Add(header,0,0);
            var content=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,Margin=Padding.Empty};
            content.RowCount=1;content.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,304));
            highway.Dock=DockStyle.Fill;highway.Margin=new Padding(0,0,12,0);content.Controls.Add(highway,0,0);
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Palette.Panel,Margin=Padding.Empty};
            var controls=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                ColumnCount=1,Padding=new Padding(12,8,12,12),BackColor=Palette.Panel};
            scroll.Controls.Add(controls); content.Controls.Add(scroll,1,0);root.Controls.Add(content,0,1);
            var speedRow=Pair(105);speed.Dock=DockStyle.Fill;speed.AccessibleName="游戏流速";
            SetCombo(speedMode,new[]{"HI-SPEED 倍率","曲首 LANE-SPEED","练习固定 LANE"});ConfigureSpeed(0,3);
            try{if(File.Exists(SpeedFile)){var s=File.ReadAllLines(SpeedFile);int m;double v;
                if(s.Length==2 && int.TryParse(s[0],out m) && m>=0 && m<=2 && double.TryParse(s[1],System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,out v) && v>0 && v<=3000)ConfigureSpeed(m,v);}}catch(IOException){}
            speedMode.SelectedIndexChanged+=delegate{if(!loadingSpeed){
                double first=chart.Tempo==null?120:chart.Tempo.BpmAt(0);
                double hi=previousSpeedMode==0?(double)speed.Value:(double)speed.Value/first;
                ConfigureSpeed(speedMode.SelectedIndex,speedMode.SelectedIndex==0?hi:hi*first);RememberSpeed();UpdateView();}};
            speed.ValueChanged+=delegate{if(!loadingSpeed){RememberSpeed();UpdateView();}};
            speedRow.Controls.Add(speed,0,0);speedRow.Controls.Add(speedMode,1,0);
            Add(controls,speedCaption,28);Add(controls,speedRow,31);
            Add(controls,Caption("实况输入"),28);
            var settings=Pair(118);
            port.Minimum=1;port.Maximum=65535;port.Value=1337;port.Dock=DockStyle.Fill;port.AccessibleName="SpiceAPI 本机端口";
            password.UseSystemPasswordChar=true;password.AccessibleName="SpiceAPI 密码";password.Dock=DockStyle.Fill;
            settings.Controls.Add(port,0,0);settings.Controls.Add(password,1,0);
            var labels=Pair(118);labels.Controls.Add(Hint("本机 API 端口"),0,0);labels.Controls.Add(Hint("密码（可留空）"),1,0);
            Add(controls,labels,23);Add(controls,settings,31);
            StyleButton(connect,"连接 spice2x",delegate{if(input=="SpiceAPI")StopInput("已停止采集");else BeginInput(true);});Add(controls,connect,36);
            LabelStyle(network,8,Palette.Muted);Add(controls,network,25);
            var practiceRow=Pair(144);
            StyleButton(practice,"控制器试打",delegate{if(input=="控制器")StopInput("已停止试打");else BeginInput(false);});
            practiceRow.Controls.Add(practice,0,0);practiceRow.Controls.Add(Btn("绑定文件…",delegate{ChooseBindings();}),1,0);
            Add(controls,practiceRow,35);LabelStyle(mapping,8,Palette.Muted);Add(controls,mapping,24);
            StyleButton(gameRecord,"录制游戏手台 · F8 对时",delegate{if(gameCapture)StopInput("已结束游戏录制。");else BeginInput(false,true);});Add(controls,gameRecord,35);
            LoadBindings();
            Add(controls,Caption("悬浮窗"),29);
            var placement=Pair(95);SetCombo(corner,new[]{"右上","左上","右下","左下"});
            SetCombo(monitor,Screen.AllScreens.Select((s,i)=>"显示器 "+(i+1)+(s.Primary?" · 主":"")).ToArray());
            placement.Controls.Add(corner,0,0);placement.Controls.Add(monitor,1,0);Add(controls,placement,31);
            StyleButton(overlay,"打开悬浮窗",delegate{ToggleHud();});Add(controls,overlay,35);
            Add(controls,Caption("最近打击"),29);LabelStyle(recent,10,Palette.Text);Add(controls,recent,70);
            var files=Pair(136);
            StyleButton(save,"另存本局回放…",delegate{Save();});files.Controls.Add(save,0,0);
            files.Controls.Add(Btn("打开上一局",delegate{if(File.Exists(LastFile))LoadPath(LastFile);else message="还没有已录制的上一局。";}),1,0);Add(controls,files,35);
            StyleButton(eventsButton,"按键明细 / 定位",delegate{ShowActions();});Add(controls,eventsButton,33);
            StyleButton(gamePlay,"回放到离线游戏",delegate{ToggleGameReplay();});Add(controls,gamePlay,35);
            var transport=Pair(88);StyleButton(play,"暂停",delegate{TogglePlay();});
            seek.Dock=DockStyle.Fill;seek.Maximum=10000;seek.TickStyle=TickStyle.None;seek.BackColor=Palette.Bg;
            seek.ValueChanged+=delegate{if(!adjusting && input.Length==0)Seek(Earliest+(Duration-Earliest)*seek.Value/10000.0);};
            transport.Controls.Add(play,0,0);transport.Controls.Add(seek,1,0);root.Controls.Add(transport,0,2);
            LabelStyle(detail,9,Palette.Muted);root.Controls.Add(detail,0,3);
            browser=new SongBrowser(PickSong,CloseLibrary,OpenFile){Visible=false};Controls.Add(browser);
            FormClosing+=delegate{timer.Stop();StopOutput();StopInput("");ReleaseHotkeys();music.Dispose();CloseHud();};
            Shown+=delegate{SetChart(chart,mode,false);if(file!=null)LoadPath(file);else OpenLibrary();};
            timer.Interval=16;timer.Tick+=delegate{UpdateView();};timer.Start();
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
        int previousSpeedMode;
        void ConfigureSpeed(int mode,double amount){
            loadingSpeed=true;
            previousSpeedMode=mode;speedMode.SelectedIndex=mode;speed.Minimum=.05m;speed.Maximum=3000;
            speed.Value=(decimal)Math.Round(Math.Max(mode>0?1:.05,Math.Min(mode>0?3000:20,amount)),mode>0?0:2);
            speed.Minimum=mode>0?1:.05m;speed.Maximum=mode>0?3000:20;speed.DecimalPlaces=mode>0?0:2;speed.Increment=mode>0?1:.05m;
            loadingSpeed=false;
        }
        void RememberSpeed(){
            try{Directory.CreateDirectory(Path.GetDirectoryName(SpeedFile));
                File.WriteAllLines(SpeedFile,new[]{speedMode.SelectedIndex.ToString(),speed.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)});}
            catch(IOException){}
        }
        void StopOutput(){
            if(gameReplay==null)return;
            gameReplay.Cancel();gameReplay.Wait();message=gameReplay.Status;gameReplay=null;ReleaseHotkeys();
        }
        void ToggleGameReplay(){
            if(gameReplay!=null){gameReplay.Cancel();return;}
            if(chart.Keys.Count==0 || input.Length!=0)return;
            if(!ArmHotkeys())return;
            if(running)TogglePlay();
            try{
                bool launched=false;
                if(offlineGame!=null && offlineGame.HasExited){offlineGame.Dispose();offlineGame=null;}
                var games=Process.GetProcessesByName("spice64").Concat(Process.GetProcessesByName("spice")).ToArray();
                int pid=0;try{
                    if(games.Length==0){OpenOfflineGame();launched=true;}
                    else if(offlineGame==null && games.Length!=1)throw new IOException("有多个游戏窗口，请保留要复盘的离线练习局。");
                    else pid=games[0].Id;
                }finally{foreach(var p in games)p.Dispose();}
                if(offlineGame!=null)pid=offlineGame.Id;
                gameReplay=new GameReplay(chart,offlineGame!=null?offlinePort:(int)port.Value,
                    offlineGame!=null?offlinePassword:password.Text,()=>ForegroundProcess(pid),launched);
                gameReplay.Prepare();message="在离线练习局选择同曲同难度，曲首按 F8 · F9 停止";
            }catch(Exception e){ReleaseHotkeys();message=e.Message;}
        }
        void OpenOfflineGame(){
            string root=Library.DefaultRoot(),exe=root==null?null:Path.Combine(root,"spice64.exe");
            if(!File.Exists(exe))throw new IOException("未找到 spice64.exe，请先在曲库位置选择本机 contents 目录。");
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoltexStudio","Offline");
            Directory.CreateDirectory(dir);
            string cfg=Path.Combine(dir,"spicetools.xml"),patch=Path.Combine(dir,"patches.json");
            if(bindingFile!=null && File.Exists(bindingFile) && !string.Equals(bindingFile,cfg,StringComparison.OrdinalIgnoreCase))File.Copy(bindingFile,cfg,true);
            string installed=Path.Combine(root,"lazy","spicetools_patch_manager.json");if(File.Exists(installed))File.Copy(installed,patch,true);
            var sock=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);sock.Start();
            try{offlinePort=((System.Net.IPEndPoint)sock.LocalEndpoint).Port;}finally{sock.Stop();}
            offlinePassword=Guid.NewGuid().ToString("N");
            string args="-ea -w -api "+offlinePort+" -apipass "+offlinePassword+" -cfgpath \""+cfg+"\" -patchcfgpath \""+patch+"\" -y \""+Path.Combine(dir,"practice.log")+"\"";
            offlineGame=Process.Start(new ProcessStartInfo(exe,args){WorkingDirectory=root,UseShellExecute=false});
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
                if(Directory.Exists(LocalMusic))dialog.InitialDirectory=LocalMusic;
                if(dialog.ShowDialog(this)==DialogResult.OK)LoadPath(dialog.FileName);
            }
        }
        void OpenLibrary(){
            StopOutput();
            if(input.Length>0)StopInput("采集已结束，可返回工作台回放或保存。");
            else if(running)TogglePlay();
            root.Visible=false;browser.EnterLibrary();
        }
        void CloseLibrary(){browser.LeaveLibrary();root.Visible=true;}
        void PickSong(Song song,SongChart selection,bool controller){
            try{
                var next=Readers.Load(selection.Path);
                next.SongId=song.Id;next.Difficulty=selection.Kind;
                SetChart(next,"谱面预览",false);
                songTitle=song.Title+"  ·  "+selection;
                string audioIssue="";
                try{music.Open(selection.Audio);}catch(Exception e){audioIssue=e.Message;}
                CloseLibrary();
                if(controller)BeginInput(false);else TogglePlay();
                if(audioIssue.Length>0)message=audioIssue;
                UpdateView();
            }catch(Exception e){MessageBox.Show(this,e.Message,"载入曲目失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        void LoadPath(string file){
            try{var c=Readers.Load(file);CloseLibrary();SetChart(c,c.Estimated?"估算回放":c.Replay?"判定记录":"谱面预览",false);
                if(c.SongId!=0){var s=browser.FindSong(c.SongId);var d=s==null?null:s.Charts.FirstOrDefault(x=>x.Kind==c.Difficulty);
                    if(d!=null){songTitle=s.Title+"  ·  "+d;if(d.Audio!=null)music.Open(d.Audio);}else message="本局回放已载入，本机曲库未找到对应音轨。";}
            }
            catch(Exception e){MessageBox.Show(this,e.Message,"打开失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        void SetChart(Chart value,string name,bool autoPlay){
            StopOutput();StopInput("");music.Dispose();musicPlaying=false;songTitle=null;chart=value;mode=name;baseTime=Earliest;running=autoPlay;origin=Stopwatch.GetTimestamp();
            if(value.Estimated && value.Keys.Count!=0){
                if(value.SpeedMode>=0)ConfigureSpeed(value.SpeedMode,value.SpeedValue);
                else ConfigureSpeed(value.FixedLane>0?2:0,value.FixedLane>0?value.FixedLane:value.HiSpeed);
            }
            message=value.Replay?"白色 BT，橙色 FX。带符号的毫秒数显示打击早晚，粉色叉号标出异常操作。":"打开悬浮窗可预览谱面。";
            UpdateView();
        }
        double At(long stamp){return Math.Max(Earliest,baseTime+(running?(stamp-origin)/Hz:0));}
        void StopMusic(){
            if(!musicPlaying)return;
            musicPlaying=false;
            try{music.Pause();}catch(IOException e){message=e.Message;}
        }
        void Seek(double t){
            StopMusic();
            if(running && music.IsOpen && input!="SpiceAPI" && !gameCapture && t>=0 && t<music.Length){
                try{music.Play(t);musicPlaying=true;}catch(IOException e){message=e.Message;}
            }
            baseTime=t;origin=Stopwatch.GetTimestamp();lastMusicPoll=0;
        }
        void ReadMusicClock(){
            if(!musicPlaying)return;
            try{
                long stamp=Stopwatch.GetTimestamp();if(stamp-lastMusicPoll<Hz*.16)return;
                double position=music.Position;
                double predicted=At(stamp);
                baseTime=lastMusicPoll==0 || Math.Abs(predicted-position)>.12?position:
                    predicted+Math.Max(-.005,Math.Min(.005,position-predicted));origin=stamp;lastMusicPoll=stamp;
                if(position>=music.Length-.025)musicPlaying=false;
            }catch(IOException e){StopMusic();message=e.Message;}
        }
        void TogglePlay(){
            if(input.Length>0){StopInput("采集结束，可回放或保存已记录打击。");return;}
            if(running){ReadMusicClock();baseTime=At(Stopwatch.GetTimestamp());running=false;StopMusic();}
            else{running=true;Seek(baseTime>=Duration-.001?Earliest:baseTime);}
        }
        void BeginInput(bool external,bool game=false){
            StopOutput();
            if(!external){
                if(bindingFile==null)ChooseBindings();else LoadBindings();
                if(bindings==null){message=mapping.Text;return;}
            }
            string name=external?"SpiceAPI":"控制器";
            var first=chart.Notes.FirstOrDefault(n=>n.Lane<6 && !n.Tick);
            if(first==null)first=chart.Notes.FirstOrDefault(n=>n.Lane>=6);
            if(first==null){message="这份谱面没有可用于对时的按键或旋钮起点。";return;}
            StopInput("");if(game && !ArmHotkeys())return;
            gameCapture=game;chart=chart.CopyForInput();input=name;mode=game?"游戏手台录制":name+" · 估算";
            anchor=first;
            armed=true;running=false;baseTime=anchor.Time;mask=0;liveKnobs=new Knobs();
            message=anchor.Lane>=6?"首次转动对时 · "+Chart.Lanes[anchor.Lane]:
                "首组按键对时 · "+string.Join(" + ",AnchorGroup().Select(n=>Chart.Lanes[n.Lane]));
            if(!external && music.IsOpen){baseTime=0;message="正在连接手台，连接后从曲首开始。";}
            if(game){baseTime=0;message="离线游戏曲首按 F8 开始录制，F9 结束。";}
            reader=external?(IInputReader)new SpiceReader((int)port.Value,password.Text):new ControllerReader(bindings);
            reader.Start();
            highway.Focus();
        }
        void StopInput(string text,bool drain=true){
            StopMusic();
            if(input.Length>0){
                if(reader!=null && drain){
                    long end=Stopwatch.GetTimestamp();
                    foreach(var s in reader.Drain()){if(s.Mask<0 || s.Stamp>end)break;Accept(s);}
                }
                bool started=running || preRoll.Count>1 && preRoll.Any(s=>s.Mask!=preRoll[0].Mask || !s.Knobs.Same(preRoll[0].Knobs));
                if(armed && preRoll.Count>0)FlushPreRoll(preRoll[0].Stamp,0);
                baseTime=gameCapture?At(Stopwatch.GetTimestamp()):Math.Min(Duration,At(Stopwatch.GetTimestamp()));
                chart.EndOfTake=Math.Max(baseTime,Math.Max(chart.Keys.Count>0?chart.Keys.Last().Time:0,chart.KnobTrace.Count>0?chart.KnobTrace.Last().Time:0));
                if(started && chart.Keys.Count>0){
                    try{Directory.CreateDirectory(Path.GetDirectoryName(LastFile));Readers.SaveEstimate(chart,LastFile);text+=" 已保存上一局。";}
                    catch(Exception e){text+=" 自动保存失败 · "+e.Message;}
                }
                running=false;mode="估算回放";
            }
            if(reader!=null){reader.Dispose();reader=null;}
            input="";armed=false;preRoll.Clear();if(gameCapture)ReleaseHotkeys();gameCapture=false;mask=0;liveKnobs=new Knobs();message=text;
        }
        System.Collections.Generic.IEnumerable<Note> AnchorGroup(){
            return chart.Visible(anchor.Time-.00001,anchor.Time+.00001)
                .Where(n=>n.Lane<6 && !n.Tick && Math.Abs(n.Time-anchor.Time)<.00001);
        }
        void InputSample(int next,long stamp,bool baseline) {
            int pressed=next&~mask;mask=next;
            if(!armed)RecordKeyPoint(At(stamp),next,baseline);
            if(gameCapture && armed || baseline || pressed==0)return;
            if(armed){
                if(anchor.Lane>=6)return;
                var first=AnchorGroup().Where(n=>(pressed&(1<<n.Lane))!=0).ToArray();
                if(first.Length==0)return;
                StartClock(stamp);
                foreach(var n in first){n.Hit=anchor.Time;n.Grade="对时";pressed &= ~(1<<n.Lane);}
                message="相对首键的时间偏差 · 采样与首键误差会影响结果。";
            }
            double t=At(stamp);
            for(int i=0;i<6;i++)if((pressed&(1<<i))!=0)chart.Match(i,t);
        }
        void StartClock(long stamp){
            FlushPreRoll(stamp,anchor.Time);
            origin=stamp;baseTime=anchor.Time;running=true;armed=false;
            chart.RecordKnobs(baseTime,liveKnobs);
        }
        void RecordKeyPoint(double t,int next,bool baseline){
            if(chart.Keys.Count>0)t=Math.Max(chart.Keys.Last().Time,t);
            chart.RecordKeys(t,next,baseline);
        }
        void FlushPreRoll(long stamp,double t){
            foreach(var s in preRoll){double at=t+(s.Stamp-stamp)/Hz;RecordKeyPoint(at,s.Mask,s.Baseline);RecordInputKnobs(at,s.Knobs);}preRoll.Clear();
        }
        void SetKnobs(Knobs knobs,long stamp){
            liveKnobs=knobs;
            if(armed && !gameCapture && anchor.Lane>=6 && (anchor.Lane==6?knobs.Left:knobs.Right).Direction!=0){
                StartClock(stamp);message="已按旋钮起点对时。";
            }
            if(running && input.Length>0)RecordInputKnobs(gameCapture?At(stamp):Math.Min(Duration,At(stamp)),knobs);
        }
        void RecordInputKnobs(double time,Knobs knobs){
            if(chart.KnobTrace.Count>0)time=Math.Max(time,chart.KnobTrace[chart.KnobTrace.Count-1].Time);
            chart.RecordKnobs(time,knobs);
        }
        void LoadBindings(){
            bindings=null;
            if(bindingFile==null){mapping.Text="请选择 spice2x 的 spicetools.xml";return;}
            try{bindings=ControllerBindings.Load(bindingFile);mapping.Text=bindings.Summary;}
            catch(Exception e){mapping.Text=e.Message;}
        }
        void ChooseBindings(){
            using(var dialog=new OpenFileDialog{Title="选择游戏使用的 spice2x 绑定文件",Filter="spice2x 配置|*.xml",RestoreDirectory=true}){
                if(bindingFile!=null && File.Exists(bindingFile))dialog.InitialDirectory=Path.GetDirectoryName(bindingFile);
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                if(input=="控制器")StopInput("绑定文件已更换，再次点击控制器试打开始采集。");
                bindingFile=dialog.FileName;LoadBindings();
            }
        }
        void Save(){
            using(var d=new SaveFileDialog{Filter="估算记录 CSV|*.csv",FileName="SDVX-估算-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv"}){
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                try{Readers.SaveEstimate(chart,d.FileName);message="已保存 "+Path.GetFileName(d.FileName);}
                catch(Exception e){MessageBox.Show(this,e.Message,"保存失败");}
            }
        }
        static string Description(Note n){
            string grade=n.ShortGrade;
            return Chart.Lanes[n.Lane]+"   "+grade+(n.Offset.HasValue?"   "+Chart.Ms(n.Offset.Value):"");
        }
        void UpdateView(){
            timer.Interval=running || input.Length>0?24:80;
            if(gameReplay!=null){message=gameReplay.Status;if(gameReplay.Done){gameReplay=null;ReleaseHotkeys();}}
            ReadMusicClock();
            if(reader!=null){
                foreach(var s in reader.Drain()){
                    if(s.Mask<0){
                        if(!armed || preRoll.Count>0){StopInput("输入连接或队列中断，此处结束记录。",false);break;}
                        mask=0;liveKnobs=new Knobs();continue;
                    }
                    Accept(s);
                }
            }
            double now=At(Stopwatch.GetTimestamp());
            if(running && baseTime<0 && now>=0 && !musicPlaying && music.IsOpen && input.Length==0)Seek(now);
            if(now>=Duration && mode=="演示回放" && running){Seek(0);now=0;}
            if(now>=Duration && !gameCapture){if(input.Length>0)StopInput("采集结束，可保存本次估算记录。");
                running=false;StopMusic();now=baseTime=Duration;}
            double bpm=chart.Tempo==null?120:chart.Tempo.BpmAt(now);
            int speedType=speedMode.SelectedIndex;
            double hi=speedType==0?(double)speed.Value:(double)speed.Value/(speedType==2?bpm:chart.Tempo==null?120:chart.Tempo.BpmAt(0));
            double lane=hi*bpm;
            if(input.Length>0){chart.HiSpeed=hi;chart.FixedLane=speedType==2?lane:0;chart.SpeedMode=speedType;chart.SpeedValue=(double)speed.Value;}
            var frame=new Frame{Time=now,Stamp=Stopwatch.GetTimestamp(),Moving=running,Tempo=chart.Tempo,HiSpeed=hi,
                FixedLane=speedType==2 || chart.Tempo==null?lane:0,Source=armed?mode+" · 等待对时":mode,
                Knobs=input.Length>0?liveKnobs:chart.KnobsAt(now),Mask=input.Length>0?mask:chart.MaskAt(now),Corner=corner.SelectedIndex,Monitor=monitor.SelectedIndex};
            var visible=chart.Visible(now-Math.Max(1.5,frame.Behind),now+frame.Ahead+.15).Take(4096).ToList();
            var hits=visible.Where(n=>n.Hit.HasValue && n.Hit.Value<=now && n.Hit.Value>=now-1.5)
                .OrderByDescending(n=>n.Hit).Take(3).ToArray();
            frame.Notes=visible;frame.Latest=hits.Length==0?"":Description(hits[0]);
            var actions=chart.RecentActions(now,128);frame.KeyActions=actions;if(actions.Length>0)frame.Latest=actions[0].ToString();
            highway.Current=frame;
            if(hud!=null && hud.HasExited)CloseHud();
            if(channel!=null)channel.Write(frame);
            if(frame.Stamp-lastUi<Hz*.09 && running)return;lastUi=frame.Stamp;
            speedCaption.Text="HI-SPEED "+hi.ToString("0.00")+"   ·   LANE "+lane.ToString("0");
            source.Text=(songTitle??chart.Title)+"   /   "+mode+"   /   "+Chart.Clock(Duration);
            detail.Text=message; recent.Text=hits.Length==0?"—":string.Join(Environment.NewLine,hits.Select(Description));
            if(actions.Length>0)recent.Text=string.Join(Environment.NewLine,actions.Take(3).Select(a=>a.ToString()));
            network.Text=reader==null?"仅连接本机 · 读取按键和旋钮":reader.Status;
            connect.Text=input=="SpiceAPI"?"断开 spice2x":"连接 spice2x";practice.Text=input=="控制器"?"结束试打":"控制器试打";
            connect.Enabled=input!="控制器" && gameReplay==null;practice.Enabled=input!="SpiceAPI" && !gameCapture && gameReplay==null;
            gameRecord.Enabled=(input.Length==0 || gameCapture) && gameReplay==null;gameRecord.Text=gameCapture?"结束游戏录制":"录制游戏手台 · F8 对时";
            port.Enabled=password.Enabled=input.Length==0 && gameReplay==null;
            gamePlay.Enabled=gameReplay!=null || input.Length==0 && chart.Keys.Count>0;gamePlay.Text=gameReplay==null?"回放到离线游戏":"停止游戏回放 · F9";
            eventsButton.Enabled=input.Length==0 && chart.Actions.Count>0 && gameReplay==null;
            play.Text=input.Length>0?"结束采集":running?"暂停":"播放";
            play.Enabled=gameReplay==null;save.Enabled=input.Length==0 && chart.Estimated;seek.Enabled=input.Length==0 && gameReplay==null;
            if(!seek.Capture){adjusting=true;seek.Value=Math.Max(0,Math.Min(10000,(int)(10000*(now-Earliest)/(Duration-Earliest))));adjusting=false;}
        }
        void Accept(Sample s){
            if(armed && input=="控制器" && music.IsOpen && !gameCapture && s.Baseline){
                armed=false;running=true;message="跟随音乐试打 · 显示按键相对谱面的估算偏差。";Seek(0);
            }
            if(armed && !gameCapture)preRoll.Add(s);
            if(gameCapture && !armed && s.Stamp<origin)return;
            SetKnobs(s.Knobs,s.Stamp);InputSample(s.Mask,s.Stamp,s.Baseline);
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
