using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class SoftwareOptions {
        internal bool OpenWithGame, RecordReplay=true, UnlimitedFrames;
        internal int ReplayLimit;
        static string FileName {get{return Path.Combine(LocalTakes.Root,"software-options.txt");}}
        internal static SoftwareOptions Load(){
            var result=new SoftwareOptions();
            try{foreach(string line in File.ReadAllLines(FileName)){
                if(line=="openWithGame=1")result.OpenWithGame=true;
                if(line=="recordReplay=0")result.RecordReplay=false;
                if(line=="replayLimit=20")result.ReplayLimit=20;
                if(line=="replayLimit=50")result.ReplayLimit=50;
                if(line=="frameLimit=0")result.UnlimitedFrames=true;
            }}catch(DirectoryNotFoundException){}catch(FileNotFoundException){}
            return result;
        }
        internal void Save(){
            WriteSettings(FileName,new[]{"openWithGame="+(OpenWithGame?"1":"0"),"recordReplay="+(RecordReplay?"1":"0"),"replayLimit="+ReplayLimit,
                    "frameLimit="+(UnlimitedFrames?"0":"120")});
        }
        internal static void WriteSettings(string dest,string[] lines){
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            string tmp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllLines(tmp,lines);
                if(File.Exists(dest))File.Replace(tmp,dest,null);
                else try{File.Move(tmp,dest);}catch(IOException){if(!File.Exists(dest))throw;File.Replace(tmp,dest,null);}
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }

    internal static class BackgroundTask {
        const string Name="VoltexStudio Game Recorder";
        static dynamic Scheduler(){
            dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
            service.Connect();return service;
        }
        static dynamic Existing(dynamic folder){
            try{return folder.GetTask(Name);}catch(COMException e){if(e.ErrorCode==unchecked((int)0x80070002))return null;throw;}
            catch(FileNotFoundException){return null;}
        }
        static void CheckOwner(dynamic task){
            if(task==null)return;
            var actions=task.Definition.Actions;
            if(actions.Count!=1 || actions[1].Type!=0 || !string.Equals((string)actions[1].Path,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase)
                || (string)actions[1].Arguments!="--background")
                throw new InvalidOperationException("后台属于另一份安装。切换到本目录前请退出游戏，并运行 Enable-GameRecorder.ps1 -MigrateRecorder。");
        }
        // -1 absent, 0 manual start, 1 start at logon.
        internal static int State(){
            dynamic task=Existing(Scheduler().GetFolder(@"\"));
            if(task==null)return -1;
            CheckOwner(task);
            foreach(dynamic trigger in task.Definition.Triggers)
                if(trigger.Type==9 && trigger.Enabled && task.Enabled)return 1;
            return 0;
        }
        internal static void Configure(string action){
            dynamic service=Scheduler(),folder=service.GetFolder(@"\"),old=Existing(folder);
            CheckOwner(old);
            if(action=="cleanup-filters"){Maintenance.RemoveFilters();return;}
            if(action=="remove"){
                if(old!=null)folder.DeleteTask(Name,0);
                GameWorkspace.StopBackground();return;
            }
            if(action!="logon" && action!="manual")throw new ArgumentException("未知的后台操作。");
            dynamic def=service.NewTask(0);
            string user=WindowsIdentity.GetCurrent().Name;
            def.RegistrationInfo.Description="SDVX 工作台的自动回放记录和游戏快捷键";
            def.Principal.UserId=user;def.Principal.LogonType=3;def.Principal.RunLevel=1;
            def.Settings.DisallowStartIfOnBatteries=false;def.Settings.StopIfGoingOnBatteries=false;
            def.Settings.ExecutionTimeLimit="PT0S";def.Settings.MultipleInstances=2;
            def.Settings.RestartInterval="PT1M";def.Settings.RestartCount=10;
            if(action=="logon"){dynamic trigger=def.Triggers.Create(9);trigger.UserId=user;}
            dynamic exe=def.Actions.Create(0);exe.Path=Application.ExecutablePath;exe.Arguments="--background";exe.WorkingDirectory=Application.StartupPath;
            dynamic registered=folder.RegisterTaskDefinition(Name,def,6,user,null,3);
            if(!GameWorkspace.BackgroundRunning())registered.Run(null);
        }
        internal static Task Manage(string action){
            return Task.Run(delegate{
                var info=new ProcessStartInfo(Application.ExecutablePath,"--software-maintenance "+action){UseShellExecute=true,Verb="runas"};
                using(var child=Process.Start(info)){child.WaitForExit();if(child.ExitCode!=0)throw new IOException("后台操作未完成。");}
            });
        }
    }

    internal sealed class SoftwareDialog : Form {
        readonly CheckBox login=new CheckBox{Text="登录 Windows 时启动后台",AutoSize=true};
        readonly CheckBox open=new CheckBox{Text="启动 SDVX 时将工作台打开到任务栏",AutoSize=true};
        readonly CheckBox record=new CheckBox{Text="每局自动录制判定回放",AutoSize=true};
        readonly Label status=new Label{AutoSize=true,MaximumSize=new Size(440,0)};
        readonly Button apply=new Button{Text="保存设置",AutoSize=true},repair=new Button{Text="安装 / 修复后台",AutoSize=true},remove=new Button{Text="完整卸载…",AutoSize=true};
        readonly Button defaults=new Button{Text="恢复出厂设置…",AutoSize=true};
        readonly ComboBox retention=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="回放保留数量",Width=150};
        readonly RadioButton capped=new RadioButton{Text="120 帧",AutoSize=true},unlimited=new RadioButton{Text="无上限",AutoSize=true};
        int taskState; bool busy;
        internal SoftwareDialog(){
            Text="软件设置";StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            MinimizeBox=MaximizeBox=false;ShowInTaskbar=false;AutoScaleMode=AutoScaleMode.Dpi;AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;
            BackColor=Palette.Bg;ForeColor=Palette.Text;Font=new Font("Microsoft YaHei UI",10);
            var panel=new TableLayoutPanel{AutoSize=true,ColumnCount=1,Padding=new Padding(20),Dock=DockStyle.Fill};
            Controls.Add(panel);
            foreach(Control c in new Control[]{login,open,record,status}){c.Margin=new Padding(3,5,3,7);panel.Controls.Add(c);}
            var limits=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
            limits.Controls.Add(new Label{Text="回放保留数量",AutoSize=true,Anchor=AnchorStyles.Left});
            retention.Items.AddRange(new[]{"全部保留","最近 50 局","最近 20 局"});limits.Controls.Add(retention);panel.Controls.Add(limits);
            var frames=new FlowLayoutPanel{AutoSize=true,WrapContents=false,AccessibleName="工作台帧数限制"};
            frames.Controls.Add(new Label{Text="帧数限制",AutoSize=true,Anchor=AnchorStyles.Left});
            frames.Controls.Add(capped);frames.Controls.Add(unlimited);panel.Controls.Add(frames);
            var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new Padding(0,10,0,0)};
            foreach(var b in new[]{apply,defaults,repair,remove}){b.FlatStyle=FlatStyle.Flat;b.BackColor=Palette.Panel;actions.Controls.Add(b);}
            panel.Controls.Add(actions);AcceptButton=apply;
            var options=SoftwareOptions.Load();open.Checked=options.OpenWithGame;record.Checked=options.RecordReplay;retention.SelectedIndex=options.ReplayLimit==20?2:options.ReplayLimit==50?1:0;
            unlimited.Checked=options.UnlimitedFrames;capped.Checked=!options.UnlimitedFrames;
            RefreshStatus();
            defaults.Click+=async delegate{await Maintain(false);};
            apply.Click+=async delegate{await Change("save");};
            repair.Click+=async delegate{await Change("repair");};
            remove.Click+=async delegate{await Maintain(true);};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy)e.Cancel=true;};
        }
        void RefreshStatus(){
            try{taskState=BackgroundTask.State();login.Checked=taskState==1;
                status.Text=taskState<0?"后台未安装。随游戏打开和自动录制需要后台。":GameWorkspace.BackgroundRunning()?"后台正在运行。":"后台已安装，当前未运行。";
                remove.Enabled=true;
            }catch(Exception e){taskState=-2;login.Enabled=repair.Enabled=remove.Enabled=false;status.Text=e.Message;}
        }
        async Task Maintain(bool uninstall){
            if(busy)return;
            string title=uninstall?"完整卸载工作台":"恢复出厂设置";
            using(var confirm=new Form{Text=title,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink}){
                var layout=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(16)};
                var keep=new CheckBox{Text="保留我的回放和回放使用的练习音频",Checked=true,AutoSize=true};
                var ok=new Button{Text=uninstall?"确认卸载":"确认恢复",DialogResult=DialogResult.OK,AutoSize=true};
                var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,AutoSize=true};
                var row=new FlowLayoutPanel{AutoSize=true};row.Controls.Add(cancel);row.Controls.Add(ok);
                layout.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(400,0),Text=uninstall?"将退出工作台，移除程序、后台联动和本机设置。":"将退出工作台，移除后台联动并重置全部软件设置，然后重新打开。"});
                layout.Controls.Add(keep);layout.Controls.Add(row);confirm.Controls.Add(layout);confirm.CancelButton=cancel;confirm.AcceptButton=cancel;
                if(confirm.ShowDialog(this)!=DialogResult.OK)return;
                if(!keep.Checked && MessageBox.Show(this,"永久删除本机所有回放及其练习音频？","删除回放",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                busy=true;Enabled=false;
                try{
                    Maintenance.Preflight();
                    if(BackgroundTask.State()>=0)await BackgroundTask.Manage("remove");
                    else GameWorkspace.StopBackground();
                    Maintenance.RestoreGameOptions();
                    if(Maintenance.PendingFilters)await BackgroundTask.Manage("cleanup-filters");
                    Maintenance.Launch(uninstall,keep.Checked);busy=false;DialogResult=DialogResult.Abort;
                }catch(Exception e){status.Text=e.Message;}finally{busy=false;Enabled=true;}
            }
        }
        async Task Change(string action){
            if(busy)return;busy=true;
            var controls=new Control[]{apply,defaults,repair,remove,open,record,login,retention,capped,unlimited};
            foreach(var c in controls)c.Enabled=false;
            string message="";
            try{
                int limit=retention.SelectedIndex==2?20:retention.SelectedIndex==1?50:0;
                var previous=SoftwareOptions.Load();
                bool frameOnly=action=="save" && previous.UnlimitedFrames!=unlimited.Checked && previous.ReplayLimit==limit &&
                    previous.RecordReplay==record.Checked && previous.OpenWithGame==open.Checked && login.Checked==(taskState==1);
                if(!frameOnly){
                    int extra=limit==0?0:Math.Max(0,LocalTakes.List().Length-limit);
                    if(extra>0 && MessageBox.Show(this,"保存后会永久删除最早的 "+extra+" 局回放，继续吗？","回放保留数量",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
                    bool needBackground=login.Checked || open.Checked || record.Checked;
                    if(action=="repair" || (taskState>=0 && (taskState==1)!=login.Checked) || (taskState==-1 && needBackground)
                        || (taskState>=0 && needBackground && !GameWorkspace.BackgroundRunning()))
                        await BackgroundTask.Manage(login.Checked?"logon":"manual");
                }
                new SoftwareOptions{OpenWithGame=open.Checked,RecordReplay=record.Checked,ReplayLimit=limit,UnlimitedFrames=unlimited.Checked}.Save();
                FrameCadence.Unlimited=unlimited.Checked;
                if(!frameOnly)LocalTakes.TrimToLimit();
                message=action=="repair"?"后台已修复。":"设置已保存。";
            }catch(Win32Exception e){message=e.NativeErrorCode==1223?"已取消管理员授权。":e.Message;}
            catch(Exception e){message=e.Message;}
            finally{busy=false;foreach(var c in controls)c.Enabled=true;RefreshStatus();status.Text=message+" "+status.Text;}
        }
    }
}
