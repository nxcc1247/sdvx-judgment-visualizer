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
        readonly Label title=new Label(), source=new Label(), detail=new Label(), network=new Label(), recent=new Label();
        readonly TrackBar seek=new TrackBar();
        readonly Button play=new Button(), overlay=new Button(), connect=new Button(), practice=new Button(), save=new Button();
        readonly ComboBox corner=new ComboBox(), monitor=new ComboBox();
        readonly NumericUpDown port=new NumericUpDown(); readonly TextBox password=new TextBox();
        readonly Timer timer=new Timer();
        Chart chart=Chart.Demo();
        string mode="演示回放",input="",message="";
        double baseTime=0; long origin;
        bool running,armed,adjusting;
        int mask;
        SpiceReader spice; FrameChannel channel; Process hud;
        System.Threading.EventWaitHandle hudStop;
        string token; Note anchor;
        readonly Keys[] practiceKeys={Keys.D,Keys.F,Keys.J,Keys.K,Keys.C,Keys.M};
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
            StartPosition=FormStartPosition.CenterScreen;MinimumSize=new Size(806,620);ClientSize=new Size(932,658);KeyPreview=true;
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=4};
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
            header.Controls.Add(Btn("打开谱面 / CSV",delegate{OpenFile();}),1,0);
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
            Add(controls,Caption("实况输入"),28);
            var settings=Pair(118);
            port.Minimum=1;port.Maximum=65535;port.Value=1337;port.Dock=DockStyle.Fill;port.AccessibleName="SpiceAPI 本机端口";
            password.UseSystemPasswordChar=true;password.AccessibleName="SpiceAPI 密码";password.Dock=DockStyle.Fill;
            settings.Controls.Add(port,0,0);settings.Controls.Add(password,1,0);
            var labels=Pair(118);labels.Controls.Add(Hint("本机 API 端口"),0,0);labels.Controls.Add(Hint("密码（可留空）"),1,0);
            Add(controls,labels,23);Add(controls,settings,31);
            StyleButton(connect,"连接 spice2x",delegate{if(spice!=null)StopInput("已停止采集");else BeginInput(true);});Add(controls,connect,36);
            LabelStyle(network,8,Palette.Muted);Add(controls,network,25);
            StyleButton(practice,"键盘试打",delegate{if(input=="键盘")StopInput("已停止试打");else BeginInput(false);});
            Add(controls,practice,35);Add(controls,Hint("BT  用 D F J K　　　 FX  用 C M"),23);
            Add(controls,Caption("悬浮窗"),29);
            var placement=Pair(95);SetCombo(corner,new[]{"右上","左上","右下","左下"});
            SetCombo(monitor,Screen.AllScreens.Select((s,i)=>"显示器 "+(i+1)+(s.Primary?" · 主":"")).ToArray());
            placement.Controls.Add(corner,0,0);placement.Controls.Add(monitor,1,0);Add(controls,placement,31);
            StyleButton(overlay,"打开悬浮窗",delegate{ToggleHud();});Add(controls,overlay,35);
            Add(controls,Caption("最近打击"),29);LabelStyle(recent,10,Palette.Text);Add(controls,recent,70);
            StyleButton(save,"保存本次估算记录…",delegate{Save();});Add(controls,save,34);
            var transport=Pair(88);StyleButton(play,"暂停",delegate{TogglePlay();});
            seek.Dock=DockStyle.Fill;seek.Maximum=10000;seek.TickStyle=TickStyle.None;seek.BackColor=Palette.Bg;
            seek.ValueChanged+=delegate{if(!adjusting && input.Length==0)Seek(chart.Duration*seek.Value/10000.0);};
            transport.Controls.Add(play,0,0);transport.Controls.Add(seek,1,0);root.Controls.Add(transport,0,2);
            LabelStyle(detail,9,Palette.Muted);root.Controls.Add(detail,0,3);
            Deactivate+=delegate{if(input=="键盘")mask=0;};
            FormClosing+=delegate{timer.Stop();if(spice!=null)spice.Dispose();CloseHud();};
            Shown+=delegate{SetChart(chart,mode,true);if(file!=null)LoadPath(file);};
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
        void LoadPath(string file){
            try{var c=Readers.Load(file);SetChart(c,c.Estimated?"估算回放":c.Replay?"判定记录":"谱面预览",false);}
            catch(Exception e){MessageBox.Show(this,e.Message,"打开失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        void SetChart(Chart value,string name,bool autoPlay){
            StopInput("");chart=value;mode=name;baseTime=0;running=autoPlay;origin=Stopwatch.GetTimestamp();
            message=value.Replay?"空心为谱面位置，蓝色为打早，橙色为打晚。":"打开悬浮窗可预览谱面。连接或试打后，用第一组 BT / FX 按键对时。";
            UpdateView();
        }
        double At(long stamp){return baseTime+(running?(stamp-origin)/Hz:0);}
        void Seek(double t){baseTime=t;origin=Stopwatch.GetTimestamp();}
        void TogglePlay(){
            if(input.Length>0){StopInput("采集结束，可回放或保存已记录打击。");return;}
            if(running){baseTime=At(Stopwatch.GetTimestamp());running=false;}
            else{if(baseTime>=chart.Duration-.001)baseTime=0;origin=Stopwatch.GetTimestamp();running=true;}
        }
        void BeginInput(bool external){
            string name=external?"SpiceAPI":"键盘";
            var first=chart.Notes.FirstOrDefault(n=>n.Lane<6 && !n.Tick);
            if(first==null){message="这份谱面没有可用于对时的 BT / FX 起点。";return;}
            StopInput("");chart=chart.CopyForInput();input=name;mode=name+" · 估算";
            anchor=chart.Notes.First(n=>n.Lane<6 && !n.Tick);armed=true;running=false;baseTime=anchor.Time;mask=0;
            message="首组按键对时 · "+string.Join(" + ",AnchorGroup().Select(n=>Chart.Lanes[n.Lane]));
            if(external){spice=new SpiceReader((int)port.Value,password.Text);spice.Start();}
            highway.Focus();
        }
        void StopInput(string text){
            if(input.Length>0){baseTime=Math.Min(chart.Duration,At(Stopwatch.GetTimestamp()));running=false;mode="估算回放";}
            if(spice!=null){spice.Dispose();spice=null;}
            input="";armed=false;mask=0;message=text;
        }
        System.Collections.Generic.IEnumerable<Note> AnchorGroup(){
            return chart.Visible(anchor.Time-.00001,anchor.Time+.00001)
                .Where(n=>n.Lane<6 && !n.Tick && Math.Abs(n.Time-anchor.Time)<.00001);
        }
        void InputSample(int next,long stamp,bool baseline) {
            int pressed=next&~mask;mask=next;if(baseline || pressed==0)return;
            if(armed){
                var first=AnchorGroup().Where(n=>(pressed&(1<<n.Lane))!=0).ToArray();
                if(first.Length==0)return;
                origin=stamp;baseTime=anchor.Time;running=true;armed=false;
                foreach(var n in first){n.Hit=anchor.Time;n.Grade="对时";pressed &= ~(1<<n.Lane);}
                message="相对首键的时间偏差 · 采样与首键误差会影响结果。";
            }
            double t=At(stamp);
            for(int i=0;i<6;i++)if((pressed&(1<<i))!=0)chart.Match(i,t);
        }
        bool PracticeKey(KeyEventArgs e,bool down){
            if(input!="键盘")return false;
            int lane=Array.IndexOf(practiceKeys,e.KeyCode);if(lane<0)return false;
            int value=down?mask|(1<<lane):mask&~(1<<lane);
            InputSample(value,Stopwatch.GetTimestamp(),false);e.Handled=true;return true;
        }
        protected override void OnKeyDown(KeyEventArgs e){if(!PracticeKey(e,true))base.OnKeyDown(e);}
        protected override void OnKeyUp(KeyEventArgs e){if(!PracticeKey(e,false))base.OnKeyUp(e);}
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
            if(spice!=null){
                foreach(var s in spice.Drain()){
                    if(s.Mask<0){
                        if(!armed){StopInput("连接中断，已保留此前的记录。");break;}
                        mask=0;continue;
                    }
                    InputSample(s.Mask,s.Stamp,s.Baseline);
                }
            }
            double now=At(Stopwatch.GetTimestamp());
            if(now>=chart.Duration && mode=="演示回放" && running){Seek(0);now=0;}
            if(now>=chart.Duration){if(input.Length>0)StopInput("采集结束，可保存本次估算记录。");
                running=false;now=baseTime=chart.Duration;}
            var visible=chart.Visible(now-1.5,now+1.7).Take(4096).ToList();
            var hits=visible.Where(n=>n.Hit.HasValue && n.Hit.Value<=now && n.Hit.Value>=now-1.5)
                .OrderByDescending(n=>n.Hit).Take(3).ToArray();
            var frame=new Frame{Time=now,Source=armed?mode+" · 等待首键":mode,Latest=hits.Length==0?"":Description(hits[0]),
                Notes=visible,Mask=mask,Corner=corner.SelectedIndex,Monitor=monitor.SelectedIndex};
            highway.Current=frame;highway.Invalidate();
            source.Text=chart.Title+"   /   "+mode+"   /   "+Chart.Clock(chart.Duration);
            detail.Text=message; recent.Text=hits.Length==0?"—":string.Join(Environment.NewLine,hits.Select(Description));
            network.Text=spice==null?"仅连接 127.0.0.1 · 只读按键":spice.Status;
            connect.Text=spice==null?"连接 spice2x":"断开 spice2x";practice.Text=input=="键盘"?"结束试打":"键盘试打";
            connect.Enabled=input!="键盘";practice.Enabled=spice==null;port.Enabled=password.Enabled=input.Length==0;
            play.Text=input.Length>0?"结束采集":running?"暂停":"播放";
            save.Enabled=input.Length==0 && chart.Estimated;seek.Enabled=input.Length==0;
            if(!seek.Capture){adjusting=true;seek.Value=Math.Max(0,Math.Min(10000,(int)(10000*now/chart.Duration)));adjusting=false;}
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
