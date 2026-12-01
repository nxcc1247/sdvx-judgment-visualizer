using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class SongBrowser : UserControl {
        readonly TextBox search=new TextBox();
        readonly ComboBox kind=new ComboBox(),level=new ComboBox();
        readonly TableLayoutPanel difficulty=Table(3);
        readonly Label noCover=TextLabel("暂无曲绘",11,Palette.Muted);
        readonly ListBox list=new ListBox();
        readonly Label count,track,artist,info,status;
        readonly PictureBox cover=new PictureBox();
        readonly Button practice,play,preview;
        readonly Timer delay=new Timer{Interval=320},finish=new Timer();
        readonly SongAudio sample=new SongAudio();
        readonly Dictionary<string,Image> thumbs=new Dictionary<string,Image>();
        readonly Queue<string> thumbOrder=new Queue<string>();
        readonly Action<Song,SongChart,bool> choose;
        List<Song> songs=new List<Song>();
        string root,preferred="EXH";
        internal string LibraryRoot {get{return root;}}
        int generation;
        System.Threading.CancellationTokenSource scanStop;
        readonly Timer retry=new Timer{Interval=6000};
        bool filtering,loading,active;
        Song Current {get{return list.SelectedItem as Song;}}
        SongChart Chart;
        string Category {get{return kind.SelectedIndex<=0?null:kind.Text;}}
        int Grade {get{return Math.Max(0,level.SelectedIndex);}}
        public SongBrowser(Action<Song,SongChart,bool> choose,Action back,Action import){
            this.choose=choose;
            Dock=DockStyle.Fill;BackColor=Palette.Bg;ForeColor=Palette.Text;
            Padding=new Padding(18,12,18,14);
            var layout=Table(1);layout.RowCount=4;
            Rows(layout,54,62,-1,26);Controls.Add(layout);
            var header=Table(4);header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int width in new[]{92,94,100})header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,width));
            header.Controls.Add(TextLabel("本地曲库",19,Palette.Text),0,0);
            header.Controls.Add(Button("曲库位置",PickRoot),1,0);
            header.Controls.Add(Button("导入文件…",import),2,0);
            header.Controls.Add(Button("返回工作台",back),3,0);layout.Controls.Add(header,0,0);
            var filters=Table(3);
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,102));filters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));
            Rows(filters,23,36);
            filters.Controls.Add(TextLabel("搜索曲名、艺人或曲目 ID",9,Palette.Muted),0,0);
            filters.Controls.Add(TextLabel("难度分类",9,Palette.Muted),1,0);filters.Controls.Add(TextLabel("等级",9,Palette.Muted),2,0);
            search.AccessibleName="搜索曲库";search.Dock=DockStyle.Fill;search.Font=new Font(Font.FontFamily,11);
            filters.Controls.Add(search,0,1);
            Combo(kind,"难度分类");kind.Items.Add("全部难度");kind.SelectedIndex=0;filters.Controls.Add(kind,1,1);
            Combo(level,"等级");level.Items.Add("全部等级");for(int i=1;i<=20;i++)level.Items.Add("Lv. "+i);
            level.SelectedIndex=0;filters.Controls.Add(level,2,1);layout.Controls.Add(filters,0,1);
            var body=Table(2);body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,54));body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,46));
            list.Dock=DockStyle.Fill;list.IntegralHeight=false;list.DrawMode=DrawMode.OwnerDrawFixed;
            list.BorderStyle=BorderStyle.None;list.ItemHeight=60;list.BackColor=Palette.Panel;list.ForeColor=Palette.Text;
            list.AccessibleName="曲目列表";list.Margin=new Padding(0,4,9,4);list.DrawItem+=DrawSong;
            body.Controls.Add(list,0,0);
            var card=Table(1);card.BackColor=Palette.Panel;card.Padding=new Padding(14,8,14,10);card.Margin=new Padding(0,4,0,4);
            Rows(card,-1,60,32,28,25,35,38,46,28);
            cover.Dock=DockStyle.Fill;cover.SizeMode=PictureBoxSizeMode.Zoom;cover.AccessibleName="当前难度曲绘";cover.Margin=new Padding(0,6,0,8);
            noCover.TextAlign=ContentAlignment.MiddleCenter;cover.Controls.Add(noCover);
            card.Controls.Add(cover,0,0);
            track=TextLabel("",16,Palette.Text);artist=TextLabel("",10,Palette.Muted);info=TextLabel("",9,Palette.Mint);
            card.Controls.Add(track,0,1);card.Controls.Add(artist,0,2);card.Controls.Add(info,0,3);
            card.Controls.Add(TextLabel("谱面难度",9,Palette.Muted),0,4);
            for(int col=0;col<3;col++)difficulty.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            card.Controls.Add(difficulty,0,5);
            preview=Button("试听",TogglePreview);card.Controls.Add(preview,0,6);
            var actions=Table(2);actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));
            play=Button("演示谱面",delegate{SelectChart(false);});practice=Button("游戏内练习",delegate{SelectChart(true);});
            practice.BackColor=Palette.Mint;practice.ForeColor=Palette.Bg;actions.Controls.Add(play,0,0);actions.Controls.Add(practice,1,0);card.Controls.Add(actions,0,7);
            status=TextLabel("",8,Palette.Muted);card.Controls.Add(status,0,8);
            body.Controls.Add(card,1,0);layout.Controls.Add(body,0,2);
            count=TextLabel("",9,Palette.Muted);layout.Controls.Add(count,0,3);
            search.TextChanged+=delegate{Filter();};kind.SelectedIndexChanged+=delegate{Filter();};level.SelectedIndexChanged+=delegate{Filter();};
            list.SelectedIndexChanged+=delegate{if(!filtering)ShowSong();};list.DoubleClick+=delegate{SelectChart(false);};
            delay.Tick+=delegate{delay.Stop();StartSample();};finish.Tick+=delegate{StopSample();};
            retry.Tick+=delegate{if(!active || loading)return;var found=Library.DefaultRoot();if(found!=null)Scan(found);};
        }
        static TableLayoutPanel Table(int columns){
            return new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=columns,Margin=Padding.Empty,RowCount=1};
        }
        static void Rows(TableLayoutPanel t,params int[] sizes){
            t.RowCount=sizes.Length;
            foreach(int v in sizes)t.RowStyles.Add(new RowStyle(v<0?SizeType.Percent:SizeType.Absolute,v<0?100:v));
        }
        static Label TextLabel(string value,int size,Color color){return new Label{Text=value,Dock=DockStyle.Fill,AutoEllipsis=true,
            Margin=Padding.Empty,TextAlign=ContentAlignment.MiddleLeft,Font=new Font("Microsoft YaHei UI",size),ForeColor=color};}
        static Button Button(string name,Action action){
            var b=new Button{Text=name,Dock=DockStyle.Fill,FlatStyle=FlatStyle.Flat,BackColor=Palette.Panel,ForeColor=Palette.Text,
                Margin=new Padding(3,5,3,5),Cursor=Cursors.Hand};b.FlatAppearance.BorderColor=Palette.Edge;b.Click+=delegate{action();};return b;
        }
        static void Combo(ComboBox box,string name){box.DropDownStyle=ComboBoxStyle.DropDownList;box.AccessibleName=name;box.Dock=DockStyle.Fill;}
        public void EnterLibrary(){
            active=true;Visible=true;BringToFront();search.Focus();
            if(songs.Count==0 && !loading)Scan(null);else if(!loading)ShowChart();
        }
        public void LeaveLibrary(){active=false;StopSample();Visible=false;}
        internal Song FindSong(int id){
            if(songs.Count>0)return songs.FirstOrDefault(s=>s.Id==id);
            string path=root??Library.DefaultRoot();
            return path==null?null:Library.Read(path).FirstOrDefault(s=>s.Id==id);
        }
        void PickRoot(){
            using(var d=new FolderBrowserDialog{Description="选择 SDVX 的 contents 目录",ShowNewFolderButton=false,SelectedPath=root??""}){
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                if(!Library.IsRoot(d.SelectedPath)){count.Text="此目录下未找到 data/music。";return;}
                try{Library.Remember(d.SelectedPath);}catch(IOException e){count.Text=e.Message;}
                Scan(d.SelectedPath);
            }
        }
        async void Scan(string dir){
            if(scanStop!=null)scanStop.Cancel();retry.Stop();
            var stop=new System.Threading.CancellationTokenSource();scanStop=stop;
            var token=stop.Token;var ticket=++generation;root=null;loading=true;StopSample();
            songs=new List<Song>();Filter();count.Text=dir==null?"正在本机查找 SDVX 并读取曲库…":"正在读取曲库…";
            try{
                int skipped=0;
                var result=await Task.Run(()=>{
                    dir=dir??Library.DiscoverRoot(token);
                    if(dir==null)throw new DirectoryNotFoundException("未找到 SDVX。启动游戏后会自动识别，也可以点击「曲库位置」。");
                    return Library.Read(dir,token,path=>skipped++);
                },token);
                if(IsDisposed || ticket!=generation)return;
                root=dir;songs=result;loading=false;
                string previous=Category;filtering=true;kind.Items.Clear();kind.Items.Add("全部难度");
                var available=songs.SelectMany(s=>s.Charts).Select(c=>c.Kind).Distinct().ToArray();
                foreach(var name in new[]{"NOV","ADV","EXH","MXM","INF","GRV","HVN","VVD","XCD","NBL","ULT"})
                    if(available.Contains(name))kind.Items.Add(name);
                kind.SelectedIndex=Math.Max(0,kind.Items.IndexOf(previous??"全部难度"));filtering=false;
                Filter();
                if(skipped>0)count.Text+="   ·   "+skipped+" 个目录或曲目表未能读取";
            }catch(Exception e){if(!IsDisposed && ticket==generation){loading=false;count.Text=e.Message;if(dir==null)retry.Start();}}
            finally{if(scanStop==stop)scanStop=null;stop.Dispose();}
        }
        void Filter(){
            if(filtering)return;
            var previous=Current;string category=Category;int grade=Grade;
            string[] tokens=Library.SearchText(search.Text).Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            var result=songs.Where(s=>tokens.All(t=>s.SearchKey.Contains(t)) && s.Charts.Any(c=>c.Matches(category,grade))).ToArray();
            filtering=true;list.BeginUpdate();
            try{list.Items.Clear();list.Items.AddRange(result);if(result.Length>0)list.SelectedIndex=Math.Max(0,Array.IndexOf(result,previous));}
            finally{list.EndUpdate();filtering=false;}
            count.Text=result.Length==0 && songs.Count>0?"没有匹配的曲目，试试其他关键词或难度。":result.Length+" / "+songs.Count+" 首";
            ShowSong();
        }
        void ShowSong(){
            difficulty.SuspendLayout();
            while(difficulty.Controls.Count>0)difficulty.Controls[0].Dispose();
            var charts=Current==null?new SongChart[0]:Current.Charts.Where(c=>c.Matches(Category,Grade)).ToArray();
            Chart=charts.FirstOrDefault(c=>c.Kind==preferred)??charts.FirstOrDefault();
            int rows=Math.Max(1,(charts.Length+2)/3);
            ((TableLayoutPanel)difficulty.Parent).RowStyles[5].Height=rows*35;
            difficulty.RowStyles.Clear();difficulty.RowCount=rows;
            for(int row=0;row<rows;row++)difficulty.RowStyles.Add(new RowStyle(SizeType.Absolute,35));
            for(int i=0;i<charts.Length;i++){
                var c=charts[i];var b=Button(c.ToString(),delegate{Chart=c;preferred=c.Kind;ShowChart();});
                b.Tag=c;b.Margin=new Padding(1,2,3,2);difficulty.Controls.Add(b,i%3,i/3);
            }
            difficulty.ResumeLayout();ShowChart();
        }
        void ShowChart(){
            StopSample();var s=Current;var c=Chart;
            foreach(Button b in difficulty.Controls){
                bool selected=b.Tag==c;
                b.BackColor=selected?Color.FromArgb(43,79,79):Palette.Panel;
                b.FlatAppearance.BorderColor=selected?Palette.Mint:Palette.Edge;
            }
            var old=cover.Image;cover.Image=null;if(old!=null)old.Dispose();
            track.Text=s==null?"":s.Title;artist.Text=s==null?"":s.Artist;
            info.Text=s==null?"":"#"+s.Id.ToString("D4")+(string.IsNullOrEmpty(s.Bpm)?"":"    BPM "+s.Bpm);
            play.Enabled=practice.Enabled=c!=null;preview.Enabled=c!=null && (c.Audio!=null || c.Preview!=null);
            status.Text=c==null?"":c.Audio==null?"此谱面缺少完整音轨":"";
            noCover.Visible=false;
            if(c==null)return;
            cover.Image=LoadImage(c.Jacket,0);
            noCover.Visible=cover.Image==null;list.Invalidate();
            if(active && preview.Enabled)delay.Start();
        }
        static Image LoadImage(string file,int size){
            if(file==null)return null;
            try{using(var image=Image.FromFile(file))return size==0?new Bitmap(image):new Bitmap(image,size,size);}
            catch(ArgumentException){return null;}catch(IOException){return null;}catch(OutOfMemoryException){return null;}
        }
        void DrawSong(object sender,DrawItemEventArgs e){
            if(e.Index<0 || e.Index>=list.Items.Count)return;
            var s=(Song)list.Items[e.Index];var area=e.Bounds;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            using(var fill=new SolidBrush(selected?Color.FromArgb(40,66,70):Palette.Panel))e.Graphics.FillRectangle(fill,area);
            if(selected)using(var accent=new SolidBrush(Palette.Mint))e.Graphics.FillRectangle(accent,area.X,area.Y,3,area.Height);
            var first=s==Current && Chart!=null?Chart:s.Charts.FirstOrDefault(c=>c.Kind==preferred && c.Matches(Category,Grade))??
                s.Charts.FirstOrDefault(c=>c.Matches(Category,Grade))??s.Charts[0];
            string path=first.Jacket;
            if(path!=null){
                Image img;if(!thumbs.TryGetValue(path,out img)){
                    img=LoadImage(path,46);thumbs[path]=img;thumbOrder.Enqueue(path);
                    if(thumbOrder.Count>96){var stale=thumbOrder.Dequeue();if(thumbs[stale]!=null)thumbs[stale].Dispose();thumbs.Remove(stale);}
                }
                if(img!=null)e.Graphics.DrawImageUnscaled(img,area.X+9,area.Y+7);
            }
            var flags=TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(e.Graphics,s.Title,Font,new Rectangle(area.X+63,area.Y+6,Math.Max(0,area.Width-68),24),Palette.Text,flags);
            TextRenderer.DrawText(e.Graphics,s.Artist,Font,new Rectangle(area.X+63,area.Y+29,Math.Max(0,area.Width-68),23),Palette.Muted,flags);
        }
        void StopSample(){delay.Stop();finish.Stop();sample.Dispose();preview.Text="试听";}
        void TogglePreview(){if(sample.IsOpen || delay.Enabled){StopSample();}else StartSample();}
        void StartSample(){
            if(!active || Chart==null)return;
            StopSample();
            try{
                var clip=Chart.Preview;sample.Open(clip??Chart.Audio);
                double start=clip!=null?0:Math.Min(25,sample.Length*.3);
                double duration=Math.Min(clip!=null?sample.Length:12,sample.Length-start);
                sample.Play(start,start+duration);
                finish.Interval=Math.Max(1,(int)(duration*1000)+150);finish.Start();preview.Text="停止试听";
            }catch(Exception e){StopSample();status.Text=e.Message;}
        }
        void SelectChart(bool controller){if(Current!=null && Chart!=null){StopSample();choose(Current,Chart,controller);}}
        protected override void Dispose(bool disposing){
            if(disposing){active=false;generation++;if(scanStop!=null)scanStop.Cancel();retry.Dispose();StopSample();delay.Dispose();finish.Dispose();
                if(cover.Image!=null)cover.Image.Dispose();foreach(var image in thumbs.Values)if(image!=null)image.Dispose();}
            base.Dispose(disposing);
        }
    }
}
