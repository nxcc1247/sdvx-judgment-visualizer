using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VoltexScope {
    // Song select page. The layout follows a 1920x1080 design scaled to the window; every control keeps its
    // original text so keyboard use, screen readers and the UI tests behave as before.
    internal sealed class SongBrowser : UserControl {
        const float DesignW=1920,DesignH=1080;
        readonly TextBox search=new TextBox();
        readonly GameCombo kind=new GameCombo(),level=new GameCombo();
        readonly List<LevelPlate> plates=new List<LevelPlate>();
        readonly SongList list;
        readonly AccessibleCaption titleCaption=new AccessibleCaption();
        readonly Label count=new Label(),status=new Label();
        readonly GameButton play=new GameButton("演示谱面",GameButtonLook.Primary),
            preview=new GameButton("试听"),rootButton=new GameButton("曲库位置"),importButton=new GameButton("导入文件…"),backButton=new GameButton("返回工作台"),softwareButton=new GameButton("软件设置");
        readonly Timer delay=new Timer{Interval=320},finish=new Timer();
        // The studio's volume: it takes effect at once on every track, and the setting is written once dragging or stepping has paused.
        readonly VolumeSlider volume=new VolumeSlider();
        readonly Timer volumeSave=new Timer{Interval=150};
        readonly Timer fadeIn=new Timer{Interval=45};
        int fadeStep;
        bool syncingVolume;
        readonly SongAudio sample=new SongAudio();
        readonly Dictionary<string,Image> thumbs=new Dictionary<string,Image>();
        readonly Queue<string> thumbOrder=new Queue<string>();
        readonly HashSet<string> thumbLoads=new HashSet<string>();
        readonly PageLayer layer=new PageLayer();
        readonly Action<Song,SongChart,bool> choose;
        Image cover;
        List<Song> songs=new List<Song>();
        Dictionary<int,Song> songIndex=new Dictionary<int,Song>();
        string root,preferred="EXH";
        internal string LibraryRoot {get{return root;}}
        internal bool Loading {get{return loading;}}
        int? requestedSong;
        internal event Action<string> LibraryLoaded;
        internal event Action LibraryUnavailable;
        int generation;
        System.Threading.CancellationTokenSource scanStop;
        readonly Timer retry=new Timer{Interval=6000};
        bool filtering,loading,active;
        float k=1,ox,oy;
        Song Current {get{return list.SelectedSong;}}
        SongChart Chart;
        string Category {get{return kind.SelectedIndex<=0?null:kind.Text;}}
        int Grade {get{return Math.Max(0,level.SelectedIndex);}}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,string l);
        public SongBrowser(Action<Song,SongChart,bool> choose,Action back,Action import,Action software){
            this.choose=choose;list=new SongList(DrawSong);
            Dock=DockStyle.Fill;BackColor=Color.FromArgb(6,9,13);ForeColor=Color.White;AccessibleName="本地曲库";
            SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
            search.AccessibleName="搜索曲库";search.BorderStyle=BorderStyle.None;search.BackColor=UiSkin.Field;search.ForeColor=Color.White;
            search.HandleCreated+=delegate{SendMessage(search.Handle,0x1501,(IntPtr)1,"搜索曲名、艺术家或曲目编号");}; // EM_SETCUEBANNER placeholder
            Combo(kind,"难度分类");kind.Items.Add("全部难度");kind.SelectedIndex=0;
            Combo(level,"等级");level.Items.Add("全部等级");for(int i=1;i<=20;i++)level.Items.Add("Lv. "+i);level.SelectedIndex=0;
            list.ForeColor=Color.White;
            foreach(var l in new[]{count,status}){l.BackColor=Color.Transparent;l.ForeColor=UiSkin.Muted;l.AutoEllipsis=true;}
            count.TextAlign=ContentAlignment.MiddleRight;status.TextAlign=ContentAlignment.MiddleLeft;
            softwareButton.Click+=delegate{software();};
            rootButton.Click+=delegate{PickRoot();};importButton.Click+=delegate{import();};backButton.Click+=delegate{back();};
            preview.Click+=delegate{TogglePreview();};play.Click+=delegate{SelectChart();};
            Controls.AddRange(new Control[]{search,kind,level,list,count,status,play,preview,volume,rootButton,importButton,backButton,softwareButton,titleCaption});
            volume.Value=SongAudio.MasterVolume;
            SongAudio.MasterVolumeChanged+=SyncVolume;
            volume.ValueChanged+=delegate{
                if(syncingVolume)return;
                try{SongAudio.MasterVolume=volume.Value;}catch(IOException e){status.Text=e.Message;}
                volumeSave.Stop();volumeSave.Start();
            };
            volume.MouseUp+=delegate{if(volumeSave.Enabled)SaveVolume();};
            volumeSave.Tick+=delegate{SaveVolume();};
            fadeIn.Tick+=delegate{
                if(!sample.IsOpen){fadeIn.Stop();return;}
                fadeStep++;
                const int steps=7;
                double t=Math.Min(1.0,(double)fadeStep/steps);
                try{sample.SetGain(0.75*t);}catch(IOException){}
                if(fadeStep>=steps)fadeIn.Stop();
            };
            search.TextChanged+=delegate{Filter(true);};kind.SelectedIndexChanged+=delegate{Filter();};level.SelectedIndexChanged+=delegate{Filter();};
            list.SelectedIndexChanged+=delegate{if(!filtering)ShowSong();};list.Activated+=delegate{SelectChart();};
            delay.Tick+=delegate{delay.Stop();StartSample();};finish.Tick+=delegate{StopSample();};
            retry.Tick+=delegate{if(!active || loading)return;var found=Library.DefaultRoot();if(found!=null)Scan(found);};
        }
        static void Combo(ComboBox box,string name){box.AccessibleName=name;}

        // Two design canvases: 1920x1080 when the window is at least as wide as tall, 1080x1920 for portrait screens.
        bool portrait;
        float DesignWidth {get{return portrait?1080:1920;}}
        float DesignHeight {get{return portrait?1920:1080;}}
        float HeaderHeight {get{return portrait?176:96;}}
        internal int HeaderBottom {get{return (int)(oy+HeaderHeight*k);}}
        RectangleF D(float x,float y,float w,float h){return new RectangleF(ox+x*k,oy+y*k,w*k,h*k);}
        void Place(Control c,float x,float y,float w,float h){var r=D(x,y,w,h);c.SetBounds((int)r.X,(int)r.Y,(int)r.Width,(int)r.Height);}
        readonly Dictionary<Control,Font> ownFonts=new Dictionary<Control,Font>();
        // Only fonts created here are disposed; a control without its own font reports the shared parent font.
        // Control.Font keeps its current object when the new font is equal by value, so an unchanged size is skipped.
        void SetFontSize(Control c,float px){
            px=(float)Math.Round(Math.Max(8,px),1);
            Font old;ownFonts.TryGetValue(c,out old);
            if(old!=null && Math.Abs(old.Size-px)<.05f)return;
            var font=new Font(UiSkin.Cjk,px,GraphicsUnit.Pixel);
            c.Font=font;ownFonts[c]=font;
            if(old!=null && !ReferenceEquals(c.Font,old))old.Dispose();
        }
        protected override void WndProc(ref Message m){
            // the header strip works as the window caption of the form
            if(m.Msg==Chrome.WM_NCHITTEST && PointToClient(Chrome.Screen(m)).Y<HeaderBottom){m.Result=(IntPtr)Chrome.HitTransparent;return;}
            base.WndProc(ref m);
        }
        protected override void OnLayout(LayoutEventArgs e){
            base.OnLayout(e);
            if(ClientSize.Width<10 || ClientSize.Height<10)return;
            portrait=ClientSize.Height>ClientSize.Width;
            k=Math.Min(ClientSize.Width/DesignWidth,ClientSize.Height/DesignHeight);
            ox=(ClientSize.Width-DesignWidth*k)/2;oy=(ClientSize.Height-DesignHeight*k)/2;
            if(portrait){
                Place(rootButton,60,110,190,46);Place(importButton,264,110,190,46);Place(backButton,468,110,190,46);Place(softwareButton,672,110,190,46);
                Place(preview,450,476,236,52);Place(volume,450,540,236,48);Place(play,305,760,470,92);
                Place(search,94,922,500,30);
                Place(kind,640,914,190,40);Place(level,840,914,190,40);
                Place(count,620,966,400,28);Place(status,60,868,960,28);
                Place(list,40,1000,1000,850);Place(titleCaption,450,222,570,56);
            }else{
                Place(softwareButton,946,26,180,46);Place(rootButton,1140,26,180,46);Place(importButton,1334,26,180,46);Place(backButton,1528,26,180,46);
                Place(preview,572,316,236,52);Place(volume,572,382,236,48);Place(play,243,926,360,92);
                Place(search,914,136,500,30);
                Place(kind,1462,132,190,40);Place(level,1666,132,190,40);
                Place(count,1460,192,400,28);Place(status,60,890,740,28);
                Place(list,866,230,1004,790);Place(titleCaption,72,618,740,56);
            }
            SetFontSize(search,22*k);
            foreach(var box in new[]{kind,level}){SetFontSize(box,20*k);box.ItemHeight=Math.Max(16,(int)(30*k));}
            SetFontSize(count,18*k);SetFontSize(status,18*k);volume.SetScale(k);
            list.RowHeight=Math.Max(40,(int)(110*k));
            LayoutPlates();layer.Dirty();Invalidate();
        }
        void LayoutPlates(){
            int n=Math.Max(1,plates.Count);
            float left=portrait?450:60,top=portrait?606:744,room=portrait?570:740,max=portrait?130:156;
            float size=Math.Min(max,(room-(n-1)*20)/n);
            for(int i=0;i<plates.Count;i++)Place(plates[i],left+i*(size+20),top+(max-size)/2,size,size);
        }
        // The whole page (backdrop, header, jacket and song details) lives in a cached layer; the controls on top copy
        // their part of it, so a hover or a scrolled list never repaints the page itself.
        protected override void OnPaintBackground(PaintEventArgs e){layer.Paint(e,ClientSize,PaintPage);}
        protected override void OnPaint(PaintEventArgs e){} // drawn into the layer
        void PaintPage(Graphics g){
            Backdrop.Paint(g,ClientRectangle,k,HeaderBottom,portrait?new PointF(ox+240*k,oy+390*k):new PointF(ox+300*k,oy+356*k));
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            UiSkin.Text(g,"MUSIC SELECT",UiSkin.Latin,40*k,UiSkin.Lime,ox+60*k,oy+48*k,0,true);
            UiSkin.Text(g,"本地曲库",UiSkin.Cjk,24*k,UiSkin.Muted,ox+380*k,oy+50*k);
            var s=Current;
            // jacket, numbers, title block: landscape stacks them in the left column, portrait puts the text beside the jacket
            RectangleF frame=portrait?D(46,196,388,388):D(66,122,468,468),art=portrait?D(60,210,360,360):D(84,140,432,432);
            UiSkin.Draw(g,"ver07/ms_sel:box_jk",frame);
            UiSkin.Jacket(g,cover,art);
            if(s!=null){
                float infoX=portrait?450:580,bpmY=portrait?352:170,titleX=portrait?450:72,titleY=portrait?250:646,width=portrait?570:740;
                if(!string.IsNullOrEmpty(s.Bpm)){
                    UiSkin.Text(g,"BPM",UiSkin.Latin,22*k,UiSkin.Muted,ox+infoX*k,oy+bpmY*k);
                    UiSkin.Text(g,s.Bpm,UiSkin.Digits,44*k,Color.White,ox+infoX*k,oy+(bpmY+44)*k,0,true,FontStyle.Regular,228*k);
                }
                UiSkin.Text(g,"#"+s.Id.ToString("D4"),UiSkin.Digits,20*k,UiSkin.Muted,ox+(infoX+(portrait?240:0))*k,oy+(bpmY+(portrait?44:106))*k);
                UiSkin.Text(g,s.Title,UiSkin.Title,(portrait?38:42)*k,Color.White,ox+titleX*k,oy+titleY*k,0,true,FontStyle.Regular,width*k);
                UiSkin.Text(g,s.Artist,UiSkin.Subtitle,26*k,UiSkin.Muted,ox+(titleX+2)*k,oy+(titleY+50)*k,0,false,FontStyle.Regular,width*k);
            }
            UiSkin.Slant(g,portrait?D(60,910,560,54):D(880,124,560,54),18*k,UiSkin.Field,UiSkin.Cyan,Math.Max(1,1.5f*k));
            float foot=DesignHeight-40;
            using(var line=new SolidBrush(Color.FromArgb(120,UiSkin.Lime)))g.FillRectangle(line,0,oy+foot*k,ClientSize.Width,1);
            UiSkin.Text(g,"双击曲目可演示谱面。",UiSkin.Cjk,18*k,UiSkin.Muted,
                ox+60*k,oy+(foot+20)*k,0,false,FontStyle.Regular,(DesignWidth-120)*k);
        }
        public void EnterLibrary(){
            active=true;Visible=true;BringToFront();search.Focus();
            if(songs.Count==0 && (!loading || requestedSong.HasValue))Scan(root);else if(!loading)ShowChart();
        }
        public void LeaveLibrary(){active=false;StopSample();Visible=false;}
        internal Song IndexedSong(int id){Song song;return songIndex.TryGetValue(id,out song)?song:null;}
        // A song's level and jacket from the loaded library by its title and chart kind; empty while the library is not
        // loaded or when it has no such song. Takes name their song only by title (with invalid path characters stripped).
        internal TakeChart TakeChartOf(string title,string kind){
            if(string.IsNullOrEmpty(title))return default(TakeChart);
            IEnumerable<Song> catalog=songs.Count>0?(IEnumerable<Song>)songs:songIndex.Values;
            Func<Func<Song,bool>,Song> pick=match=>catalog.FirstOrDefault(s=>match(s) && s.Charts.Any(c=>c.Kind==kind))??catalog.FirstOrDefault(match);
            var song=pick(s=>s.Title==title)??pick(s=>LocalTakes.Sanitize(s.Title)==title);
            if(song==null)return default(TakeChart);
            var exact=song.Charts.FirstOrDefault(c=>c.Kind==kind);
            var art=(exact!=null && exact.Jacket!=null?exact:null)??song.Charts.FirstOrDefault(c=>c.Jacket!=null);
            return new TakeChart{Level=exact==null?0:exact.Level,Jacket=art==null?null:art.Jacket};
        }
        internal void EnsureCatalog(){
            if(songs.Count==0 && (!loading || requestedSong.HasValue))Scan(root);
        }
        internal bool NeedsSong(int id){return songs.Count==0 && !songIndex.ContainsKey(id);}
        internal void EnsureSong(int id){
            if(!loading || requestedSong.HasValue && requestedSong.Value!=id)Scan(root,id);
        }
        void PickRoot(){
            using(var d=new FolderBrowserDialog{Description="选择 SDVX 的 contents 目录",ShowNewFolderButton=false,SelectedPath=root??""}){
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                if(!Library.IsRoot(d.SelectedPath)){count.Text="此目录下未找到 data/music。";return;}
                try{Library.Remember(d.SelectedPath);}catch(IOException e){count.Text=e.Message;}
                Scan(d.SelectedPath);
            }
        }
        async void Scan(string dir,int? songId=null){
            if(scanStop!=null)scanStop.Cancel();retry.Stop();
            var stop=new System.Threading.CancellationTokenSource();scanStop=stop;
            var token=stop.Token;var ticket=++generation;root=null;loading=true;requestedSong=songId;StopSample();
            songs=new List<Song>();songIndex.Clear();Filter();count.Text=dir==null?"正在本机查找 SDVX 并读取曲库…":"正在读取曲库…";
            try{
                int skipped=0;
                var result=await Task.Run(()=>{
                    dir=dir??Library.DiscoverRoot(token);
                    if(dir==null)throw new DirectoryNotFoundException("未找到 SDVX。游戏启动后将自动识别，也可点击「曲库位置」指定。");
                    return Library.Read(dir,token,path=>skipped++,songId);
                },token);
                if(IsDisposed || ticket!=generation)return;
                root=dir;songIndex=result.ToDictionary(s=>s.Id);loading=false;
                if(!songId.HasValue)songs=result;
                if(LibraryLoaded!=null)LibraryLoaded(dir);
                if(songId.HasValue)return;
                string previous=Category;filtering=true;kind.Items.Clear();kind.Items.Add("全部难度");
                var available=songs.SelectMany(s=>s.Charts).Select(c=>c.Kind).Distinct().ToArray();
                foreach(var name in new[]{"NOV","ADV","EXH","MXM","INF","GRV","HVN","VVD","XCD","NBL","ULT"})
                    if(available.Contains(name))kind.Items.Add(name);
                kind.SelectedIndex=Math.Max(0,kind.Items.IndexOf(previous??"全部难度"));filtering=false;
                Filter();
                if(skipped>0)count.Text+="，另有 "+skipped+" 个目录或曲目表未能读取";
            }catch(Exception e){if(!IsDisposed && ticket==generation){loading=false;count.Text=e.Message;if(LibraryUnavailable!=null)LibraryUnavailable();if(dir==null)retry.Start();}}
            finally{if(scanStop==stop)scanStop=null;stop.Dispose();}
        }
        void Filter(bool newQuery=false){
            if(filtering)return;
            var previous=Current;string category=Category;int grade=Grade;
            var result=Library.FindSongs(songs,search.Text,category,grade);
            filtering=true;
            try{list.SetSongs(result,newQuery?null:previous);}
            finally{filtering=false;}
            count.Text=result.Length==0 && songs.Count>0?"没有匹配的曲目，试试其他关键词或难度。":result.Length+" / "+songs.Count+" 首";
            ShowSong();
        }
        void ShowSong(){
            SuspendLayout();
            foreach(var p in plates){Controls.Remove(p);p.Dispose();}
            plates.Clear();
            var charts=Current==null?new SongChart[0]:Current.Charts.ToArray();
            var matches=charts.Where(c=>c.Matches(Category,Grade));
            Chart=matches.FirstOrDefault(c=>c.Kind==preferred)??matches.FirstOrDefault();
            foreach(var c in charts){
                var chart=c;
                var plate=new LevelPlate{Text=c.ToString(),Kind=c.Kind,Tag=c,
                    Level=c.Level>0?c.Level.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture):""};
                plate.Click+=delegate{Chart=chart;preferred=chart.Kind;ShowChart();};
                plates.Add(plate);Controls.Add(plate);
            }
            titleCaption.Text=Current==null?"":Current.Title;
            LayoutPlates();ResumeLayout();ShowChart();
        }
        void ShowChart(){
            StopSample();var c=Chart;
            foreach(var p in plates){p.Selected=p.Tag==c;p.Invalidate();}
            play.AccessibleDescription=c==null?"":Current.Title+"，"+c;
            if(cover!=null){cover.Dispose();cover=null;}
            play.Enabled=c!=null;preview.Enabled=c!=null && (c.Audio!=null || c.Preview!=null);
            status.Text=c==null?"":c.Audio==null?"此谱面缺少完整音轨。":"";
            if(c!=null)cover=LoadImage(c.Jacket,0);
            list.ClearRows();layer.Dirty();Invalidate();
            if(active && preview.Enabled)delay.Start();
        }
        static Image LoadImage(string file,int size){
            if(file==null)return null;
            try{using(var image=Image.FromFile(file))return size==0?new Bitmap(image):new Bitmap(image,size,size);}
            catch(ArgumentException){return null;}catch(IOException){return null;}catch(OutOfMemoryException){return null;}
        }
        // List jackets load on a worker thread, so scrolling never waits for the disk; the row shows a placeholder and
        // is repainted when its picture arrives. LoadImage reports unreadable files as null, so the task does not fault.
        Image Thumb(Song song,string jacket,int size){
            string key=jacket+"|"+size;Image image;
            if(thumbs.TryGetValue(key,out image))return image;
            if(thumbLoads.Add(key))
                Task.Run(()=>LoadImage(SmallJacket(jacket),size)).ContinueWith(t=>{
                    thumbLoads.Remove(key);
                    if(IsDisposed){if(t.Result!=null)t.Result.Dispose();return;}
                    thumbs[key]=t.Result;thumbOrder.Enqueue(key);
                    if(thumbOrder.Count>160){var stale=thumbOrder.Dequeue();if(thumbs[stale]!=null)thumbs[stale].Dispose();thumbs.Remove(stale);}
                    list.RefreshSong(song);
                },TaskScheduler.FromCurrentSynchronizationContext());
            return null;
        }
        // The game ships each jacket in a 108 px version (jk_xxxx_n_s.png) that decodes much faster than the 300 px one.
        static string SmallJacket(string file){
            string stem=file.Substring(0,file.Length-4);
            if(stem.EndsWith("_b",StringComparison.OrdinalIgnoreCase) || stem.EndsWith("_s",StringComparison.OrdinalIgnoreCase))stem=stem.Substring(0,stem.Length-2);
            string small=stem+"_s.png";
            return File.Exists(small)?small:file;
        }
        // One row of the song list; the hovered row lifts its fill and edge inside the same slanted outline.
        void DrawSong(Graphics g,Song s,Rectangle area,bool selected,bool hover){
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            float u=area.Height/110f;
            var row=new RectangleF(area.X+14*u,area.Y+6*u,area.Width-28*u,area.Height-12*u);
            UiSkin.Slant(g,row,24*u,selected?Color.FromArgb(215,16,48,60):hover?Color.FromArgb(195,20,44,56):Color.FromArgb(150,8,20,28),
                selected?UiSkin.Cyan:hover?Color.FromArgb(200,UiSkin.Cyan):UiSkin.RowEdge,selected?2.5f*u:hover?1.6f*u:1.2f*u,selected);
            var first=s==Current && Chart!=null?Chart:s.Charts.FirstOrDefault(c=>c.Kind==preferred && c.Matches(Category,Grade))??
                s.Charts.FirstOrDefault(c=>c.Matches(Category,Grade))??s.Charts[0];
            var img=first.Jacket==null?null:Thumb(s,first.Jacket,(int)(80*u));
            UiSkin.Jacket(g,img,new RectangleF(row.X+34*u,row.Y+9*u,80*u,80*u));
            UiSkin.KindPlate(g,first.Kind,first.Level,new RectangleF(row.X+130*u,row.Y+12*u,150*u,38*u));
            float textLeft=row.X+300*u,textWidth=row.Right-textLeft-40*u;
            UiSkin.Text(g,s.Title,UiSkin.Title,28*u,Color.White,textLeft,row.Y+34*u,0,false,FontStyle.Regular,textWidth);
            UiSkin.Text(g,s.Artist,UiSkin.Subtitle,19*u,UiSkin.Muted,textLeft+2*u,row.Y+72*u,0,false,FontStyle.Regular,textWidth);
        }
        void SyncVolume(object sender,EventArgs e){
            if(IsDisposed || volume.Value==SongAudio.MasterVolume)return;
            syncingVolume=true;
            try{volume.Value=SongAudio.MasterVolume;}finally{syncingVolume=false;}
        }
        void StopSample(){delay.Stop();finish.Stop();fadeIn.Stop();sample.Dispose();preview.Text="试听";preview.On=false;preview.Invalidate();}
        void TogglePreview(){if(sample.IsOpen || delay.Enabled){StopSample();}else StartSample();}
        void StartSample(){
            if(!active || Chart==null)return;
            StopSample();
            try{
                var clip=Chart.Preview;sample.Open(clip??Chart.Audio);
                fadeStep=0;sample.SetGain(0.05);
                double start=clip!=null?0:Math.Min(25,sample.Length*.3);
                double duration=Math.Min(clip!=null?sample.Length:12,sample.Length-start);
                sample.Play(start,start+duration);
                fadeIn.Start();
                finish.Interval=Math.Max(1,(int)(duration*1000)+150);finish.Start();preview.Text="停止试听";preview.On=true;preview.Invalidate();
            }catch(Exception e){StopSample();status.Text=e.Message;}
        }
        void SaveVolume(){
            volumeSave.Stop();
            try{SongAudio.SaveMasterVolume();}
            catch(IOException e){status.Text="音量未能保存："+e.Message;}
            catch(UnauthorizedAccessException e){status.Text="音量未能保存："+e.Message;}
        }
        void SelectChart(){if(Current!=null && Chart!=null){StopSample();choose(Current,Chart,false);}}
        protected override void Dispose(bool disposing){
            if(disposing){active=false;generation++;SongAudio.MasterVolumeChanged-=SyncVolume;if(scanStop!=null)scanStop.Cancel();retry.Dispose();StopSample();delay.Dispose();finish.Dispose();fadeIn.Dispose();
                if(volumeSave.Enabled)SaveVolume();volumeSave.Dispose();
                if(cover!=null)cover.Dispose();foreach(var image in thumbs.Values)if(image!=null)image.Dispose();layer.Dispose();
                foreach(var font in ownFonts.Values)font.Dispose();ownFonts.Clear();}
            base.Dispose(disposing);
        }
    }
}
