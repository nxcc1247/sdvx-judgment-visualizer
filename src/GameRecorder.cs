using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VoltexScope {
    internal sealed class GameRecorder : IDisposable {
        internal static string StatusFile {get{return Path.Combine(LocalTakes.Root,"background-status.txt");}}
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        readonly Thread thread;
        string lastStatus;
        internal void Status(string text){
            if(lastStatus==text)return;
            try{Directory.CreateDirectory(LocalTakes.Root);File.WriteAllText(StatusFile,text);lastStatus=text;}catch(IOException){}
            StudioLog.Write("Recorder",text);
        }
        public GameRecorder(bool startWorker=true){
            thread=new Thread(Run){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="SDVX automatic capture"};
            if(startWorker)thread.Start();
        }
        internal static string GameRoot(Process game){
            try{
                string home=Path.GetDirectoryName(game.MainModule.FileName);
                if(Library.IsRoot(home) && (File.Exists(Path.Combine(home,"modules","soundvoltex.dll")) || File.Exists(Path.Combine(home,"soundvoltex.dll"))))return home;
                foreach(ProcessModule module in game.Modules)
                    if(string.Equals(module.ModuleName,"soundvoltex.dll",StringComparison.OrdinalIgnoreCase))
                        return Installation.Nearby(Path.GetDirectoryName(module.FileName));
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            return null;
        }
        internal static Process FindGame(){
            int session;using(var self=Process.GetCurrentProcess())session=self.SessionId;
            string preferred=Library.ConfiguredRoot();
            Process candidate=null;
            foreach(string name in new[]{"spice64","spice"}){
                foreach(var p in Process.GetProcessesByName(name)){
                    try{
                        string root=p.SessionId==session?GameRoot(p):null;
                        if(root!=null){
                            if(string.Equals(root,preferred,StringComparison.OrdinalIgnoreCase)){
                                if(candidate!=null)candidate.Dispose();return p;
                            }
                            if(candidate==null){candidate=p;continue;}
                        }
                    }
                    catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
                    p.Dispose();
                }
            }
            return candidate;
        }
        void Run(){
            while(!stop.WaitOne(0)){
                try{
                    if(!SoftwareOptions.Load().RecordReplay){Status("自动录制已关闭");if(stop.WaitOne(1800))break;continue;}
                    using(var game=FindGame()){
                        if(game==null){Status("自动录制已就绪 · 等待游戏");}
                        else Watch(game);
                    }
                }catch(Exception e){Status("自动录制 · "+e.Message);}
                if(stop.WaitOne(1800))break;
            }
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern uint QueryDosDevice(string drive,StringBuilder target,int size);
        struct Opened {public string Path;public long Stamp;}
        internal static string GameLog(Process game,string root,string fileName="log.txt",bool useFixture=false){
            string inRoot=Path.Combine(root,fileName);
            if(useFixture || game==null)return inRoot;
            string home=null;
            try{home=Path.GetDirectoryName(game.MainModule.FileName);}
            catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            return ResolveLogPath(home,root,fileName);
        }
        internal static string ResolveLogPath(string home,string root,string fileName="log.txt"){
            var candidates=new List<string>();
            Action<string> add=dir=>{
                if(string.IsNullOrEmpty(dir))return;
                string full=Path.GetFullPath(Path.Combine(dir,fileName));
                if(!candidates.Any(c=>string.Equals(c,full,StringComparison.OrdinalIgnoreCase)))candidates.Add(full);
            };
            add(home);
            add(root);
            var parent=Directory.GetParent(root.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar));
            if(parent!=null)add(parent.FullName);
            string best=null;DateTime bestTime=DateTime.MinValue;
            foreach(string path in candidates){
                if(!File.Exists(path))continue;
                DateTime t=File.GetLastWriteTimeUtc(path);
                if(best==null || t>bestTime){best=path;bestTime=t;}
            }
            return best??candidates[0];
        }
        internal void Watch(Process game,string fixtureRoot=null){
            string root=fixtureRoot??GameRoot(game);
            if(root==null)throw new IOException("运行中的游戏曲库位置已失效。");
            // ETW and the grade provider can spell the same directory with long or 8.3 paths.
            root=Path.GetFullPath(root);
            string musicPrefix=Path.Combine(root,"data","music")+Path.DirectorySeparatorChar;
            string modsPrefix=Path.Combine(root,"data_mods")+Path.DirectorySeparatorChar;
            string activeBinding=fixtureRoot==null?ControllerBindings.FindForGame(game,root):ControllerBindings.FindFile(root);
            string volume=Path.GetPathRoot(root);
            var device=new StringBuilder(1024);
            if(QueryDosDevice(volume.Substring(0,2),device,device.Capacity)==0)throw new IOException("无法解析游戏所在的磁盘。");
            string devicePrefix=device.ToString()+"\\";
            var opened=new Queue<Opened>();
            string gameLog=GameLog(game,root,"log.txt",fixtureRoot!=null);
            if(fixtureRoot==null)StudioLog.Write("Recorder","发现游戏 PID="+game.Id+" | 曲库="+root+" | 日志="+gameLog+" | 手台配置="+(activeBinding??"(未找到)"));
            bool skipLog=(DateTime.Now-game.StartTime).TotalSeconds>8 || File.GetLastWriteTime(gameLog)<game.StartTime.AddSeconds(-2);
            var tail=new SceneLog(gameLog,skipLog);
            var providerLog=new SceneLog(GameLog(game,root,"sdvx_accuracy.log",fixtureRoot!=null),true);
            Opened latest=new Opened();AutoTake take=null;GameGrades finalGrades=null;
            long end=0,finishAt=0;
            Task<double?> speedProbe=null;string probedPath=null;double? observedSpeed=null;
            IInputReader reader=null;
            Mutex practiceGate=null;
            Action guard=delegate{
                if(take==null || take.Path==null || practiceGate!=null || take.Path.IndexOf("\\"+PracticeSlot.Layer+"\\",StringComparison.OrdinalIgnoreCase)<0)return;
                var gate=new Mutex(false,@"Local\VoltexStudio.PracticePublish");
                bool acquired;try{acquired=gate.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
                if(acquired)practiceGate=gate;else gate.Dispose();
            };
            long nextInputStatus=0;
            Action drain=delegate{
                if(reader==null || take==null)return;
                foreach(var s in reader.Drain())take.Receive(s);
                long now=Stopwatch.GetTimestamp();
                if(now>=nextInputStatus){Status("录制中 · "+reader.Status);nextInputStatus=now+Stopwatch.Frequency;}
            };
            Action finish=delegate{
                if(take==null)return;
                drain();if(reader!=null){reader.Dispose();reader=null;}
                var done=take;take=null;
                try{
                    if(done.Path==null)throw new IOException("本局未观察到游戏打开的独立 VOX 谱面。");
                    long stopStamp=end==0?Stopwatch.GetTimestamp():end;
                    var grades=GameGrades.Read(game.Id,done.Path,done.Start,stopStamp)??finalGrades;
                    var chart=done.Build(Readers.Load(done.Path),stopStamp,grades);
                    var last=observedSpeed.HasValue?null:GameSpeed.Last(root);
                    var lane=observedSpeed??last??GameSpeed.Read(root);
                    if(lane.HasValue){chart.SpeedMode=3;chart.SpeedValue=lane.Value;chart.SpeedOrigin=observedSpeed.HasValue?"hud":last.HasValue?"previous":"profile";}
                    string label=Library.Identify(root,done.Path,chart);
                    if(practiceGate!=null && done.Path.IndexOf("\\"+PracticeSlot.Layer+"\\",StringComparison.OrdinalIgnoreCase)>=0){
                        string dir=Path.GetDirectoryName(done.Path);
                        chart.PracticeSound=LocalTakes.CacheSound(Path.Combine(dir,Path.GetFileName(dir)+".2dx"));
                        label="练习 "+File.ReadAllText(Path.Combine(root,"data_mods",PracticeSlot.Layer,"section.txt"));
                    }
                    LocalTakes.Save(chart,"游戏  "+label);Status("本局已保存 · "+label);
                    StudioLog.Write("Recorder","回放已写入 · "+label+" (Notes="+chart.Notes.Count+", Keys="+chart.Keys.Count+", Knobs="+chart.KnobTrace.Count+")");
                }catch(Exception e){Status("本局未保存 · "+e.Message);}
                finally{if(practiceGate!=null){practiceGate.ReleaseMutex();practiceGate.Dispose();practiceGate=null;}}
                if(latest.Stamp<=end)latest=new Opened();
                end=finishAt=0;
            };
            using(var trace=new GameChartTrace(game.Id,delegate(string path,long stamp){
                if(!path.StartsWith(devicePrefix,StringComparison.OrdinalIgnoreCase))return;
                string full;
                try{full=Path.GetFullPath(volume+path.Substring(devicePrefix.Length));}
                catch(IOException){return;}catch(ArgumentException){return;}catch(NotSupportedException){return;}
                if(!full.StartsWith(musicPrefix,StringComparison.OrdinalIgnoreCase) && !full.StartsWith(modsPrefix,StringComparison.OrdinalIgnoreCase))return;
                lock(opened)opened.Enqueue(new Opened{Path=full,Stamp=stamp});
            },fixtureRoot==null?"":"-Test-"+game.Id)){
                Status("等待开局 · "+ControllerBindings.CheckInputs(game,activeBinding));
                Action readFiles=delegate{
                    lock(opened)while(opened.Count>0){
                        var item=opened.Dequeue();if(!File.Exists(item.Path))continue;latest=item;
                        if(take!=null && Math.Abs(item.Stamp-take.Start)<25*Stopwatch.Frequency && (end==0 || item.Stamp<=end))
                            {take.Path=item.Path;guard();}
                    }
                };
                Action<bool,long> scene=delegate(bool start,long stamp){
                    if(!start){if(take!=null && end==0){end=stamp;finishAt=Stopwatch.GetTimestamp()+2*Stopwatch.Frequency;}return;}
                    if(take!=null && end==0 && Math.Abs(stamp-take.Start)<Stopwatch.Frequency)return;
                    if(take!=null){if(end==0)end=stamp;finish();}
                    if(!SoftwareOptions.Load().RecordReplay)return;
                    take=new AutoTake(stamp);finalGrades=null;
                    probedPath=null;speedProbe=null;observedSpeed=null;
                    if(latest.Path!=null && Math.Abs(stamp-latest.Stamp)<25*Stopwatch.Frequency)take.Path=latest.Path;
                    guard();
                    latest=new Opened();
                    string binding=activeBinding;
                    if(binding==null){Status("自动录制 · 缺少 spice2x 手台绑定");return;}
                    try{reader=new RecordingInputs(game,binding);reader.Start();Status("正在自动录制游戏手台");}
                    catch(Exception e){Status("自动录制 · "+e.Message);}
                };
                long providerStart=0,demoStart=0,demoEnd=0;
                bool confirmedPlay=false;
                Action readScenes=delegate{
                    tail.Read(delegate(bool start,long stamp){
                        if(start){demoStart=demoEnd=0;confirmedPlay=true;}
                        if(start && take!=null && end==0 && providerStart==take.Start && Math.Abs(stamp-take.Start)<25*Stopwatch.Frequency)return;
                        if(take==null || stamp>=take.Start-Stopwatch.Frequency)scene(start,stamp);
                    },delegate(bool entering,long stamp){
                        if(!entering){demoEnd=stamp;return;}
                        demoStart=stamp;demoEnd=long.MaxValue;
                        // The grade provider can load the attract chart before DEMO_GAME attaches.
                        if(take!=null && !confirmedPlay && end==0 && providerStart==take.Start){
                            if(reader!=null){reader.Dispose();reader=null;}
                            if(practiceGate!=null){practiceGate.ReleaseMutex();practiceGate.Dispose();practiceGate=null;}
                            take=null;latest=new Opened();providerStart=0;speedProbe=null;observedSpeed=null;
                            Status("自动录制已就绪 · 等待开局");
                        }
                    });
                    providerLog.ReadGradeEvents(delegate(string chart,long stamp){
                        if(chart==null){
                            if(take!=null && stamp>=take.Start)scene(false,stamp);
                            return;
                        }
                        if(demoStart!=0 && stamp>=demoStart-25*Stopwatch.Frequency && stamp<=demoEnd)return;
                        if(!chart.StartsWith("/data/music/",StringComparison.OrdinalIgnoreCase) || !chart.EndsWith(".vox",StringComparison.OrdinalIgnoreCase))return;
                        string file=Path.GetFullPath(Path.Combine(root,chart.Substring(1).Replace('/','\\')));
                        if(!file.StartsWith(Path.Combine(root,"data","music")+"\\",StringComparison.OrdinalIgnoreCase) || !File.Exists(file))return;
                        if(take==null || (end!=0 && stamp>end)){scene(true,stamp);confirmedPlay=false;}
                        if(take!=null && Math.Abs(stamp-take.Start)<25*Stopwatch.Frequency){
                            providerStart=take.Start;
                            // ETW takes precedence for a modded chart with the same virtual path.
                            if(take.Path==null)take.Path=file;
                        }
                    });
                };
                long nextOptionCheck=0;
                try{
                    do{
                        if(take==null && Stopwatch.GetTimestamp()>=nextOptionCheck){
                            if(!SoftwareOptions.Load().RecordReplay)break;
                            nextOptionCheck=Stopwatch.GetTimestamp()+2*Stopwatch.Frequency;
                        }
                        readFiles();readScenes();drain();
                        if(fixtureRoot==null && take!=null && take.Path!=null){
                            if(probedPath!=take.Path && end==0 && Stopwatch.GetTimestamp()-take.Start>10*Stopwatch.Frequency){
                                string path=take.Path;probedPath=path;observedSpeed=null;
                                speedProbe=Task.Run(()=>GameSpeed.Probe(game,path));
                            }
                            if(speedProbe!=null && speedProbe.IsCompleted && probedPath==take.Path){
                                observedSpeed=speedProbe.Result;speedProbe=null;
                                if(observedSpeed.HasValue)GameSpeed.Remember(root,observedSpeed.Value);
                            }
                        }
                        if(end!=0 && take!=null && take.Path!=null && finalGrades==null)
                            finalGrades=GameGrades.Read(game.Id,take.Path,take.Start,end);
                        if(finishAt!=0 && Stopwatch.GetTimestamp()>=finishAt)finish();
                        if(game.HasExited)break;
                    }while(!stop.WaitOne(take==null?350:120));
                }finally{
                    try{readFiles();readScenes();}finally{finish();}
                }
            }
        }
        public void Dispose(){stop.Set();if(thread.IsAlive)thread.Join();stop.Dispose();}
    }
}
