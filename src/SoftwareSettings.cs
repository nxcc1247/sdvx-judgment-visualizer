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
        internal int ReplayLimit,StageMode=2;
        // The studio's volume in percent (SongAudio.MasterVolume); half by default, so nothing starts at full volume.
        internal int Volume=50;
        const string VolumeKey="volume=";
        static string FileName {get{return Path.Combine(LocalTakes.Root,"software-options.txt");}}
        internal static SoftwareOptions Load(){
            var result=new SoftwareOptions();
            try{foreach(string line in File.ReadAllLines(FileName)){
                if(line=="openWithGame=1")result.OpenWithGame=true;
                if(line=="recordReplay=0")result.RecordReplay=false;
                if(line=="replayLimit=20")result.ReplayLimit=20;
                if(line=="replayLimit=50")result.ReplayLimit=50;
                if(line=="stageMode=0")result.StageMode=0;
                if(line=="stageMode=1")result.StageMode=1;
                if(line=="frameLimit=0")result.UnlimitedFrames=true;
                int volume;
                if(line.StartsWith(VolumeKey,StringComparison.Ordinal) && int.TryParse(line.Substring(VolumeKey.Length),System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out volume) && volume<=100)result.Volume=volume;
            }}catch(DirectoryNotFoundException){}catch(FileNotFoundException){}
            return result;
        }
        internal void Save(){
            WriteSettings(FileName,new[]{"openWithGame="+(OpenWithGame?"1":"0"),"recordReplay="+(RecordReplay?"1":"0"),"replayLimit="+ReplayLimit,
                    "stageMode="+StageMode,"frameLimit="+(UnlimitedFrames?"0":"120"),VolumeKey+Math.Max(0,Math.Min(100,Volume))});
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
            StudioLog.Write("Maintenance","后台计划任务已配置 ("+action+")");
        }
        internal static Task Manage(string action){
            return Task.Run(delegate{
                var info=new ProcessStartInfo(Application.ExecutablePath,"--software-maintenance "+action){UseShellExecute=true,Verb="runas"};
                using(var child=Process.Start(info)){child.WaitForExit();if(child.ExitCode!=0)throw new IOException("后台操作未完成。");}
            });
        }
    }

    // Background, replay and display settings in groups, with the maintenance actions kept apart in red. Design 640 x 640.
    internal sealed class SoftwareDialog : GameDialog {
        readonly ToggleSwitch login=new ToggleSwitch("登录 Windows 时启动后台");
        readonly ToggleSwitch open=new ToggleSwitch("启动 SDVX 时将工作台打开到任务栏");
        readonly ToggleSwitch record=new ToggleSwitch("每局自动录制判定回放");
        readonly WrapLabel status=new WrapLabel(""){Color=Color.FromArgb(220,228,232)};
        readonly GameButton apply=new GameButton("保存设置",GameButtonLook.Primary),close=new GameButton("关闭"){DialogResult=DialogResult.Cancel},
            repair=new GameButton("安装 / 修复后台"),remove=new GameButton("完整卸载…",GameButtonLook.Danger),
            defaults=new GameButton("恢复出厂设置…",GameButtonLook.Danger),
            diagnostics=new GameButton("诊断日志…");
        readonly ChoiceStrip retention=new ChoiceStrip("回放保留数量",new[]{"全部保留","最近 50 局","最近 20 局"});
        readonly ChoiceStrip stage=new ChoiceStrip("游戏背景",new[]{"简洁星空","动态舞台","舞台 + Live2D"});
        readonly ChoiceStrip frames=new ChoiceStrip("工作台帧数限制",new[]{"120 帧","无上限"});
        int taskState; bool busy;
        const float Side=24,Inner=640-2*Side;
        internal SoftwareDialog():base("SETTINGS","软件设置",640,640){
            Section("BACKGROUND","后台",64);
            Add(status,Side+2,100,Inner-2,40);
            Add(login,Side,144,Inner,30);Add(open,Side,184,Inner,30);Add(record,Side,224,Inner,30);
            Section("REPLAY","回放",258);
            Add(new FieldLabel("保留数量"){Color=Color.White,TextSize=16},Side,292,110,38);Add(retention,Side+116,292,Inner-116,38);
            Section("DISPLAY","显示",338);
            Add(new FieldLabel("帧数限制"){Color=Color.White,TextSize=16},Side,372,110,38);Add(frames,Side+116,372,(Inner-116)*2/3f,38);
            Add(new FieldLabel("游戏背景"){Color=Color.White,TextSize=16},Side,418,110,38);Add(stage,Side+116,418,Inner-116,38);
            Section("MAINTENANCE","维护",464);
            float bw=(Inner-24)/3;
            Add(repair,Side,500,bw,44);Add(defaults,Side+bw+12,500,bw,44);Add(remove,Side+2*(bw+12),500,bw,44);
            Footer=true;
            Add(diagnostics,Side,FooterTop+14,132,44);
            Add(close,640-Side-170-12-120,FooterTop+14,120,44);Add(apply,640-Side-170,FooterTop+12,170,48);
            AcceptButton=apply;CancelButton=close;
            var options=SoftwareOptions.Load();open.Checked=options.OpenWithGame;record.Checked=options.RecordReplay;retention.SelectedIndex=options.ReplayLimit==20?2:options.ReplayLimit==50?1:0;
            stage.SelectedIndex=options.StageMode;
            frames.SelectedIndex=options.UnlimitedFrames?1:0;
            RefreshStatus();
            diagnostics.Click+=delegate{using(var d=new DiagnosticsDialog())d.ShowDialog(this);};
            defaults.Click+=async delegate{await Maintain(false);};
            apply.Click+=async delegate{await Change("save");};
            repair.Click+=async delegate{await Change("repair");};
            remove.Click+=async delegate{await Maintain(true);};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy)e.Cancel=true;};
        }
        void Add(Control c,float x,float y,float w,float h){Controls.Add(c);Place(c,x,y,w,h);}
        // Section heading at four fifths of the page size, so a dialog's groups sit below its own title.
        void Section(string english,string chinese,float y){
            var title=new SectionTitle(english,chinese);Add(title,Side,y,Inner,30);title.SetScale(K*.8f);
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
            // The switch belongs to the confirmation box and is disposed with it; its state is read right after.
            bool keepReplays;
            using(var keep=new ToggleSwitch("保留我的回放和回放使用的练习音频"){Checked=true}){
                if(GameMessage.Ask(this,title,uninstall?"将退出工作台，移除程序、后台联动和本机设置。":"将退出工作台，移除后台联动并重置全部软件设置，然后重新打开。",
                    DialogTone.Caution,uninstall?"确认卸载":"确认恢复","取消",true,keep)!=DialogResult.OK)return;
                keepReplays=keep.Checked;
            }
            if(!keepReplays && GameMessage.Ask(this,"删除回放","永久删除本机所有回放及其练习音频？",DialogTone.Caution,"永久删除","取消",true,null)!=DialogResult.OK)return;
            busy=true;Enabled=false;
            try{
                Maintenance.Preflight();
                if(BackgroundTask.State()>=0)await BackgroundTask.Manage("remove");
                else GameWorkspace.StopBackground();
                Maintenance.RestoreGameOptions();
                if(Maintenance.PendingFilters)await BackgroundTask.Manage("cleanup-filters");
                Maintenance.Launch(uninstall,keepReplays);busy=false;DialogResult=DialogResult.Abort;
            }catch(Exception e){status.Text=e.Message;}finally{busy=false;Enabled=true;}
        }
        async Task Change(string action){
            if(busy)return;busy=true;
            var controls=new Control[]{apply,defaults,repair,remove,open,record,login,retention,frames,stage};
            foreach(var c in controls)c.Enabled=false;
            string message="";
            try{
                int limit=retention.SelectedIndex==2?20:retention.SelectedIndex==1?50:0;
                bool unlimited=frames.SelectedIndex==1;
                var previous=SoftwareOptions.Load();
                bool displayOnly=action=="save" && (previous.UnlimitedFrames!=unlimited || previous.StageMode!=stage.SelectedIndex) && previous.ReplayLimit==limit &&
                    previous.RecordReplay==record.Checked && previous.OpenWithGame==open.Checked && login.Checked==(taskState==1);
                if(!displayOnly){
                    int extra=limit==0?0:Math.Max(0,LocalTakes.List().Length-limit);
                    if(extra>0 && GameMessage.Ask(this,"回放保留数量","保存后会永久删除最早的 "+extra+" 局回放，继续吗？",DialogTone.Caution,"继续保存","取消",true,null)!=DialogResult.OK)return;
                    bool needBackground=login.Checked || open.Checked || record.Checked;
                    if(action=="repair" || (taskState>=0 && (taskState==1)!=login.Checked) || (taskState==-1 && needBackground)
                        || (taskState>=0 && needBackground && !GameWorkspace.BackgroundRunning()))
                        await BackgroundTask.Manage(login.Checked?"logon":"manual");
                }
                // settings this dialog does not show (the volume) are kept as they are
                previous.OpenWithGame=open.Checked;previous.RecordReplay=record.Checked;previous.ReplayLimit=limit;previous.UnlimitedFrames=unlimited;
                previous.StageMode=stage.SelectedIndex;previous.Save();
                GameScene.StageMode=previous.StageMode;
                FrameCadence.Unlimited=unlimited;
                if(!displayOnly)LocalTakes.TrimToLimit();
                message=action=="repair"?"后台已修复。":"设置已保存。";
            }catch(Win32Exception e){message=e.NativeErrorCode==1223?"已取消管理员授权。":e.Message;}
            catch(Exception e){message=e.Message;}
            finally{busy=false;foreach(var c in controls)c.Enabled=true;RefreshStatus();status.Text=message+" "+status.Text;}
        }
    }
}
