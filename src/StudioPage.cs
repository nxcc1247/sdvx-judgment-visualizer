using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace VoltexScope {
    // Replay page assembly and layout. Landscape windows use a 1920x1080 design (review column, play screen, settings
    // column); portrait windows use 1080x1920 (play screen with the review and settings columns as drawers over it).
    // The design always fills the window: the shorter axis sets the scale and the longer one gains room.
    internal partial class Studio {
        readonly ColumnPanel leftPanel=new ColumnPanel("本局复盘"),settingsPanel=new ColumnPanel("游玩与联动设置");
        readonly SummaryPanel summary=new SummaryPanel();
        readonly SummaryStrip strip=new SummaryStrip();
        ProblemList problems;
        readonly SectionTitle checkTitle=new SectionTitle("CHECK","问题操作"),playTitle=new SectionTitle("SETTINGS","本地回放设置"),
            linkTitle=new SectionTitle("GAME LINK","游戏联动"),localTitle=new SectionTitle("LOCAL","本机回放");
        readonly FieldLabel judgeLabel=new FieldLabel("判定显示"),sideLabel=new FieldLabel("副轨位置"),replayLabel=new FieldLabel("回放视角"),
            gradeTextLabel=new FieldLabel("主轨判定文字"),timingLabel=new FieldLabel("早晚提示"),msLabel=new FieldLabel("毫秒偏差"),
            placeLabel=new FieldLabel("偏移位置"),scoreLabel=new FieldLabel("右上角计分"),
            constantSpeedLabel=new FieldLabel("变速处理"),chainLabel=new FieldLabel("连击显示"),
            previewLabel=new FieldLabel("演示视角"),linkNote=new FieldLabel("两项均在进入工作台时生效。");
        readonly InfoRows linkStatus=new InfoRows("当前状态","自动录制","游戏中呼出");
        readonly TimeReadout clockText=new TimeReadout();
        readonly FieldLabel statusLine=new FieldLabel(""){TextSize=16};
        readonly GameButton problemsToggle=new GameButton("问题操作");
        Button libraryButton,takesButton;
        bool gameLinkSettings;
        readonly GameButton fullButton=new GameButton("全屏"),exitFullButton=new GameButton("退出全屏 (Esc)");
        bool trackFullscreen;
        Point dragAnchor;PointF? landscapeSide,portraitSide;
        PointF? FloatedSide {
            get{return root.Width>=root.Height?landscapeSide:portraitSide;}
            set{if(root.Width>=root.Height)landscapeSide=value;else portraitSide=value;}
        }
        string fullscreenMonitor;
        Rectangle previousWorkArea;
        Screen FullscreenScreen(){
            return Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==fullscreenMonitor)??Screen.FromControl(this);
        }
        FormWindowState beforeFullscreenState;
        FormBorderStyle beforeFullscreenBorder;
        Rectangle beforeFullscreenBounds;
        internal void SetTrackFullscreen(bool on){
            if(trackFullscreen==on || on && (showingGame || !root.Visible || chart==Chart.Empty))return;
            var screen=on?Screen.FromControl(this):FullscreenScreen();
            if(on){
                fullscreenMonitor=screen.DeviceName;previousWorkArea=screen.WorkingArea;
                beforeFullscreenState=WindowState;beforeFullscreenBorder=FormBorderStyle;
                beforeFullscreenBounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
            }
            if(seek.Capture)seek.Capture=false;
            trackFullscreen=on;gameInputs.Capture=false;
            if(!nativePlayback){
                WindowState=FormWindowState.Normal;
                FormBorderStyle=on?FormBorderStyle.None:beforeFullscreenBorder;
                if(on || (gameDesk && beforeFullscreenBorder==FormBorderStyle.None))Bounds=screen.Bounds;
                else if(screen.WorkingArea==previousWorkArea)Bounds=beforeFullscreenBounds;
                else{
                    var area=screen.WorkingArea;
                    int w=Math.Min(beforeFullscreenBounds.Width,area.Width),h=Math.Min(beforeFullscreenBounds.Height,area.Height);
                    Bounds=new Rectangle(Math.Max(area.Left,Math.Min(area.Right-w,beforeFullscreenBounds.X)),
                        Math.Max(area.Top,Math.Min(area.Bottom-h,beforeFullscreenBounds.Y)),w,h);
                }
                if(!on)WindowState=beforeFullscreenState;
            }
            foreach(var panel in new Control[]{leftPanel,settingsPanel})Motion.Stop(panel,false);
            if(on){openDrawers.Clear();trackHost.BringToFront();ActiveControl=null;}
            foreach(Control c in new Control[]{libraryButton,takesButton,settings,softwareButton,fullButton,play,clockText,statusLine})
                c.Visible=!on;
            exitFullButton.Visible=on;
            if(on)exitFullButton.BringToFront();
            pictureButton.Visible=!on && gameDesk;
            PlaceWindowButtons();LayoutReplay();UpdateView();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==Keys.F11 && root.Visible && !showingGame && chart!=Chart.Empty){
                SetTrackFullscreen(!trackFullscreen);return true;
            }
            if(trackFullscreen && key==Keys.Escape){SetTrackFullscreen(false);return true;}
            if(trackFullscreen && key==Keys.Space){TogglePlay();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        int drawer; // 0 closed, 1 settings, 2 review
        bool layoutGame;
        InputSide gameSide=InputSide.Hidden;
        Rectangle MainTrackBounds(){
            return layoutGame?PlaybackLayout.Fit(trackHost.ClientSize,GameScene.ScreenSize):
                Highway.WorkbenchBounds(trackHost.ClientSize,trackFullscreen);
        }
        void LayoutTrackViews(){
            var main=MainTrackBounds();
            if(layoutGame && gameView!=null)gameView.Bounds=main;
            else highway.Bounds=main;
            if(gameSide==InputSide.Hidden)return;
            var box=PlaybackLayout.FloatingInput(main,gameSide,FloatedSide);
            gameInputs.InputJudge=PlaybackLayout.InputJudge(box.Height);
            gameInputs.Bounds=box;gameInputs.BringToFront();
        }

        ReviewDigest digest=ReviewDigest.Empty;Chart digestChart;bool digestStrict;


        void SyncStudioVolume(object sender,EventArgs e){
            if(IsDisposed || studioVolume.Value==SongAudio.MasterVolume)return;
            syncingStudioVolume=true;
            try{studioVolume.Value=SongAudio.MasterVolume;}finally{syncingStudioVolume=false;}
        }
        void SaveStudioVolume(){
            studioVolumeSave.Stop();
            try{SongAudio.SaveMasterVolume();}
            catch(IOException e){message="音量未能保存："+e.Message;}
            catch(UnauthorizedAccessException e){message="音量未能保存："+e.Message;}
        }

        void BuildReplayPage(){
            problems=new ProblemList(PauseAt);
            StyleButton(fullButton,"全屏",delegate{SetTrackFullscreen(true);});
            fullButton.AccessibleDescription="F11 进入或退出全屏，Esc 退出";
            StyleButton(exitFullButton,"退出全屏 (Esc)",delegate{SetTrackFullscreen(false);});
            exitFullButton.Visible=false;
            studioVolume.Value=SongAudio.MasterVolume;
            SongAudio.MasterVolumeChanged+=SyncStudioVolume;
            studioVolume.ValueChanged+=delegate{
                if(syncingStudioVolume)return;
                try{SongAudio.MasterVolume=studioVolume.Value;}catch(IOException e){message=e.Message;}
                studioVolumeSave.Stop();studioVolumeSave.Start();
            };
            studioVolume.MouseUp+=delegate{if(studioVolumeSave.Enabled)SaveStudioVolume();};
            studioVolumeSave.Tick+=delegate{SaveStudioVolume();};
            Disposed+=delegate{
                SongAudio.MasterVolumeChanged-=SyncStudioVolume;
                if(studioVolumeSave.Enabled)SaveStudioVolume();
                studioVolumeSave.Dispose();
            };
            gameInputs.MouseDown+=delegate(object sender,MouseEventArgs e){
                if(e.Button==MouseButtons.Left){dragAnchor=e.Location;gameInputs.Capture=true;}
            };
            gameInputs.MouseMove+=delegate(object sender,MouseEventArgs e){
                if(!gameInputs.Capture)return;
                var pt=trackHost.PointToClient(gameInputs.PointToScreen(e.Location));
                var main=MainTrackBounds();
                int mx=Math.Max(0,main.Width-gameInputs.Width),my=Math.Max(0,main.Height-gameInputs.Height);
                int x=Math.Max(0,Math.Min(mx,pt.X-main.Left-dragAnchor.X)),y=Math.Max(0,Math.Min(my,pt.Y-main.Top-dragAnchor.Y));
                FloatedSide=new PointF((float)x/Math.Max(1,mx),(float)y/Math.Max(1,my));
                gameInputs.Location=new Point(main.Left+x,main.Top+y);
            };
            gameInputs.MouseUp+=delegate{gameInputs.Capture=false;};
            root.Dock=DockStyle.Fill;Controls.Add(root);
            root.Controls.AddRange(new Control[]{libraryButton,takesButton,pictureButton,settings,softwareButton,fullButton,exitFullButton,trackHost,strip,problemsToggle,play,clockText,seek,statusLine,leftPanel,settingsPanel});
            leftPanel.Controls.AddRange(new Control[]{summary,checkTitle,eventsButton,problems});
            settingsPanel.Controls.AddRange(new Control[]{playTitle,speed,speedMode,constantSpeedLabel,constantSpeed,chainLabel,chainDisplay,studioVolume,
                judgeLabel,judgment,sideLabel,inputSide,replayLabel,replayView,previewLabel,previewView,
                gradeTextLabel,replayLabels,timingLabel,timingWord,msLabel,timingMs,placeLabel,timingPlace,scoreLabel,scorePanel,
                linkTitle,lockInput,muteGame,linkNote,linkStatus,localTitle,save});
            settingsPanel.AutoScroll=true;Chrome.Dark(settingsPanel,"DarkMode_Explorer");
            save.Look=GameButtonLook.Primary;overlay.Look=GameButtonLook.Secondary;
            problemsToggle.Click+=delegate{ShowReview(drawer!=2);};
            root.Resize+=delegate{LayoutReplay();};
            // the header doubles as the window caption
            captionAreas.Add(new CaptionPassThrough(root,p=>p.Y<root.HeaderBottom));
        }

        void ShowSettings(bool open,bool gameLink=false){
            gameLinkSettings=open && gameLink;
            drawer=open?1:drawer==1?0:drawer;LayoutReplay();
        }
        void ShowReview(bool open){
            drawer=open?2:drawer==2?0:drawer;LayoutReplay();
        }

        void LayoutReplay(){
            var size=root.ClientSize;if(size.Width<50 || size.Height<50)return;
            if(trackFullscreen){
                foreach(var c in new Control[]{leftPanel,settingsPanel,strip,problemsToggle})c.Visible=false;
                float barScale=Math.Max(.65f,Math.Min(1.15f,Math.Min(size.Width,size.Height)/1000f));
                int barHeight=(int)Math.Ceiling(56*barScale),pad=(int)Math.Ceiling(6*barScale);
                int inset=(int)Math.Min(42*barScale,size.Width*.035f);
                int stageHeight=Math.Max(1,size.Height-barHeight-2*pad);
                trackHost.SetBounds(0,0,size.Width,stageHeight);
                seek.SetScale(barScale);seek.SetBounds(inset,stageHeight+pad,size.Width-2*inset,barHeight);
                int ew=(int)Math.Round(156*barScale),eh=(int)Math.Round(40*barScale),em=(int)Math.Round(16*barScale);
                exitFullButton.Visible=true;exitFullButton.SetBounds(Math.Max(em,size.Width-ew-em),em,ew,eh);
                seek.BringToFront();exitFullButton.BringToFront();LayoutTrackViews();return;
            }
            exitFullButton.Visible=false;
            bool portrait=size.Height>size.Width;
            float k=portrait?Math.Min(size.Width/1080f,size.Height/1920f):Math.Min(size.Width/1920f,size.Height/1080f);
            float W=size.Width/k,H=size.Height/k;
            Func<float,float,float,float,Rectangle> R=(x,y,w,h)=>Rectangle.FromLTRB((int)Math.Round(x*k),(int)Math.Round(y*k),(int)Math.Round((x+w)*k),(int)Math.Round((y+h)*k));
            root.SuspendLayout();
            foreach(var c in new SkinControl[]{summary,strip,problems,checkTitle,playTitle,linkTitle,localTitle,judgeLabel,sideLabel,replayLabel,previewLabel,
                constantSpeedLabel,constantSpeed,chainLabel,chainDisplay,studioVolume,
                gradeTextLabel,replayLabels,timingLabel,timingWord,msLabel,timingMs,placeLabel,timingPlace,scoreLabel,scorePanel,
                linkNote,linkStatus,clockText,statusLine,speed,speedMode,judgment,inputSide,replayView,previewView,corner})c.SetScale(k);
            seek.SetScale(k);

            // header: title on the left, page buttons on the right; a second row when the window is too narrow
            float buttonRoom=!nativePlayback && FormBorderStyle==FormBorderStyle.None?0:138*Scale96/k+16;
            var buttons=new List<Control>{libraryButton,takesButton};
            if(pictureButton.Visible)buttons.Add(pictureButton);
            buttons.Add(settings);buttons.Add(softwareButton);buttons.Add(fullButton);
            settings.Text=drawer==1?"收起设置":"设置";settings.On=drawer==1;settings.Invalidate();
            float bw=portrait?158:180,gap=portrait?8:14,bh=46,need=buttons.Count*bw+(buttons.Count-1)*gap;
            float right=W-buttonRoom-24;bool twoRows=right-need<(portrait?250:420);
            float header=twoRows?152:portrait?88:92,by=twoRows?94:(header-bh)/2,bx=(twoRows?W-24:right)-need;
            if(bx<24){bw=(W-48-(buttons.Count-1)*gap)/buttons.Count;bx=24;}
            foreach(var b in buttons){b.Bounds=R(bx,by,bw,bh);bx+=bw+gap;}
            root.K=k;root.Portrait=portrait;root.HeaderDesign=header;root.TitleDesign=twoRows?46:header/2;

            float aspect=layoutGame?GameScene.W/GameScene.H:696f/655;
            if(portrait){
                float M=24,transportH=96,transportTop=H-16-transportH,stripH=84,stripTop=transportTop-14-stripH,top=header+8,bottom=stripTop-12,contentH=bottom-top;
                float cw=Math.Min(W-2*M,contentH*aspect),ch=cw/aspect;
                trackHost.Bounds=R((W-cw)/2,top+(contentH-ch)/2,cw,ch);
                strip.Bounds=R(M,stripTop,W-2*M,stripH);strip.Visible=true;
                problemsToggle.Bounds=R(W-M-SummaryStrip.ButtonRoom+18,stripTop+(stripH-46)/2,SummaryStrip.ButtonRoom-36,46);problemsToggle.Visible=true;
                problemsToggle.On=drawer==2;problemsToggle.Invalidate();
                float dw=Math.Min(664,W),dh=bottom-header;
                settingsPanel.SetDrawer(-1);leftPanel.SetDrawer(1);
                LayoutReview(36,28,dw-72,dh-28,k);LayoutSettings(36,28,dw-72,k);
                LayoutTransport(M,transportTop,W-2*M,transportH,R);
                strip.BringToFront();problemsToggle.BringToFront();
                PlaceDrawer(settingsPanel,R(W-dw,header,dw,dh),drawer==1,1);
                PlaceDrawer(leftPanel,R(0,header,dw,dh),drawer==2,-1);
            }else{
                float M=layoutGame?32:48,gutter=layoutGame?20:40,transportH=96,transportTop=H-16-transportH,top=header+16,bottom=transportTop-20,contentH=bottom-top;
                // Reserve only the columns on screen. The game itself keeps its native 9:16 proportions.
                bool twoColumns=layoutGame && drawer!=1;
                float columns=twoColumns?1:2,minSide=layoutGame?424:560;
                float centerMax=W-2*M-columns*(gutter+minSide),cw=Math.Min(contentH*aspect,centerMax),ch=cw/aspect;
                float side=twoColumns?Math.Min(560,W-2*M-gutter-cw):(W-2*M-2*gutter-cw)/2;
                float centerLeft=M+side+gutter;
                if(twoColumns)centerLeft+=(W-M-centerLeft-cw)/2;
                trackHost.Bounds=R(centerLeft,top+(contentH-ch)/2,cw,ch);
                strip.Visible=false;problemsToggle.Visible=false;
                foreach(var panel in new Control[]{leftPanel,settingsPanel})Motion.Stop(panel,false);
                openDrawers.Clear();
                leftPanel.Bounds=R(M,top,side,contentH);leftPanel.SetDrawer(0);leftPanel.Visible=true;
                settingsPanel.Bounds=R(W-M-side,top,side,contentH);settingsPanel.SetDrawer(0);settingsPanel.Visible=drawer==1;
                LayoutReview(0,0,side,contentH,k);LayoutSettings(0,0,side,k);
                LayoutTransport(M,transportTop,W-2*M,transportH,R);
            }
            root.ResumeLayout(true);
            root.Relayout();
            if(windowButtons!=null)windowButtons.BringToFront();
        }

        readonly HashSet<Control> openDrawers=new HashSet<Control>();
        // Portrait drawers slide in from their own edge and slide back out when closed. side: -1 left, 1 right.
        void PlaceDrawer(Control panel,Rectangle target,bool open,int side){
            int outside=side>0?target.X+target.Width:target.X-target.Width;
            if(open==openDrawers.Contains(panel)){
                if(Motion.IsRunning(panel))panel.SetBounds(panel.Left,target.Y,target.Width,target.Height);
                else{panel.Bounds=target;panel.Visible=open;}
                if(open)panel.BringToFront();
                return;
            }
            int current=panel.Left;bool shown=panel.Visible;
            Motion.Stop(panel,false);
            if(open)openDrawers.Add(panel);else openDrawers.Remove(panel);
            int from=open?(shown?current:outside):current,to=open?target.X:outside;
            panel.SetBounds(from,target.Y,target.Width,target.Height);
            if(open){panel.Visible=true;panel.BringToFront();}
            Motion.Play(panel,open?220:160,!open,f=>panel.Left=(int)Math.Round(from+(to-from)*f),open?(Action)null:delegate{panel.Visible=false;});
        }

        // Song card and judgement block, then the problem list filling the rest of the column.
        void LayoutReview(float x,float y,float w,float h,float k){
            Func<float,float,float,float,Rectangle> R=(px,py,pw,ph)=>Rectangle.FromLTRB((int)Math.Round((x+px)*k),(int)Math.Round((y+py)*k),(int)Math.Round((x+px+pw)*k),(int)Math.Round((y+py+ph)*k));
            summary.Bounds=R(0,0,w,SummaryPanel.DesignHeight);
            float listTop=SummaryPanel.DesignHeight+20;
            checkTitle.Bounds=R(0,listTop,Math.Max(100,w-210),36);
            eventsButton.Bounds=R(w-190,listTop-4,190,40);
            problems.Bounds=R(0,listTop+48,w,Math.Max(60,h-listTop-48));
        }
        void LayoutSettings(float x,float y,float w,float k){
            var scroll=settingsPanel.AutoScrollPosition;
            Func<float,float,float,float,Rectangle> R=(px,py,pw,ph)=>Rectangle.FromLTRB((int)Math.Round((x+px)*k)+scroll.X,(int)Math.Round((y+py)*k)+scroll.Y,
                (int)Math.Round((x+px+pw)*k)+scroll.X,(int)Math.Round((y+py+ph)*k)+scroll.Y);
            bool review=Reviewing,link=gameLinkSettings;
            foreach(var c in new Control[]{playTitle,speedMode,speed,constantSpeedLabel,constantSpeed,chainLabel,chainDisplay,studioVolume})c.Visible=!link;
            foreach(var c in new Control[]{judgeLabel,judgment,gradeTextLabel,replayLabels,sideLabel,inputSide,replayLabel,replayView,localTitle,save})c.Visible=!link && review;
            bool gameHud=review && layoutGame;
            foreach(var c in new Control[]{timingLabel,timingWord,msLabel,timingMs,placeLabel,timingPlace,scoreLabel,scorePanel})c.Visible=!link && gameHud;
            previewLabel.Visible=previewView.Visible=!link && !review;
            foreach(var c in new Control[]{linkTitle,lockInput,muteGame,linkNote,linkStatus})c.Visible=link;
            if(link){
                linkTitle.Bounds=R(0,0,w,36);
                lockInput.Bounds=R(0,52,w/2-14,36);muteGame.Bounds=R(w/2+14,52,w/2-14,36);
                linkNote.Bounds=R(0,100,w,26);linkStatus.Bounds=R(0,138,w,InfoRows.RowHeight*3);
                return;
            }
            playTitle.Text=playTitle.AccessibleName=review?"本地回放设置":"谱面演示设置";
            playTitle.Bounds=R(0,0,w,36);
            speedMode.Bounds=R(0,48,w,42);speed.Bounds=R(0,100,w,104);
            float row=216;
            studioVolume.Bounds=R(0,row,w,48);row+=58;
            var pairs=new List<Control[]>();
            pairs.Add(new Control[]{constantSpeedLabel,constantSpeed});
            pairs.Add(new Control[]{chainLabel,chainDisplay});
            if(review){
                pairs.AddRange(new[]{new Control[]{replayLabel,replayView},new Control[]{sideLabel,inputSide},new Control[]{gradeTextLabel,replayLabels},
                    new Control[]{judgeLabel,judgment}});
                if(gameHud)pairs.AddRange(new[]{new Control[]{timingLabel,timingWord},new Control[]{msLabel,timingMs},
                    new Control[]{placeLabel,timingPlace},new Control[]{scoreLabel,scorePanel}});
            }else pairs.Add(new Control[]{previewLabel,previewView});
            foreach(var pair in pairs){
                pair[0].Bounds=R(0,row,118,40);pair[1].Bounds=R(118,row,w-118,40);row+=50;
            }
            if(review){localTitle.Bounds=R(0,row+10,w,36);save.Bounds=R(0,row+60,w,54);}
        }
        void LayoutTransport(float x,float y,float w,float h,Func<float,float,float,float,Rectangle> R){
            play.Bounds=R(x,y,96,h);
            clockText.Bounds=R(x+116,y+4,206,h-8);
            seek.Bounds=R(x+336,y,Math.Max(100,w-336),h-30);
            statusLine.Bounds=R(x+332,y+h-28,Math.Max(100,w-332),28);
        }

        // Switches pages under the game-style shutter when the window can be captured; otherwise switches at once.
        void Transition(ShutterCard card,Action change){
            var shot=ShutterTransition.Allowed && !showingGame && root.IsHandleCreated?(nativeSnapshot==null?ShutterTransition.Snapshot(this):nativeSnapshot()):null;
            ShutterTransition.Play(this,shot,card,change);
        }

        void RefreshReview(bool review,bool strict){
            if(chart==digestChart && strict==digestStrict)return;
            digestChart=chart;digestStrict=strict;
            digest=ReviewDigest.Build(chart,strict,review);
            summary.SetDigest(digest,review);strip.SetDigest(digest,review);problems.SetDigest(digest,review);
            problemsToggle.Text="问题操作  "+digest.Problems.Count;
        }
        string[] ModeTags(){
            var tags=mode.Split(new[]{'（','）'},StringSplitOptions.RemoveEmptyEntries).Select(t=>t.Trim()).Where(t=>t.Length>0).ToList();
            if(stored && (chart.Replay || chart.Estimated))tags.Add("已保存到本机");
            return tags.ToArray();
        }
        // Status text from other parts of the tool, shown without its own leading label and with plain separators.
        static string StatusValue(string text,string label){
            text=(text??"").Trim();
            if(label.Length>0 && text.StartsWith(label,StringComparison.Ordinal))text=text.Substring(label.Length).TrimStart(' ','·','：',':');
            return Regex.Replace(text,@"\s*·\s*|\s{2,}","，");
        }
    }
}
