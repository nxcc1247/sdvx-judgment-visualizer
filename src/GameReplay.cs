using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Web.Script.Serialization;

namespace VoltexScope {
    // Prepare the connection before the song starts. Only the explicit start cue may write inputs.
    internal sealed class GameReplay {
        readonly Chart chart;
        readonly int port;
        readonly string password;
        readonly Func<bool> foreground;
        readonly bool waitForBoot;
        readonly Thread worker;
        readonly HashSet<string> buttonNames=new HashSet<string>(Chart.Lanes.Take(6));
        readonly HashSet<string> axisNames=new HashSet<string>();
        volatile bool stop,ready,done;
        long start;
        public string Status {get{return status;}}
        volatile string status="正在连接本机练习局…";
        public bool Done {get{return done;}}
        public bool Ready {get{return ready;}}
        public GameReplay(Chart chart,int port,string password,Func<bool> foreground,bool waitForBoot=false){
            this.chart=chart;this.port=port;this.password=password;this.foreground=foreground;this.waitForBoot=waitForBoot;
            for(int i=0;i<2;i++){
                int side=i;var states=chart.KnobTrace.Select(k=>side==0?k.State.Left:k.State.Right).ToArray();
                if(states.Any(k=>k.Position.HasValue))axisNames.Add(Chart.Lanes[6+i]);
                if(states.Any(k=>k.Known && !k.Position.HasValue)){
                    buttonNames.Add(Chart.Lanes[6+i]+" Left");buttonNames.Add(Chart.Lanes[6+i]+" Right");
                }
            }
            worker=new Thread(Run){IsBackground=true,Name="SDVX practice replay"};
        }
        public void Prepare(){worker.Start();}
        public void Cue(long stamp){if(ready && !stop && foreground())Interlocked.CompareExchange(ref start,stamp,0);}
        public void Cancel(){stop=true;}
        public void Wait(){worker.Join();}
        sealed class Link : IDisposable {
            readonly TcpClient client=new TcpClient(AddressFamily.InterNetwork);
            readonly SpiceCipher cipher; readonly JavaScriptSerializer json=new JavaScriptSerializer();
            int id;
            public Link(int port,string password){
                try{client.ReceiveTimeout=600;client.SendTimeout=600;client.NoDelay=true;client.Connect(IPAddress.Loopback,port);}
                catch{client.Close();throw;}
                if(password.Length>0)cipher=new SpiceCipher(password);
            }
            public IList Call(string module,string function,object[] args){
                var rows=SpiceReader.Request(client.GetStream(),cipher,json,ref id,module,function,args);
                if(rows==null)throw new IOException(module+"."+function+" 未被接受。");return rows;
            }
            public void Dispose(){client.Close();}
        }
        static object[] Names(IEnumerable<string> names){return names.Select(n=>(object)new object[]{n}).ToArray();}
        static void CheckAvailable(Link link,string module,HashSet<string> needed){
            if(needed.Count==0)return;
            var available=new HashSet<string>();
            foreach(IList row in link.Call(module,"read",null)){
                if(row.Count<3 || !needed.Contains(row[0] as string))continue;
                if(true.Equals(row[2]))throw new IOException("已有程序在控制 "+row[0]+"。");
                available.Add((string)row[0]);
            }
            if(!available.SetEquals(needed))throw new IOException("此端口未提供该回放所需的 SDVX 输入。");
        }
        static void CheckOffline(Link link){
            var info=link.Call("info","launcher",null);
            var launcher=info.Count==1?info[0] as IDictionary:null;
            var args=launcher==null?null:launcher["args"] as IList;
            if(args==null || !args.Cast<object>().Any(a=>string.Equals(a as string,"-ea",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("当前游戏未以 -ea 离线模式启动。退出后再次点回放，可自动打开离线练习局。");
        }
        void Run(){
            Link link=null;bool touched=false;
            try{
                if(chart.Keys.Count==0)throw new IOException("这份回放缺少原始按键时间线。");
                var boot=Stopwatch.StartNew();
                while(!stop){
                    try{link=new Link(port,password);CheckOffline(link);CheckAvailable(link,"buttons",buttonNames);CheckAvailable(link,"analogs",axisNames);break;}
                    catch(Exception){if(link!=null){link.Dispose();link=null;}if(!waitForBoot || boot.Elapsed.TotalSeconds>45)throw;
                        status="等待离线游戏启动…";Thread.Sleep(180);}
                }
                if(stop){status="已取消游戏回放。";return;}
                status="已就绪 · 离线同谱曲首按 F8，F9 停止";ready=true;
                while(!stop && Interlocked.Read(ref start)==0)Thread.Sleep(2);
                if(stop){status="已取消游戏回放。";return;}
                ready=false;touched=true;status="正在向离线游戏回放 · F9 停止";
                int ki=0,ai=0;var buttons=new Dictionary<string,double>();var axes=new Dictionary<string,double>();
                foreach(var n in buttonNames)buttons[n]=0;
                double first=Math.Min(0,chart.Keys[0].Time);
                if(chart.KnobTrace.Count>0)first=Math.Min(first,chart.KnobTrace[0].Time);
                var oldButtons=new Dictionary<string,double>();var oldAxes=new Dictionary<string,double>();
                while(!stop){
                    double key=ki<chart.Keys.Count?chart.Keys[ki].Time:double.PositiveInfinity;
                    double axis=ai<chart.KnobTrace.Count?chart.KnobTrace[ai].Time:double.PositiveInfinity;
                    double next=Math.Min(key,axis);
                    if(double.IsInfinity(next))next=chart.EndOfTake;
                    if(!foreground()){status="已离开游戏窗口，回放已停止。";return;}
                    double left=next-first-(Stopwatch.GetTimestamp()-Interlocked.Read(ref start))/(double)Stopwatch.Frequency;
                    if(left>.001){Thread.Sleep(Math.Max(1,(int)Math.Min(8,left*1000-0.5)));continue;}
                    if(ki==chart.Keys.Count && ai==chart.KnobTrace.Count)break;
                    if(key==next){
                        var k=chart.Keys[ki++];for(int lane=0;lane<6;lane++)buttons[Chart.Lanes[lane]]=(k.Mask>>lane)&1;
                    }
                    if(axis==next){
                        var k=chart.KnobTrace[ai++].State;
                        SetKnob("VOL-L",k.Left,buttons,axes);SetKnob("VOL-R",k.Right,buttons,axes);
                    }
                    WriteChanges(link,"buttons",buttons,oldButtons);WriteChanges(link,"analogs",axes,oldAxes);
                }
                status=stop?"已停止游戏回放。":"本局输入回放完毕。";
            }catch(Exception e){status="游戏回放中止 · "+e.Message;}
            finally{
                ready=false;
                if(touched){
                    try{Reset(link);}catch{
                        try{using(var retry=new Link(port,password))Reset(retry);}
                        catch{status="连接中断，无法确认手台控制已释放。请重启该离线练习局。";}
                    }
                }
                if(link!=null)link.Dispose();done=true;
            }
        }
        void SetKnob(string name,KnobState k,Dictionary<string,double> buttons,Dictionary<string,double> axes){
            if(k.Position.HasValue)axes[name]=k.Position.Value;
            if(buttonNames.Contains(name+" Left")){
                buttons[name+" Left"]=!k.Position.HasValue && k.Direction<0?1:0;
                buttons[name+" Right"]=!k.Position.HasValue && k.Direction>0?1:0;
            }
        }
        static void WriteChanges(Link link,string module,Dictionary<string,double> values,Dictionary<string,double> previous){
            var changes=new List<object>();
            foreach(var item in values){
                double old;if(previous.TryGetValue(item.Key,out old) && old==item.Value)continue;
                changes.Add(new object[]{item.Key,item.Value});previous[item.Key]=item.Value;
            }
            if(changes.Count>0)link.Call(module,"write",changes.ToArray());
        }
        void Reset(Link link){
            try{link.Call("buttons","write_reset",Names(buttonNames));}
            finally{if(axisNames.Count>0)link.Call("analogs","write_reset",Names(axisNames));}
        }
    }
}
