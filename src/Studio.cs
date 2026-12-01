using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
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
        double Duration {get{return Math.Max(chart.Duration,music.Length);}}
        readonly Label title=new Label(), source=new Label(), detail=new Label(), network=new Label(), recent=new Label();
        readonly TrackBar seek=new TrackBar();
        readonly TrackBar scrollSpeed=new TrackBar();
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
            var speedCaption=Caption("");
            scrollSpeed.Minimum=2;scrollSpeed.Maximum=16;scrollSpeed.Value=4;scrollSpeed.LargeChange=2;
            scrollSpeed.TickFrequency=2;scrollSpeed.Dock=DockStyle.Fill;scrollSpeed.AccessibleName="谱面流速";
            scrollSpeed.BackColor=Palette.Panel;
            speedCaption.Text="谱面流速   1.00×";
            scrollSpeed.ValueChanged+=delegate{speedCaption.Text="谱面流速   "+(scrollSpeed.Value*.25).ToString("0.00")+"×";UpdateView();};
            Add(controls,speedCaption,28);Add(controls,scrollSpeed,35);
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
            LoadBindings();
            Add(controls,Caption("悬浮窗"),29);
            var placement=Pair(95);SetCombo(corner,new[]{"右上","左上","右下","左下"});
            SetCombo(monitor,Screen.AllScreens.Select((s,i)=>"显示器 "+(i+1)+(s.Primary?" · 主":"")).ToArray());
            placement.Controls.Add(corner,0,0);placement.Controls.Add(monitor,1,0);Add(controls,placement,31);
            StyleButton(overlay,"打开悬浮窗",delegate{ToggleHud();});Add(controls,overlay,35);
            Add(controls,Caption("最近打击"),29);LabelStyle(recent,10,Palette.Text);Add(controls,recent,70);
            StyleButton(save,"保存本次估算记录…",delegate{Save();});Add(controls,save,34);
            var transport=Pair(88);StyleButton(play,"暂停",delegate{TogglePlay();});
            seek.Dock=DockStyle.Fill;seek.Maximum=10000;seek.TickStyle=TickStyle.None;seek.BackColor=Palette.Bg;
            seek.ValueChanged+=delegate{if(!adjusting && input.Length==0)Seek(Duration*seek.Value/10000.0);};
            transport.Controls.Add(play,0,0);transport.Controls.Add(seek,1,0);root.Controls.Add(transport,0,2);
            LabelStyle(detail,9,Palette.Muted);root.Controls.Add(detail,0,3);
            browser=new SongBrowser(PickSong,CloseLibrary,OpenFile){Visible=false};Controls.Add(browser);
            FormClosing+=delegate{timer.Stop();if(reader!=null)reader.Dispose();music.Dispose();CloseHud();};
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
            if(input.Length>0)StopInput("采集已结束，可返回工作台回放或保存。");
            else if(running)TogglePlay();
            root.Visible=false;browser.EnterLibrary();
        }
        void CloseLibrary(){browser.LeaveLibrary();root.Visible=true;}
        void PickSong(Song song,SongChart selection,bool controller){
            try{
                var next=Readers.Load(selection.Path);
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
            try{var c=Readers.Load(file);CloseLibrary();SetChart(c,c.Estimated?"估算回放":c.Replay?"判定记录":"谱面预览",false);}
            catch(Exception e){MessageBox.Show(this,e.Message,"打开失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        void SetChart(Chart value,string name,bool autoPlay){
            StopInput("");music.Dispose();musicPlaying=false;songTitle=null;chart=value;mode=name;baseTime=0;running=autoPlay;origin=Stopwatch.GetTimestamp();
            message=value.Replay?"空心为谱面位置，蓝色为打早，橙色为打晚。":"打开悬浮窗可预览谱面。连接或试打后，用第一组 BT / FX 按键对时。";
            UpdateView();
        }
        double At(long stamp){return Math.Max(0,baseTime+(running?(stamp-origin)/Hz:0));}
        void StopMusic(){
            if(!musicPlaying)return;
            musicPlaying=false;
            try{music.Pause();}catch(IOException e){message=e.Message;}
        }
        void Seek(double t){
            StopMusic();
            if(running && music.IsOpen && input!="SpiceAPI" && t<music.Length){
                try{music.Play(t);musicPlaying=true;}catch(IOException e){message=e.Message;}
            }
            baseTime=t;origin=Stopwatch.GetTimestamp();
        }
        void ReadMusicClock(){
            if(!musicPlaying)return;
            try{
                double position=music.Position;
                baseTime=position;origin=Stopwatch.GetTimestamp();
                if(position>=music.Length-.025)musicPlaying=false;
            }catch(IOException e){StopMusic();message=e.Message;}
        }
        void TogglePlay(){
            if(input.Length>0){StopInput("采集结束，可回放或保存已记录打击。");return;}
            if(running){ReadMusicClock();baseTime=At(Stopwatch.GetTimestamp());running=false;StopMusic();}
            else{running=true;Seek(baseTime>=Duration-.001?0:baseTime);}
        }
        void BeginInput(bool external){
            if(!external){
                if(bindingFile==null)ChooseBindings();else LoadBindings();
                if(bindings==null){message=mapping.Text;return;}
            }
            string name=external?"SpiceAPI":"控制器";
            var first=chart.Notes.FirstOrDefault(n=>n.Lane<6 && !n.Tick);
            if(first==null)first=chart.Notes.FirstOrDefault(n=>n.Lane>=6);
            if(first==null){message="这份谱面没有可用于对时的按键或旋钮起点。";return;}
            StopInput("");chart=chart.CopyForInput();input=name;mode=name+" · 估算";
            anchor=first;
            armed=true;running=false;baseTime=anchor.Time;mask=0;liveKnobs=new Knobs();
            message=anchor.Lane>=6?"首次转动对时 · "+Chart.Lanes[anchor.Lane]:
                "首组按键对时 · "+string.Join(" + ",AnchorGroup().Select(n=>Chart.Lanes[n.Lane]));
            if(!external && music.IsOpen){baseTime=0;message="正在连接手台，连接后从曲首开始。";}
            reader=external?(IInputReader)new SpiceReader((int)port.Value,password.Text):new ControllerReader(bindings);
            reader.Start();
            highway.Focus();
        }
        void StopInput(string text){
            StopMusic();
            if(input.Length>0){
                baseTime=Math.Min(Duration,At(Stopwatch.GetTimestamp()));
                if(running)RecordInputKnobs(baseTime,new Knobs());
                running=false;mode="估算回放";
            }
            if(reader!=null){reader.Dispose();reader=null;}
            input="";armed=false;mask=0;liveKnobs=new Knobs();message=text;
        }
        System.Collections.Generic.IEnumerable<Note> AnchorGroup(){
            return chart.Visible(anchor.Time-.00001,anchor.Time+.00001)
                .Where(n=>n.Lane<6 && !n.Tick && Math.Abs(n.Time-anchor.Time)<.00001);
        }
        void InputSample(int next,long stamp,bool baseline) {
            int pressed=next&~mask;mask=next;if(baseline || pressed==0)return;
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
            origin=stamp;baseTime=anchor.Time;running=true;armed=false;
            chart.RecordKnobs(baseTime,liveKnobs);
        }
        void SetKnobs(Knobs knobs,long stamp){
            liveKnobs=knobs;
            if(armed && anchor.Lane>=6 && (anchor.Lane==6?knobs.Left:knobs.Right).Direction!=0){
                StartClock(stamp);message="已按旋钮起点对时。";
            }
            if(running && input.Length>0)RecordInputKnobs(Math.Min(Duration,At(stamp)),knobs);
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
            timer.Interval=running || input.Length>0?16:80;
            ReadMusicClock();
            if(reader!=null){
                foreach(var s in reader.Drain()){
                    if(s.Mask<0){
                        if(!armed){StopInput("连接中断，已保留此前的记录。");break;}
                        mask=0;liveKnobs=new Knobs();continue;
                    }
                    if(armed && input=="控制器" && music.IsOpen && s.Baseline){
                        armed=false;running=true;message="跟随音乐试打 · 显示按键相对谱面的估算偏差。";Seek(0);
                    }
                    SetKnobs(s.Knobs,s.Stamp);
                    InputSample(s.Mask,s.Stamp,s.Baseline);
                }
            }
            double now=At(Stopwatch.GetTimestamp());
            if(now>=Duration && mode=="演示回放" && running){Seek(0);now=0;}
            if(now>=Duration){if(input.Length>0)StopInput("采集结束，可保存本次估算记录。");
                running=false;StopMusic();now=baseTime=Duration;}
            var frame=new Frame{Time=now,ScrollSpeed=scrollSpeed.Value*.25f,Source=armed?mode+" · 等待对时":mode,
                Knobs=input.Length>0?liveKnobs:chart.KnobsAt(now),Mask=mask,Corner=corner.SelectedIndex,Monitor=monitor.SelectedIndex};
            var visible=chart.Visible(now-Math.Max(1.5,frame.Behind),now+Math.Max(.15,frame.Ahead)).Take(4096).ToList();
            var hits=visible.Where(n=>n.Hit.HasValue && n.Hit.Value<=now && n.Hit.Value>=now-1.5)
                .OrderByDescending(n=>n.Hit).Take(3).ToArray();
            frame.Notes=visible;frame.Latest=hits.Length==0?"":Description(hits[0]);
            highway.Current=frame;highway.Invalidate();
            source.Text=(songTitle??chart.Title)+"   /   "+mode+"   /   "+Chart.Clock(Duration);
            detail.Text=message; recent.Text=hits.Length==0?"—":string.Join(Environment.NewLine,hits.Select(Description));
            network.Text=reader==null?"仅连接本机 · 读取按键和旋钮":reader.Status;
            connect.Text=input=="SpiceAPI"?"断开 spice2x":"连接 spice2x";practice.Text=input=="控制器"?"结束试打":"控制器试打";
            connect.Enabled=input!="控制器";practice.Enabled=input!="SpiceAPI";port.Enabled=password.Enabled=input.Length==0;
            play.Text=input.Length>0?"结束采集":running?"暂停":"播放";
            save.Enabled=input.Length==0 && chart.Estimated;seek.Enabled=input.Length==0;
            if(!seek.Capture){adjusting=true;seek.Value=Math.Max(0,Math.Min(10000,(int)(10000*now/Duration)));adjusting=false;}
            if(hud!=null && hud.HasExited)CloseHud();
            if(channel!=null)channel.Write(frame);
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
