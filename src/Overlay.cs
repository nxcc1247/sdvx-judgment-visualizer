using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class Overlay : Form {
        readonly Process owner;
        readonly FrameChannel channel;
        readonly EventWaitHandle stop;
        readonly Highway view=new Highway();
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd,uint key,byte alpha,uint flags);
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);SetLayeredWindowAttributes(Handle,0,255,2);
        }
        [STAThread] static void Main(string[] args){
            SetProcessDPIAware();Guid id;int pid;
            if(args.Length!=2 || !Guid.TryParseExact(args[0],"N",out id) || !int.TryParse(args[1],out pid)){
                MessageBox.Show("请从「SDVX 判定工作台」打开悬浮窗。","SDVX 悬浮窗");return;
            }
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            try{using(var parent=Process.GetProcessById(pid))using(var map=new FrameChannel(args[0],false))
                using(var end=EventWaitHandle.OpenExisting(@"Local\VoltexStop-"+args[0]))
                    Application.Run(new Overlay(parent,map,end));}
            catch(ArgumentException){}catch(System.IO.FileNotFoundException){}catch(WaitHandleCannotBeOpenedException){}
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x00080000|0x00000080|0x00000020;return p;}
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x84){m.Result=new IntPtr(-1);return;}
            if(m.Msg==0x21){m.Result=new IntPtr(3);return;}
            base.WndProc(ref m);
        }
        Overlay(Process owner,FrameChannel channel,EventWaitHandle stop){
            this.owner=owner;this.channel=channel;this.stop=stop;
            Text="SDVX 判定悬浮窗";FormBorderStyle=FormBorderStyle.None;TopMost=true;
            ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;BackColor=Palette.Bg;
            view.Dock=DockStyle.Fill;Controls.Add(view);Place(0,0);
            timer.Interval=16;timer.Tick+=Tick;timer.Start();FormClosed+=delegate{timer.Dispose();};
        }
        void Place(int corner,int monitor){
            var screens=Screen.AllScreens;
            var a=screens[Math.Max(0,Math.Min(monitor,screens.Length-1))].WorkingArea;
            int h=Math.Min(a.Height-20,Math.Min(690,Math.Max(400,(int)(a.Height*.53))));
            int w=Math.Min(a.Width-20,Math.Max(300,(int)(h*.72)));
            var desired=new Rectangle(corner%2==0?a.Right-w-10:a.Left+10,corner<2?a.Top+10:a.Bottom-h-10,w,h);
            if(Bounds!=desired)Bounds=desired;
        }
        void Tick(object sender,EventArgs e){
            if(stop.WaitOne(0) || owner.HasExited){Close();return;}
            var f=channel.Read();if(f==null)return;
            if(f.Corner!=lastCorner || f.Monitor!=lastMonitor){Place(f.Corner,f.Monitor);lastCorner=f.Corner;lastMonitor=f.Monitor;}
            view.Current=f;
        }
        int lastCorner=-1,lastMonitor=-1;
    }
}
