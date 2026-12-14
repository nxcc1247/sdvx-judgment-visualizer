using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace VoltexScope {
    internal static class StudioLog {
        const long MaxBytes=256*1024;
        static readonly object gate=new object();
        static readonly int pid=Process.GetCurrentProcess().Id;

        internal static string FilePath {
            get{return Path.Combine(LocalTakes.Root,"studio.log");}
        }

        internal static void Write(string category,string message){
            if(string.IsNullOrEmpty(message))return;
            try{
                lock(gate){
                    string file=FilePath;
                    Directory.CreateDirectory(LocalTakes.Root);
                    if(File.Exists(file) && new FileInfo(file).Length>MaxBytes){
                        byte[] all=File.ReadAllBytes(file);
                        int start=all.Length/2;
                        int nl=Array.IndexOf(all,(byte)'\n',start);
                        if(nl>=0 && nl+1<all.Length)start=nl+1;
                        using(var s=new FileStream(file,FileMode.Create,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete))
                            s.Write(all,start,all.Length-start);
                    }
                    string clean=message.Replace("\r"," ").Replace("\n"," | ").Trim();
                    string line=string.Format(CultureInfo.InvariantCulture,"[{0:yyyy-MM-dd HH:mm:ss.fff}] [PID {1}] [{2}] {3}{4}",
                        DateTime.Now,pid,string.IsNullOrEmpty(category)?"App":category,clean,Environment.NewLine);
                    byte[] bytes=Encoding.UTF8.GetBytes(line);
                    using(var s=new FileStream(file,FileMode.Append,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete))
                        s.Write(bytes,0,bytes.Length);
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }

        internal static string[] ReadTail(string path,int maxLines){
            if(string.IsNullOrEmpty(path) || !File.Exists(path) || maxLines<=0)return new string[0];
            try{
                var lines=new Queue<string>(maxLines+1);
                using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(fs,Encoding.UTF8,true)){
                    string line;
                    while((line=reader.ReadLine())!=null){
                        if(lines.Count==maxLines)lines.Dequeue();
                        lines.Enqueue(line);
                    }
                }
                return lines.ToArray();
            }catch(IOException){return new string[0];}
            catch(UnauthorizedAccessException){return new string[0];}
        }

        static string SafeReadText(string path){
            if(string.IsNullOrEmpty(path) || !File.Exists(path))return null;
            try{
                using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(fs,Encoding.UTF8,true))
                    return reader.ReadToEnd().Trim();
            }catch(IOException){return null;}
            catch(UnauthorizedAccessException){return null;}
        }

        internal static string BuildReport(int maxLogLines=120,int maxDiagLines=25){
            var sb=new StringBuilder(4096);
            sb.AppendLine("========== VOLTEX STUDIO 诊断报告 ==========");
            sb.AppendLine("生成时间    : "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture));
            sb.AppendLine("程序路径    : "+Application.ExecutablePath);
            try{sb.AppendLine("程序构建时间: "+File.GetLastWriteTime(Application.ExecutablePath).ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture));}catch(IOException){}
            sb.AppendLine("数据目录    : "+LocalTakes.Root);
            sb.AppendLine("操作系统    : "+Environment.OSVersion.VersionString+(Environment.Is64BitOperatingSystem?" (x64)":" (x86)"));
            bool admin=false;
            try{using(var id=WindowsIdentity.GetCurrent())admin=new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);}catch{}
            sb.AppendLine("当前权限    : "+(admin?"管理员":"标准用户"));

            sb.AppendLine();
            sb.AppendLine("--- 后台与配置 ---");
            try{
                int state=BackgroundTask.State();
                string taskDesc=state<0?"未安装":(state==1?"已安装（登录自启）":"已安装（手动启动）");
                sb.AppendLine("计划任务    : "+taskDesc);
            }catch(Exception e){
                sb.AppendLine("计划任务    : 异常 - "+e.Message);
            }
            sb.AppendLine("后台运行中  : "+(GameWorkspace.BackgroundRunning()?"是":"否"));
            var opts=SoftwareOptions.Load();
            sb.AppendLine("软件选项    : 随游戏打开="+(opts.OpenWithGame?"开":"关")+" | 自动录制="+(opts.RecordReplay?"开":"关")+" | 回放上限="+(opts.ReplayLimit==0?"全部保留":opts.ReplayLimit.ToString(CultureInfo.InvariantCulture)));
            sb.AppendLine("游戏内呼出  : "+GameWorkspace.Shortcut());

            sb.AppendLine();
            sb.AppendLine("--- 游戏与录制状态 ---");
            string root=Library.DefaultRoot();
            sb.AppendLine("曲库目录    : "+(string.IsNullOrEmpty(root)?"(未配置)":root));
            string binding=ControllerBindings.FindFile(root);
            sb.AppendLine("手台配置    : "+(string.IsNullOrEmpty(binding)?"(未找到)":binding));
            string statusFile=GameRecorder.StatusFile;
            if(File.Exists(statusFile)){
                string st=SafeReadText(statusFile);
                DateTime mt=File.GetLastWriteTime(statusFile);
                sb.AppendLine("录制状态    : "+(st??"(空)")+"  ["+mt.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)+"]");
            }else{
                sb.AppendLine("录制状态    : (尚未生成 background-status.txt)");
            }
            sb.AppendLine("已保存回放  : "+LocalTakes.List().Length.ToString(CultureInfo.InvariantCulture)+" 局");

            sb.AppendLine();
            sb.AppendLine("--- 相关进程 ---");
            int procCount=0;
            foreach(string pname in new[]{"VoltexStudio","spice64","spice"}){
                foreach(var p in Process.GetProcessesByName(pname)){
                    using(p){
                        procCount++;
                        string exe="(无权限读取路径)";
                        try{exe=p.MainModule.FileName;}catch{}
                        sb.AppendLine("  "+pname+".exe [PID "+p.Id+"] "+exe);
                    }
                }
            }
            if(procCount==0)sb.AppendLine("  (无)");

            string[] rejected=ReadTail(CaptureDiagnostics.FilePath,maxDiagLines);
            if(rejected.Length>0){
                sb.AppendLine();
                sb.AppendLine("--- 被拒绝的事件诊断 (capture-diagnostics.txt 最近 "+rejected.Length+" 条) ---");
                foreach(string line in rejected)sb.AppendLine(line);
            }

            sb.AppendLine();
            string[] logs=ReadTail(FilePath,maxLogLines);
            sb.AppendLine("--- 运行日志 (studio.log 最近 "+logs.Length+" 条) ---");
            if(logs.Length==0){
                sb.AppendLine("(暂无运行日志，启动后台或游玩一局后将自动记录)");
            }else{
                foreach(string line in logs)sb.AppendLine(line);
            }
            sb.AppendLine("============================================");
            return sb.ToString();
        }
    }

    internal sealed class DiagnosticsDialog : GameDialog {
        readonly WrapLabel summary=new WrapLabel("以下诊断报告不包含任何账号密码或 SpiceAPI 密钥，可直接复制或导出发给开发者排查。"){Color=Color.FromArgb(196,210,218)};
        readonly TextBox viewer=new TextBox{
            Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=ScrollBars.Both,
            BorderStyle=BorderStyle.FixedSingle,
            BackColor=Color.FromArgb(14,20,26),ForeColor=Color.FromArgb(218,228,234),
            Font=new Font("Consolas",9.5f,FontStyle.Regular)
        };
        readonly GameButton exportBtn=new GameButton("导出报告…"),
            folderBtn=new GameButton("打开日志目录"),
            refreshBtn=new GameButton("刷新"),
            copyBtn=new GameButton("复制全部",GameButtonLook.Primary),
            closeBtn=new GameButton("关闭"){DialogResult=DialogResult.Cancel};
        const float Side=24,Inner=720-2*Side;

        internal DiagnosticsDialog():base("DIAGNOSTICS","诊断日志",720,560){
            Controls.Add(summary);Place(summary,Side,62,Inner,36);
            Controls.Add(viewer);Place(viewer,Side,104,Inner,368);
            Chrome.Dark(viewer,"DarkMode_Explorer");
            Footer=true;
            Controls.Add(exportBtn);Place(exportBtn,Side,FooterTop+14,124,44);
            Controls.Add(folderBtn);Place(folderBtn,Side+134,FooterTop+14,132,44);
            Controls.Add(refreshBtn);Place(refreshBtn,720-Side-116-12-120-12-88,FooterTop+14,88,44);
            Controls.Add(copyBtn);Place(copyBtn,720-Side-116-12-120,FooterTop+14,120,44);
            Controls.Add(closeBtn);Place(closeBtn,720-Side-116,FooterTop+14,116,44);
            CancelButton=closeBtn;

            refreshBtn.Click+=delegate{Reload("已刷新诊断信息。");};
            copyBtn.Click+=delegate{
                try{
                    Clipboard.SetText(viewer.Text);
                    summary.Text="已复制全部诊断报告到剪贴板，可直接粘贴发送。";
                }catch(Exception e){summary.Text="复制失败："+e.Message;}
            };
            exportBtn.Click+=delegate{Export();};
            folderBtn.Click+=delegate{
                try{
                    Directory.CreateDirectory(LocalTakes.Root);
                    using(Process.Start(new ProcessStartInfo("explorer.exe",LocalTakes.Root){UseShellExecute=true})){}
                }catch(Exception e){summary.Text="无法打开目录："+e.Message;}
            };
            Reload(null);
        }

        void Reload(string note){
            viewer.Text=StudioLog.BuildReport();
            viewer.SelectionStart=viewer.TextLength;
            viewer.ScrollToCaret();
            if(!string.IsNullOrEmpty(note))summary.Text=note;
        }

        void Export(){
            using(var dlg=new SaveFileDialog{
                Title="导出 VOLTEX STUDIO 诊断报告",
                Filter="文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*",
                FileName="VoltexStudio-诊断报告-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+".txt",
                InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            }){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    File.WriteAllText(dlg.FileName,viewer.Text,new UTF8Encoding(false));
                    summary.Text="已导出诊断报告："+dlg.FileName;
                }catch(Exception e){summary.Text="导出失败："+e.Message;}
            }
        }
    }
}
