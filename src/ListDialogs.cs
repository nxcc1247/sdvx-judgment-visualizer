using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace VoltexScope {
    // Rows of the list dialogs on the select page's row list: the slanted frame, lit when selected or under the pointer,
    // then the row's content painted by paint in design units, over the dialog's backdrop that shows through.
    static class DialogRows {
        internal static RowList<T>.RowPainter Painter<T>(float k,Action<Graphics,RectangleF,T> paint) where T:class {
            return (g,item,area,selected,hover)=>{
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                var state=g.Save();g.TranslateTransform(area.X,area.Y);g.ScaleTransform(k,k);
                var row=new RectangleF(4,3,area.Width/k-8,area.Height/k-6);
                UiSkin.Slant(g,row,10,selected?Color.FromArgb(235,14,42,54):hover?Color.FromArgb(225,22,34,46):Color.FromArgb(205,14,20,30),
                    selected?UiSkin.Cyan:hover?Color.FromArgb(160,UiSkin.Cyan):Color.FromArgb(70,96,110),selected?1.8f:1);
                paint(g,row,item);
                g.Restore(state);
            };
        }
    }

    // Chart details supplied from the loaded song library for a take in 我的回放.
    internal struct TakeChart {
        internal decimal Level;
        internal string Jacket;
    }

    // 我的回放: the saved takes, newest first, as game-styled rows. A row shows what the take's file name holds and fills
    // in the chart level and jacket from the loaded library: the chart plate, the title, and when and where it was played.
    internal sealed class ReplayListDialog : GameDialog {
        // One take. ToString is what list readers announce.
        sealed class Take {
            internal string Path,Title,Kind,Place,Jacket;internal decimal Level;internal DateTime? Played;internal bool Broken;
            internal Image Thumb;internal bool JacketStarted;
            public override string ToString(){return (Broken?"[无法读取] ":"")+LocalTakes.DisplayName(Path);}
        }
        // "yyyy-MM-dd HH-mm-ss fff  <title>"; the title is "游戏  <song> · <KIND>" for games recorded by the background
        // and "<song>  ·  <KIND>  <level>" for takes saved in the workbench.
        static readonly Regex Difficulty=new Regex(@"^(.*\S)\s+·\s+([A-Z]{3})(?:\s+(\d+(?:\.\d+)?))?$");
        static readonly Regex Practice=new Regex(@"^练习 (.*\S)\s+·\s+([A-Z]{3}(?:\s+\d+(?:\.\d+)?)?)\s+·\s+(\d+–\d+)$");
        static Take Read(string path,bool broken){
            var take=new Take{Path=path,Broken=broken};
            string name=LocalTakes.DisplayName(path),title=name;
            DateTime played;
            if(name.Length>25 && DateTime.TryParseExact(name.Substring(0,23),"yyyy-MM-dd HH-mm-ss fff",CultureInfo.InvariantCulture,DateTimeStyles.None,out played)){
                take.Played=played;title=name.Substring(25).Trim();
            }
            take.Place="工作台";
            if(title.StartsWith("游戏  ",StringComparison.Ordinal)){take.Place="游戏";title=title.Substring(4);}
            // a practice song played in the game: "练习 <song> · <KIND>  <level> · <first>–<last>"
            var practice=Practice.Match(title);
            if(practice.Success){title=practice.Groups[1].Value+" · "+practice.Groups[2].Value;take.Place+=" · 第 "+practice.Groups[3].Value+" 小节练习";}
            var m=Difficulty.Match(title);
            if(m.Success){
                title=m.Groups[1].Value;take.Kind=m.Groups[2].Value;
                decimal level;if(decimal.TryParse(m.Groups[3].Value,NumberStyles.Number,CultureInfo.InvariantCulture,out level))take.Level=level;
            }
            take.Title=title;return take;
        }

        readonly RowList<Take> list;
        readonly List<Take> takes;
        readonly Func<string,string,TakeChart> chartOf;
        readonly WrapLabel detail=new WrapLabel("");
        readonly GameButton open=new GameButton("观看回放",GameButtonLook.Primary);
        bool shown;
        const float BoxWidth=640,Side=20;
        const float JacketSize=50;
        // load opens a take and reports whether it could be read; unreadable holds the reasons of takes that could not.
        // chartOf finds a song's level and jacket file by title and chart kind (empty when the library has none).
        internal ReplayListDialog(string[] paths,IDictionary<string,string> unreadable,Func<string,bool> load,Func<string,string,TakeChart> chartOf)
            :base("MY REPLAYS","我的回放",BoxWidth,560){
            this.chartOf=chartOf;
            list=new RowList<Take>(DialogRows.Painter<Take>(K,PaintTake),take=>take.ToString(),"回放列表");
            Controls.Add(list);Place(list,Side,62,BoxWidth-2*Side,FooterTop-62-10);list.RowHeight=(int)Math.Round(64*K);
            Footer=true;
            Controls.Add(detail);Place(detail,Side+4,FooterTop+12,BoxWidth-2*Side-200,48);
            Controls.Add(open);Place(open,BoxWidth-Side-180,FooterTop+12,180,48);
            takes=paths.Select(p=>Read(p,unreadable.ContainsKey(p))).ToList();
            ApplyCatalog();
            list.SetItems(takes,null);
            Shown+=delegate{shown=true;LoadJackets();}; // the window exists from here, so finished pictures can be handed to it
            FormClosed+=delegate{foreach(var image in takes.Select(t=>t.Thumb).Where(i=>i!=null).Distinct())image.Dispose();};
            Action select=delegate{
                if(list.SelectedIndex<0)return;
                string error;bool failed=unreadable.TryGetValue(paths[list.SelectedIndex],out error);
                detail.Text=failed?error:unreadable.ContainsKey(paths[0])?"最近一局无法读取，可以选择其他回放。":"双击回放可直接观看。";
                detail.Color=failed?UiSkin.Danger:UiSkin.Muted;
                open.Text=failed?"重试这条回放":"观看回放";
            };
            list.SelectedIndexChanged+=delegate{select();};
            list.SelectedIndex=Math.Max(0,Array.FindIndex(paths,p=>!unreadable.ContainsKey(p)));
            open.Click+=delegate{
                int index=list.SelectedIndex;if(index<0)return;
                if(load(paths[index])){DialogResult=DialogResult.OK;return;}
                var take=list.SelectedItem;take.Broken=unreadable.ContainsKey(paths[index]);list.RefreshItem(take);select();
            };
            AcceptButton=open;list.Activated+=delegate{open.PerformClick();};Shown+=delegate{list.Focus();};
            select();
        }
        bool ApplyCatalog(){
            if(chartOf==null)return false;
            bool changed=false;
            foreach(var take in takes){
                if(take.Level>0 && take.Jacket!=null)continue;
                var info=chartOf(take.Title,take.Kind);
                if(take.Level<=0 && info.Level>0){take.Level=info.Level;changed=true;}
                if(take.Jacket==null && info.Jacket!=null){take.Jacket=info.Jacket;changed=true;}
            }
            return changed;
        }
        internal void RefreshCatalog(){
            if(IsDisposed)return;
            if(ApplyCatalog())list.ClearRows();
            if(shown)LoadJackets();
        }
        // Jackets are read on a worker thread, shrunk to the row's size, and each row repaints when its picture arrives,
        // so a long list opens at once. Pictures that arrive after the dialog closed are dropped.
        void LoadJackets(){
            int side=(int)Math.Ceiling(JacketSize*K);
            var wanted=takes.Where(t=>t.Jacket!=null && !t.JacketStarted).ToList();
            if(wanted.Count==0)return;
            foreach(var take in wanted)take.JacketStarted=true;
            System.Threading.Tasks.Task.Run(delegate{
                var cache=new Dictionary<string,Image>(StringComparer.OrdinalIgnoreCase);
                foreach(var take in wanted){
                    Image thumb;
                    if(!cache.TryGetValue(take.Jacket,out thumb)){thumb=Shrink(take.Jacket,side);cache[take.Jacket]=thumb;}
                    if(thumb==null)continue;
                    var t=take;var picture=thumb;
                    try{BeginInvoke((Action)delegate{if(IsDisposed)return;t.Thumb=picture;list.RefreshItem(t);});}
                    catch(InvalidOperationException){ // the dialog has closed: nothing will show these pictures
                        foreach(var image in cache.Values)if(image!=null)image.Dispose();
                        return;
                    }
                }
            });
        }
        static Image Shrink(string file,int side){
            using(var source=ReplayArt.LoadPicture(file)){
                if(source==null)return null;
                var thumb=new Bitmap(side,side);
                using(var g=Graphics.FromImage(thumb)){
                    g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;g.DrawImage(source,0,0,side,side);
                }
                return thumb;
            }
        }
        static void PaintTake(Graphics g,RectangleF row,Take take){
            float x=row.X+18;
            // the song's jacket at the right end of the row; a dark square while it loads or when the library lacks it
            var jacket=new RectangleF(row.Right-24-JacketSize,row.Y+(row.Height-JacketSize)/2,JacketSize,JacketSize);
            UiSkin.Jacket(g,take.Thumb,jacket);
            using(var p=new Pen(Color.FromArgb(120,UiSkin.Cyan),1))g.DrawRectangle(p,jacket.X,jacket.Y,jacket.Width,jacket.Height);
            float right=jacket.Left-12;
            if(take.Kind!=null){UiSkin.KindPlate(g,take.Kind,take.Level,new RectangleF(x,row.Y+8,104,26));x+=116;}
            float tag=take.Broken?ReplayArt.TagWidth(g,"无法读取")+12:0;
            UiSkin.Text(g,take.Title,UiSkin.Title,19,take.Broken?UiSkin.Muted:Color.White,x,row.Y+21,0,false,FontStyle.Regular,
                Math.Max(10,right-x-tag));
            string when=take.Played.HasValue?take.Played.Value.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture):"";
            float w=UiSkin.Text(g,when,UiSkin.Latin,13,UiSkin.Muted,row.X+20,row.Y+44);
            UiSkin.Text(g,take.Place,UiSkin.Cjk,13,UiSkin.Muted,row.X+20+w+(w>0?12:0),row.Y+44);
            if(take.Broken)ReplayArt.Tag(g,"无法读取",right-ReplayArt.TagWidth(g,"无法读取"),row.Y+row.Height/2,UiSkin.Danger);
        }
    }

    // 本局按键明细: every press and release with its lane, label and, for problems, the marker; a switch keeps only the
    // multiple presses and hold problems. Chosen is the action to jump to.
    internal sealed class KeyLogDialog : GameDialog {
        readonly RowList<KeyAction> list;
        readonly ToggleSwitch filter=new ToggleSwitch("只看多按和长条异常");
        readonly GameButton jump=new GameButton("定位到选中操作",GameButtonLook.Primary);
        readonly IList<KeyAction> actions;
        const float BoxWidth=640,Side=20;
        internal KeyAction Chosen {get;private set;}
        internal KeyLogDialog(IList<KeyAction> actions):base("KEY LOG","本局按键明细",BoxWidth,600){
            this.actions=actions;
            Controls.Add(filter);Place(filter,Side+4,64,330,28);
            list=new RowList<KeyAction>(DialogRows.Painter<KeyAction>(K,PaintAction),a=>a.ToString(),"按键明细");
            Controls.Add(list);Place(list,Side,104,BoxWidth-2*Side,FooterTop-104-10);list.RowHeight=(int)Math.Round(38*K);
            Footer=true;
            Controls.Add(jump);Place(jump,BoxWidth-Side-210,FooterTop+12,210,48);
            filter.CheckedChanged+=delegate{Fill();};
            Action go=delegate{var a=list.SelectedItem;if(a!=null){Chosen=a;DialogResult=DialogResult.OK;}};
            jump.Click+=delegate{go();};list.Activated+=delegate{go();};AcceptButton=jump;Shown+=delegate{list.Focus();};
            Fill();
        }
        void Fill(){
            list.SetItems(actions.Where(a=>!filter.Checked || a.Problem).ToList(),list.SelectedItem);Repaint();
        }
        protected override void PaintContent(Graphics g){
            UiSkin.Text(g,list.Count+" 条",UiSkin.Cjk,14,UiSkin.Muted,BoxWidth-Side-8,78,2);
        }
        static void PaintAction(Graphics g,RectangleF row,KeyAction a){
            float cy=row.Y+row.Height/2;
            UiSkin.Text(g,(a.Time<0?"−":"")+TimeSpan.FromSeconds(Math.Abs(a.Time)).ToString(@"mm\:ss\.fff",CultureInfo.InvariantCulture),UiSkin.Latin,15,Color.White,row.X+20,cy);
            var lane=ReplayArt.LaneColor(a.Lane);string name=Chart.Lanes[a.Lane];
            UiSkin.Slant(g,new RectangleF(row.X+128,cy-10,72,20),6,Color.FromArgb(60,lane),lane,1);
            UiSkin.Text(g,name,UiSkin.Latin,12,lane,row.X+164,cy,1);
            UiSkin.Text(g,a.Down?"▼":"▲",UiSkin.Cjk,11,a.Down?UiSkin.Cyan:UiSkin.Muted,row.X+216,cy);
            string marker=a.Problem?(string.IsNullOrEmpty(a.Marker)?"异常":a.Marker):null;
            float tagW=marker==null?0:ReplayArt.TagWidth(g,marker)+16;
            UiSkin.Text(g,a.Label,UiSkin.Cjk,14,Color.FromArgb(220,228,232),row.X+236,cy,0,false,FontStyle.Regular,Math.Max(10,row.Right-row.X-260-tagW));
            if(marker!=null)ReplayArt.Tag(g,marker,row.Right-24-ReplayArt.TagWidth(g,marker),cy,a.Marker=="早松" || a.Marker=="中途按下"?UiSkin.Caution:UiSkin.Danger);
        }
    }
}
