using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VoltexScope {
    // Bar range for the section demo and, in game practice, writing that section into the game's practice song.
    // Two steppers for the first and last bar, the range's time, and the write status with the next steps.
    internal sealed class PracticeDialog : GameDialog {
        readonly string root;
        readonly Song song;
        readonly SongChart selection;
        readonly Chart chart;
        readonly BarStepper first=new BarStepper("开始小节"),last=new BarStepper("结束小节（含）"){AccessibleName="结束小节"};
        readonly FieldLabel time=new FieldLabel(""){Color=Color.White,TextSize=17};
        readonly WrapLabel status,hint;
        readonly GameButton preview,done=new GameButton("关闭"),apply;
        bool applied;string nextStep;
        internal bool Writing {get;private set;}
        internal string Summary {get;private set;}
        internal int First {get{return first.Value;}}
        internal int Last {get{return last.Value;}}
        const float BoxWidth=560,Side=24;
        static readonly Color Pending=Color.FromArgb(255,214,120);

        // font is kept for callers; the dialog sets its own scaled face.
        internal PracticeDialog(string root,Song song,SongChart selection,Chart chart,Font font,bool gamePractice=false)
            :base(gamePractice?"PRACTICE":"SECTION",gamePractice?"游戏内片段练习":"片段演示",BoxWidth,gamePractice?384:312){
            this.root=root;this.song=song;this.selection=selection;this.chart=chart;
            float half=(BoxWidth-2*Side-16)/2;
            Add(first,Side,102,half,80);Add(last,Side+half+16,102,half,80);
            Add(time,Side,190,BoxWidth-2*Side,32);
            int bars=chart.Measures.Length-1;
            foreach(var field in new[]{first,last}){field.Minimum=1;field.Maximum=bars;}
            last.Value=Math.Min(8,bars);
            Footer=true;
            preview=new GameButton("演示此段",gamePractice?GameButtonLook.Lamp:GameButtonLook.Primary){DialogResult=DialogResult.Retry};
            done.DialogResult=DialogResult.Cancel;CancelButton=done;
            if(gamePractice){
                status=new WrapLabel(""){Bold=true,TextSize=16};hint=new WrapLabel(""){TextSize=14};apply=new GameButton("应用到游戏",GameButtonLook.Primary);
                Add(status,Side,226,BoxWidth-2*Side,26);Add(hint,Side,254,BoxWidth-2*Side,48);
                Add(preview,Side,FooterTop+14,150,44);Add(done,BoxWidth-Side-170-12-110,FooterTop+14,110,44);Add(apply,BoxWidth-Side-170,FooterTop+12,170,48);
            }else{
                Add(done,BoxWidth-Side-170-12-110,FooterTop+14,110,44);Add(preview,BoxWidth-Side-170,FooterTop+12,170,48);
            }
            first.ValueChanged+=delegate{last.Minimum=first.Value;EditRange();};
            last.ValueChanged+=delegate{EditRange();};
            if(apply!=null)apply.Click+=async delegate{
                if(!applied){await Publish();return;}
                if(GameWorkspace.GameWindow(root)==IntPtr.Zero){hint.Text="请先启动这套曲库对应的 SDVX。"+nextStep;return;}
                DialogResult=DialogResult.Yes;
            };
            FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(Writing && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
            };
            EditRange();
        }
        void Add(Control c,float x,float y,float w,float h){Controls.Add(c);Place(c,x,y,w,h);}
        // The chart: its difficulty plate and the song title.
        protected override void PaintContent(Graphics g){
            UiSkin.KindPlate(g,selection.Kind,selection.Level,new RectangleF(Side,62,118,30));
            UiSkin.Text(g,song.Title,UiSkin.Title,22,Color.White,Side+130,77,0,true,FontStyle.Regular,BoxWidth-2*Side-130);
        }
        void SetStatus(string text,Color color){status.Text=text;status.Color=color;status.Invalidate();}
        void EditRange(){
            time.Text=Chart.Clock(chart.Measures[First-1])+"  —  "+Chart.Clock(chart.Measures[Last]);
            if(apply==null)return;
            applied=false;Summary=null;apply.Text="应用到游戏";
            SetStatus("待写入",Pending);hint.Text="片段会写入游戏曲目 "+PracticeSlot.Title+"。";
        }
        async Task Publish(){
            if(Writing)return;
            int from=First,to=Last;Writing=true;
            first.Enabled=last.Enabled=preview.Enabled=apply.Enabled=done.Enabled=false;
            apply.Text="正在写入…";SetStatus("正在准备谱面…",UiSkin.Cyan);hint.Text="";
            IProgress<string> progress=new Progress<string>(s=>{if(Writing && !IsDisposed)status.Text=s;});
            try{
                bool created=await Task.Run(()=>PracticeSlot.Apply(root,song,selection,chart,from,to,progress.Report));
                if(IsDisposed)return;
                applied=true;Summary=song.Title+" · "+selection+" · 第 "+from+"–"+to+" 小节已写入";
                SetStatus("第 "+from+"–"+to+" 小节已写入游戏曲库",UiSkin.Lime);apply.Text="切到游戏";
                bool running=GameWorkspace.GameWindow(root)!=IntPtr.Zero;
                bool? indexed=running && !created?await Task.Run(()=>PracticeSlot.InMergedIndex(root)):(bool?)null;
                if(IsDisposed)return;
                if(!running)nextStep="先启动这套曲库对应的 SDVX。"+PracticeSlot.SelectHint;
                else if(created || indexed==false)nextStep="请正常重启一次 SDVX 以载入练习曲。"+PracticeSlot.SelectHint;
                else nextStep=PracticeSlot.SelectHint;
                hint.Text=nextStep;
            }catch(Exception e){
                if(IsDisposed)return;
                applied=false;SetStatus("写入失败",UiSkin.Danger);hint.Text=e.Message;Summary=status.Text+" · "+e.Message;apply.Text="重试写入";
            }finally{
                Writing=false;
                if(!IsDisposed)first.Enabled=last.Enabled=preview.Enabled=apply.Enabled=done.Enabled=true;
            }
        }
    }
}
