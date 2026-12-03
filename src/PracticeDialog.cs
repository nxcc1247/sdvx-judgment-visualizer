using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class PracticeDialog : Form {
        readonly string root;
        readonly Song song;
        readonly SongChart selection;
        readonly Chart chart;
        readonly NumericUpDown first=new NumericUpDown(),last=new NumericUpDown();
        readonly Label time=Line(),status,hint;
        readonly Button preview=new Button(),done=new Button(),apply;
        bool applied;string nextStep;
        internal bool Writing {get;private set;}
        internal string Summary {get;private set;}
        internal int First {get{return (int)first.Value;}}
        internal int Last {get{return (int)last.Value;}}

        static Label Line(){return new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};}
        internal PracticeDialog(string root,Song song,SongChart selection,Chart chart,Font font,bool gamePractice=false){
            this.root=root;this.song=song;this.selection=selection;this.chart=chart;
            Text=gamePractice?"游戏内片段练习":"片段演示";Font=font;ClientSize=new Size(522,gamePractice?285:190);
            FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;
            MinimizeBox=false;MaximizeBox=false;ShowInTaskbar=false;
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=gamePractice?7:5,Padding=new Padding(14)};
            for(int i=0;i<2;i++)grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            foreach(int height in new[]{32,23,33,26})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
            if(gamePractice){
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute,35));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            }
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,37));
            var title=Line();title.Text=song.Title+" · "+selection;grid.Controls.Add(title,0,0);grid.SetColumnSpan(title,2);
            int bars=chart.Measures.Length-1;
            foreach(var field in new[]{first,last}){
                field.Minimum=1;field.Maximum=bars;field.Dock=DockStyle.Fill;
                field.AccessibleName=field==first?"开始小节":"结束小节";
                int column=field==first?0:1;var label=Line();label.Text=column==0?"开始小节":"结束小节（含）";
                grid.Controls.Add(label,column,1);grid.Controls.Add(field,column,2);
            }
            last.Value=Math.Min(8,bars);
            grid.Controls.Add(time,0,3);grid.SetColumnSpan(time,2);
            if(gamePractice){
                status=Line();hint=Line();apply=new Button();
                status.Font=new Font(font,FontStyle.Bold);
                grid.Controls.Add(status,0,4);grid.SetColumnSpan(status,2);
                grid.Controls.Add(hint,0,5);grid.SetColumnSpan(hint,2);
            }
            var buttons=gamePractice?new[]{preview,apply,done}:new[]{preview,done};
            var actions=new TableLayoutPanel{ColumnCount=buttons.Length,RowCount=1,Dock=DockStyle.Fill,Margin=Padding.Empty};
            foreach(var b in buttons){
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/buttons.Length));b.Dock=DockStyle.Fill;actions.Controls.Add(b);
            }
            preview.Text="演示此段";preview.DialogResult=DialogResult.Retry;
            done.Text="关闭";done.DialogResult=DialogResult.Cancel;CancelButton=done;
            grid.Controls.Add(actions,0,grid.RowCount-1);grid.SetColumnSpan(actions,2);Controls.Add(grid);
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
        void EditRange(){
            time.Text=Chart.Clock(chart.Measures[First-1])+"  —  "+Chart.Clock(chart.Measures[Last]);
            if(apply==null)return;
            applied=false;Summary=null;apply.Text="应用到游戏";
            status.Text="待写入";hint.Text="片段会写入游戏曲目 "+PracticeSlot.Title+"。";
        }
        async Task Publish(){
            if(Writing)return;
            int from=First,to=Last;Writing=true;
            first.Enabled=last.Enabled=preview.Enabled=apply.Enabled=done.Enabled=false;
            apply.Text="正在写入…";status.Text="正在准备谱面…";hint.Text="";
            IProgress<string> progress=new Progress<string>(s=>{if(Writing && !IsDisposed)status.Text=s;});
            try{
                bool created=await Task.Run(()=>PracticeSlot.Apply(root,song,selection,chart,from,to,progress.Report));
                if(IsDisposed)return;
                applied=true;Summary=song.Title+" · "+selection+" · 第 "+from+"–"+to+" 小节已写入";
                status.Text="第 "+from+"–"+to+" 小节已写入游戏曲库";apply.Text="切到游戏";
                bool running=GameWorkspace.GameWindow(root)!=IntPtr.Zero;
                bool? indexed=running && !created?await Task.Run(()=>PracticeSlot.InMergedIndex(root)):(bool?)null;
                if(IsDisposed)return;
                if(!running)nextStep="先启动这套曲库对应的 SDVX。"+PracticeSlot.SelectHint;
                else if(created || indexed==false)nextStep="请正常重启一次 SDVX 以载入练习曲。"+PracticeSlot.SelectHint;
                else nextStep=PracticeSlot.SelectHint;
                hint.Text=nextStep;
            }catch(Exception e){
                if(IsDisposed)return;
                applied=false;status.Text="写入失败";hint.Text=e.Message;Summary=status.Text+" · "+e.Message;apply.Text="重试写入";
            }finally{
                Writing=false;
                if(!IsDisposed)first.Enabled=last.Enabled=preview.Enabled=apply.Enabled=done.Enabled=true;
            }
        }
    }
}
