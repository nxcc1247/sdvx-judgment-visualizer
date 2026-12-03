using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VoltexScope {
    internal partial class Studio {
        // This process owns only an offscreen surface. The game keeps its foreground window.
        internal sealed class NativeDesk : IDisposable {
            readonly Studio studio;
            readonly Process game;
            readonly MemoryMappedViewAccessor view;
            readonly System.Threading.Mutex pixels;
            readonly DeskMouse mouse;
            readonly int generation;
            readonly Timer timer=new Timer{Interval=16};
            readonly List<KeyValuePair<Rectangle,Action>> hits=new List<KeyValuePair<Rectangle,Action>>();
            readonly Font font=new Font("Microsoft YaHei UI",17,FontStyle.Regular,GraphicsUnit.Pixel);
            readonly Font bold=new Font("Microsoft YaHei UI",22,FontStyle.Bold,GraphicsUnit.Pixel);
            readonly StringFormat ellipsis=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap};
            readonly Highway track=new Highway(), sideTrack=new Highway{InputOnly=true};
            Bitmap image,gamePixels;
            byte[] bytes;
            string[] takes;
            Song[] songs=new Song[0];
            Song selected;
            string library,query="",notice="";
            Task<List<Song>> catalog;
            HudInfo info;
            bool libraryPage,playingPage,dirty=true,perspective,searchKeys;
            readonly Dictionary<string,Image> jackets=new Dictionary<string,Image>(StringComparer.OrdinalIgnoreCase);
            int page,click,rows;
            const int Pad=16,Row=46;
            int W {get{return image.Width;}}
            int H {get{return image.Height;}}
            bool Current {get{return view.ReadInt32(0)==NativeDeskMap.Magic && view.ReadInt32(4)!=0 && view.ReadInt32(68)==generation;}}
            NativeDesk(Process game,MemoryMappedViewAccessor view,int generation,System.Threading.Mutex pixels){
                this.pixels=pixels;
                this.game=game;this.view=view;this.generation=generation;
                studio=new Studio(null,true);
                library=GameRecorder.GameRoot(game)??Library.DefaultRoot();
                takes=LocalTakes.List();click=view.ReadInt32(44);
                mouse=new DeskMouse(game.Id,delegate(int x,int y){
                    if(!Current)return;
                    view.Write(48,x);view.Write(52,y);view.Write(44,unchecked(view.ReadInt32(44)+1));
                });
                if(mouse.Registered)view.Write(76,generation);
                timer.Tick+=delegate{Tick();};
            }
            internal static void Run(int id,int generation){
                try{
                    using(var game=Process.GetProcessById(id))
                    using(var map=MemoryMappedFile.OpenExisting(NativeDeskMap.Name(id)))
                    using(var view=map.CreateViewAccessor()){
                        if(view.Capacity<NativeDeskMap.Pixels+4*NativeDeskMap.MaxPixels || view.ReadInt32(0)!=NativeDeskMap.Magic || view.ReadInt32(68)!=generation)return;
                        using(var pixels=new System.Threading.Mutex(false,NativeDeskMap.Name(id)+".pixels"))
                        using(var desk=new NativeDesk(game,view,generation,pixels)){
                            desk.timer.Start();Application.Run();
                        }
                    }
                }catch(ArgumentException){}catch(FileNotFoundException){}catch(UnauthorizedAccessException){}catch(IOException){}
            }
            void Tick(){
                if(!Current || game.HasExited){timer.Stop();Application.ExitThread();return;}
                view.Write(12,Environment.TickCount);
                try{
                    int dw=view.ReadInt32(16),dh=view.ReadInt32(20);
                    if(dw<2 || dh<2)return;
                    double scale=Math.Min(1,Math.Min(1280.0/Math.Max(dw,dh),Math.Sqrt(NativeDeskMap.MaxPixels/((double)dw*dh))));
                    int w=Math.Max(2,(int)(dw*scale)),h=Math.Max(2,(int)(dh*scale));
                    if(image==null || image.Width!=w || image.Height!=h){
                        if(image!=null)image.Dispose();image=new Bitmap(w,h,PixelFormat.Format32bppRgb);bytes=new byte[w*h*4];dirty=true;
                    }
                    if(catalog!=null && catalog.IsCompleted){
                        if(catalog.IsFaulted){notice=catalog.Exception.GetBaseException().Message;}
                        else if(!catalog.IsCanceled){allSongs=catalog.Result;songs=Library.FindSongs(allSongs,query,null,0);}
                        catalog=null;dirty=true;
                    }
                    mouse.Poll();
                    int next=view.ReadInt32(44);
                    if(next!=click){
                        click=next;var pos=new Point(view.ReadInt32(48)*W/10000,view.ReadInt32(52)*H/10000);
                        var hit=hits.LastOrDefault(p=>p.Key.Contains(pos));if(hit.Value!=null)hit.Value();dirty=true;
                    }
                    if(!Current || (!dirty && !(playingPage && studio.running)))return;
                    using(var g=Graphics.FromImage(image)){Paint(g);}
                    dirty=!Publish();
                }catch(Exception e){
                    if(studio.running){studio.running=false;studio.StopMusic();}
                    notice=e.Message;playingPage=false;dirty=true;
                }
            }
            bool Publish(){
                var data=image.LockBits(new Rectangle(0,0,W,H),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                try{Marshal.Copy(data.Scan0,bytes,0,bytes.Length);}finally{image.UnlockBits(data);}
                try{if(!pixels.WaitOne(0))return false;}catch(System.Threading.AbandonedMutexException){}
                try{
                    if(!Current)return false;
                    int seq=(view.ReadInt32(24)&~1)+2;
                    view.Write(24,seq-1);System.Threading.Thread.MemoryBarrier();
                    view.Write(28,W);view.Write(32,H);view.Write(72,generation);
                    view.WriteArray(NativeDeskMap.Pixels,bytes,0,bytes.Length);
                    System.Threading.Thread.MemoryBarrier();view.Write(24,seq);return true;
                }finally{pixels.ReleaseMutex();}
            }
            void Label(Graphics g,Rectangle box,string text,Color color,bool strong=false){
                using(var b=new SolidBrush(color))g.DrawString(text??"",strong?bold:font,b,box,ellipsis);
            }
            void Button(Graphics g,Rectangle box,string text,Action action,bool active=false,string jacket=null){
                using(var b=new SolidBrush(active?Color.FromArgb(18,79,85):Color.FromArgb(30,43,55)))g.FillRectangle(b,box);
                int margin=9;
                if(jacket!=null){
                    Image cover;if(!jackets.TryGetValue(jacket,out cover)){
                        if(jackets.Count>=96){foreach(var item in jackets.Values)if(item!=null)item.Dispose();jackets.Clear();}
                        cover=SongBrowser.LoadImage(jacket,40);jackets[jacket]=cover;
                    }
                    if(cover!=null){g.DrawImage(cover,box.Left+5,box.Top+2,box.Height-4,box.Height-4);margin=box.Height+8;}
                }
                Label(g,new Rectangle(box.X+margin,box.Y,Math.Max(1,box.Width-margin-8),box.Height),text,active?Color.Cyan:Color.White);
                hits.Add(new KeyValuePair<Rectangle,Action>(box,action));
            }
            void SelectPage(bool local){
                if(studio.running)studio.TogglePlay();
                libraryPage=local;playingPage=false;selected=null;page=0;notice="";searchKeys=false;
                if(!local)takes=LocalTakes.List();
                else if(allSongs==null && catalog==null && library!=null){
                    string path=library;catalog=Task.Run(()=>Library.Read(path));
                }
            }
            List<Song> allSongs;
            void SetQuery(string value){
                query=(value??"").Trim();if(query.Length>100)query=query.Substring(0,100);
                songs=Library.FindSongs(allSongs??new List<Song>(),query,null,0);page=0;selected=null;
            }
            void Load(string take,Song song,SongChart difficulty){
                notice="";
                if(take!=null){studio.LoadPath(take,true);if(!studio.running)studio.TogglePlay();}
                else studio.PickSong(song,difficulty,false);
                info=studio.MakeHudInfo();
                perspective=(take!=null?studio.replayView:studio.previewView).SelectedIndex==1;
                playingPage=true;
                if(perspective)PrepareSkin();
            }
            void PrepareSkin(){
                if(studio.gameView==null && library!=null)studio.LoadSkin(library);
                if(studio.gameView==null){perspective=false;notice="本机未找到游戏视角素材，已使用直轨。";}
            }
            void Paint(Graphics g){
                hits.Clear();g.Clear(Color.FromArgb(12,19,26));g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                int x=Pad;
                Button(g,new Rectangle(x,Pad,103,42),"我的回放",()=>SelectPage(false),!playingPage && !libraryPage);x+=110;
                Button(g,new Rectangle(x,Pad,103,42),"本地选曲",()=>SelectPage(true),!playingPage && libraryPage);
                Button(g,new Rectangle(W-Pad-105,Pad,105,42),"返回游戏",()=>{if(Current)view.Write(4,0);});
                if(playingPage){PaintPlayer(g);return;}
                int y=72;
                if(libraryPage && selected==null){
                    Button(g,new Rectangle(Pad,y,72,38),"搜索",()=>searchKeys=!searchKeys,searchKeys);
                    Button(g,new Rectangle(Pad+79,y,72,38),"粘贴",()=>{if(Clipboard.ContainsText())SetQuery(Clipboard.GetText());});
                    Button(g,new Rectangle(Pad+158,y,72,38),"清除",()=>SetQuery(""));
                    Label(g,new Rectangle(Pad+238,y,W-2*Pad-238,38),query,Color.Turquoise);y+=48;
                    if(searchKeys){
                        foreach(string keys in new[]{"1234567890","QWERTYUIOP","ASDFGHJKL","ZXCVBNM⌫"}){
                            int cell=Math.Min(60,(W-2*Pad)/10);
                            for(int k=0;k<keys.Length;k++){
                                char key=keys[k];Button(g,new Rectangle(Pad+k*cell,y,cell-3,34),key.ToString(),
                                    ()=>SetQuery(key=='⌫'?(query.Length==0?"":query.Substring(0,query.Length-1)):query+key));
                            }
                            y+=37;
                        }
                    }
                }
                string title=libraryPage?(selected==null?"本地选曲":selected.Title):"我的回放";
                Label(g,new Rectangle(Pad,y,W-2*Pad,36),title,Color.White,true);y+=42;
                rows=Math.Max(1,(H-y-82)/Row);
                int count=libraryPage?(selected==null?songs.Length:selected.Charts.Count):takes.Length;
                int pages=Math.Max(1,(count+rows-1)/rows);page=Math.Min(page,pages-1);
                for(int i=page*rows;i<Math.Min(count,(page+1)*rows);i++){
                    var box=new Rectangle(Pad,y,W-2*Pad,Row-4);y+=Row;
                    if(!libraryPage){string take=takes[i];Button(g,box,LocalTakes.DisplayName(take),()=>Load(take,null,null));}
                    else if(selected==null){var song=songs[i];Button(g,box,song.Title+"   "+song.Artist,()=>{selected=song;page=0;},false,song.Charts.First().Jacket);}
                    else{var song=selected;var diff=song.Charts[i];Button(g,box,diff.ToString(),()=>Load(null,song,diff),false,diff.Jacket);}
                }
                if(count==0)Label(g,new Rectangle(Pad,y,W-2*Pad,40),catalog!=null?"正在读取本机曲库…":libraryPage?"没有匹配的谱面":"暂无本机回放",Color.Silver);
                int bottom=H-54;
                if(page>0)Button(g,new Rectangle(Pad,bottom,80,38),"上一页",()=>page--);
                if(page+1<pages)Button(g,new Rectangle(Pad+89,bottom,80,38),"下一页",()=>page++);
                Label(g,new Rectangle(Pad+182,bottom,W-2*Pad-182,38),notice.Length>0?notice:(page+1)+" / "+pages,Color.Silver);
            }
            void PaintPlayer(Graphics g){
                studio.UpdateView();var frame=studio.nativeFrame;
                Label(g,new Rectangle(Pad,65,W-2*Pad,34),studio.songTitle??studio.chart.Title,Color.White,true);
                var area=new Rectangle(Pad,104,W-2*Pad,Math.Max(12,H-221));
                if(frame!=null){
                    if(perspective && studio.gameView!=null){
                        var stage=PlaybackLayout.Fit(area.Size,GameScene.ScreenSize);stage.Offset(area.Location);
                        if(gamePixels==null || gamePixels.Size!=stage.Size){
                            if(gamePixels!=null)gamePixels.Dispose();gamePixels=new Bitmap(stage.Width,stage.Height,PixelFormat.Format32bppRgb);
                        }
                        studio.gameView.Chart=studio.chart;studio.gameView.Info=info;
                        if(studio.gameView.ReadScene(gamePixels,frame)){
                            g.DrawImage(gamePixels,new[]{new Point(stage.Left,stage.Bottom),new Point(stage.Right,stage.Bottom),new Point(stage.Left,stage.Top)});
                            if(frame.Review && frame.Side!=InputSide.Hidden){
                                int width=Math.Max(52,Math.Min(area.Width/5,stage.Width/3));
                                var inset=new Rectangle(frame.Side==InputSide.Left?area.Left:area.Right-width,area.Top+area.Height/2,width,area.Height/2);
                                sideTrack.InputJudge=PlaybackLayout.InputJudge(inset.Height);PaintTrack(g,sideTrack,inset,frame);
                            }
                        }else perspective=false;
                    }
                    if(!perspective)PaintTrack(g,track,area,frame);
                }
                int y=H-103;var line=new Rectangle(Pad,y,W-2*Pad,29);
                g.FillRectangle(Brushes.DimGray,line.X,line.Y+10,line.Width,8);
                double now=studio.At(Stopwatch.GetTimestamp()),span=Math.Max(.001,studio.Duration-studio.Earliest);
                g.FillRectangle(Brushes.Turquoise,line.X,line.Y+10,(int)(line.Width*Math.Max(0,Math.Min(1,(now-studio.Earliest)/span))),8);
                hits.Add(new KeyValuePair<Rectangle,Action>(line,()=>studio.Seek(studio.Earliest+span*Math.Max(0,Math.Min(1,(view.ReadInt32(48)*W/10000.0-line.X)/line.Width)))));
                y+=35;Button(g,new Rectangle(Pad,y,80,40),studio.running?"暂停":"播放",studio.TogglePlay);
                Button(g,new Rectangle(Pad+88,y,116,40),perspective?"切到直轨":"游戏视角",()=>{perspective=!perspective;if(perspective)PrepareSkin();});
                Label(g,new Rectangle(Pad+216,y,W-2*Pad-216,40),notice.Length>0?notice:Chart.Clock(now)+" / "+Chart.Clock(studio.Duration),Color.White);
            }
            static void PaintTrack(Graphics g,Highway highway,Rectangle area,Frame frame){
                highway.Size=area.Size;highway.Current=frame;
                var state=g.Save();
                try{g.SetClip(area);g.TranslateTransform(area.X,area.Y);highway.DrawFrame(g);}finally{g.Restore(state);}
            }
            public void Dispose(){
                timer.Dispose();mouse.Dispose();studio.StopMusic();studio.music.Dispose();studio.Dispose();track.Dispose();sideTrack.Dispose();
                foreach(var cover in jackets.Values)if(cover!=null)cover.Dispose();
                if(image!=null)image.Dispose();if(gamePixels!=null)gamePixels.Dispose();font.Dispose();bold.Dispose();ellipsis.Dispose();
            }
        }
    }
}
