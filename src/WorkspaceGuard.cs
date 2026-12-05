using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml;
using NAudio.CoreAudioApi;

namespace VoltexScope {
    internal sealed class GameMute : IDisposable {
        // Windows remembers session mute across process restarts. Record ownership by
        // endpoint/application session ID; the instance ID changes when spice2x restarts.
        static readonly string journal=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoltexStudio","MutedSessions");
        static string Marker(AudioSessionControl s){
            using(var sha=System.Security.Cryptography.SHA256.Create())
                return Path.Combine(journal,BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(s.GetSessionIdentifier))).Replace("-","")+".mute");
        }
        static bool DropMute(AudioSessionControl s,bool keepForNextGame=false){
            string file=Marker(s);
            if(!File.Exists(file))return false;
            var volume=s.SimpleAudioVolume;
            if(volume.Mute)volume.Mute=false;
            if(!keepForNextGame && s.State!=NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired && !volume.Mute)File.Delete(file);
            return true;
        }
        internal static void Recover(int pid){
            if(!Directory.Exists(journal) || Directory.GetFiles(journal,"*.mute").Length==0)return;
            using(var gate=new Mutex(false,WorkspaceGuard.OwnerMutex)){
                try{if(!gate.WaitOne(0))return;}catch(AbandonedMutexException){}
                try{using(var devices=new MMDeviceEnumerator())
                    foreach(var device in devices.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))using(device){
                        var sessions=device.AudioSessionManager.Sessions;
                        for(int i=0;i<sessions.Count;i++)using(var s=sessions[i])
                            if(s.GetProcessID==pid)DropMute(s);
                    }
                }finally{gate.ReleaseMutex();}
            }
        }
        readonly Dictionary<string,AudioSessionControl> changed=new Dictionary<string,AudioSessionControl>();
        public bool Apply(int pid){
            bool found=false;
            using(var devices=new MMDeviceEnumerator()){
                foreach(var endpoint in devices.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))using(endpoint){
                    try{
                        var sessions=endpoint.AudioSessionManager.Sessions;
                        for(int i=0;i<sessions.Count;i++){
                            AudioSessionControl session=sessions[i];
                            try{
                                if(session.GetProcessID!=pid)continue;
                                found=true;string key=session.GetSessionInstanceIdentifier;
                                if(changed.ContainsKey(key))continue;
                                string file=Marker(session);
                                if(!session.SimpleAudioVolume.Mute){
                                    Directory.CreateDirectory(journal);
                                    File.WriteAllBytes(file,new byte[0]);
                                    session.SimpleAudioVolume.Mute=true;
                                }else if(!File.Exists(file))continue;
                                changed.Add(key,session);session=null;
                            }finally{if(session!=null)session.Dispose();}
                        }
                    }catch(COMException){}
                }
            }
            return found;
        }
        public void Dispose(){Release(false);}
        internal void Release(bool gameExited){
            foreach(var session in changed.Values)try{DropMute(session,gameExited);}catch(COMException){}catch(IOException){}catch(UnauthorizedAccessException){}finally{session.Dispose();}
            changed.Clear();
        }
    }
    internal sealed class LocalGameApi {
        readonly int port,pid;readonly string password;
        public LocalGameApi(Process game):this(game,ControllerBindings.FindForGame(game,GameRecorder.GameRoot(game))){}
        internal LocalGameApi(Process game,string path){
            pid=game.Id;
            if(path==null)throw new IOException("未找到 spice2x 配置");
            var xml=new XmlDocument{XmlResolver=null};
            using(var reader=XmlReader.Create(path,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}))xml.Load(reader);
            var options=xml.SelectSingleNode("//game[@name='Sound Voltex']/options");if(options==null)throw new IOException("缺少游戏配置");
            Func<string,string> option=name=>{var node=options.SelectSingleNode("option[@name='"+name+"']/@value");return node==null?"":node.Value;};
            if(!int.TryParse(option("api"),out port) || port<1 || port>65535)throw new IOException("需启用游戏联动");
            password=option("apipass");
        }
        [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table,ref int size,bool sort,int family,int tableClass,uint reserved);
        internal bool GameOwnsPort(){
            // MIB_TCPTABLE_OWNER_PID, IPv4 listeners. Avoid sending a command to a different running cabinet.
            int size=0;GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,3,0);
            if(size<4)return false;
            IntPtr table=Marshal.AllocHGlobal(size);
            try{
                if(GetExtendedTcpTable(table,ref size,false,2,3,0)!=0)return false;
                int count=Marshal.ReadInt32(table);
                for(int i=0;i<count;i++){
                    int row=4+i*24;
                    if(Marshal.ReadInt32(table,row+20)==pid && (Marshal.ReadByte(table,row+8)*256+Marshal.ReadByte(table,row+9))==port)return true;
                }
                return false;
            }finally{Marshal.FreeHGlobal(table);}
        }
        public SpiceCipher Cipher(){return password.Length==0?null:new SpiceCipher(password);}
        public TcpClient Open(int timeout){
            if(!GameOwnsPort())throw new IOException("本机游戏尚未开启配置的接口");
            var client=new TcpClient(AddressFamily.InterNetwork){NoDelay=true,SendTimeout=timeout,ReceiveTimeout=timeout};
            try{client.Connect(IPAddress.Loopback,port);return client;}catch{client.Close();throw;}
        }
    }
    internal sealed class ControllerLock {
        readonly LocalGameApi api;
        readonly Dictionary<string,object[][]> held=new Dictionary<string,object[][]>();
        public bool Pending {get{return held.Count!=0;}}
        static readonly HashSet<string> buttons=new HashSet<string>{"Start","BT-A","BT-B","BT-C","BT-D","FX-L","FX-R","VOL-L Left","VOL-L Right","VOL-R Left","VOL-R Right"};
        public ControllerLock(Process game){api=new LocalGameApi(game);}
        public void Set(bool enable){
            using(var client=api.Open(650)){
                var stream=client.GetStream();int id=0;var json=new JavaScriptSerializer();
                var cipher=api.Cipher();
                Func<string,string,object[],IList> call=(m,f,args)=>{
                    var data=SpiceReader.Request(stream,cipher,json,ref id,m,f,args);
                    if(data==null)throw new IOException("游戏未接受手台控制");return data;
                };
                if(enable){
                    // Keep ownership only for writes actually attempted, including a lost response.
                    var snapshot=new Dictionary<string,object[][]>();
                    foreach(string module in new[]{"buttons","analogs"}){
                        if(held.ContainsKey(module)){snapshot.Add(module,held[module]);continue;}
                        var rows=call(module,"read",new object[0]).Cast<IList>().Where(r=>r.Count>=3 &&
                            (module=="buttons"?buttons.Contains((string)r[0]):r[0].Equals("VOL-L") || r[0].Equals("VOL-R"))).ToArray();
                        if(module=="buttons" && !new[]{"Start","BT-A","BT-B","BT-C","BT-D","FX-L","FX-R"}.All(b=>rows.Any(r=>b.Equals(r[0]))) ||
                           module=="analogs" && rows.Length!=2)throw new IOException("当前接口不是兼容的 SDVX 手台");
                        snapshot[module]=rows.Select(r=>new object[]{r[0],r[1],r[2]}).ToArray();
                    }
                    foreach(var group in snapshot){
                        held[group.Key]=group.Value;
                        call(group.Key,"write",group.Value.Select(r=>(object)new object[]{r[0],group.Key=="buttons"?(object)false:r[1]}).ToArray());
                    }
                }else foreach(var group in held.ToArray()){
                    var previous=group.Value.Where(r=>Convert.ToBoolean(r[2])).Select(r=>(object)new object[]{r[0],r[1]}).ToArray();
                    var release=group.Value.Where(r=>!Convert.ToBoolean(r[2])).Select(r=>(object)new object[]{r[0]}).ToArray();
                    if(previous.Length!=0)call(group.Key,"write",previous);
                    if(release.Length!=0)call(group.Key,"write_reset",release);
                    held.Remove(group.Key);
                }
            }
        }
    }
    internal sealed class WorkspaceGuard : IDisposable {
        internal const int Input=1,Audio=2,VisibleWindow=8;
        internal const string OwnerMutex=@"Local\VoltexStudio.GameGuardOwner";
        static string Name(int pid){return @"Local\VoltexStudio.Guard2."+pid;}
        readonly MemoryMappedFile map;readonly MemoryMappedViewAccessor view;readonly EventWaitHandle wake;
        readonly int parent=Process.GetCurrentProcess().Id;
        readonly System.Windows.Forms.Timer watch=new System.Windows.Forms.Timer{Interval=500};
        System.Threading.Tasks.Task<int> probe;
        Process helper;
        int state; long nextProbe;
        static bool HasFocus(int pid){int active;GetWindowThreadProcessId(GameWorkspace.GetForegroundWindow(),out active);return active==pid;}
        readonly int nativeGame;
        internal WorkspaceGuard(int nativeGame=0){
            this.nativeGame=nativeGame;
            int pid=Process.GetCurrentProcess().Id;string name=Name(pid);
            map=MemoryMappedFile.CreateNew(name,16);view=map.CreateViewAccessor();
            wake=new EventWaitHandle(false,EventResetMode.AutoReset,name+".changed");
            watch.Tick+=delegate{CheckGame();};
        }
        // The UI stays usable for offline replay. Resolve a real local SDVX off the UI thread
        // before starting its guard, including when the game is launched after the workbench.
        void CheckGame(){
            if(helper!=null){
                if(!helper.HasExited)return;
                helper.Dispose();helper=null;view.Write(4,0);
            }
            if(!watch.Enabled || !HasFocus(nativeGame==0?parent:nativeGame))return;
            if(probe==null){
                if(Stopwatch.GetTimestamp()<nextProbe)return;
                nextProbe=Stopwatch.GetTimestamp()+Stopwatch.Frequency;
                probe=System.Threading.Tasks.Task.Run(delegate{using(var g=GameRecorder.FindGame())return g==null?0:g.Id;});
            }
            if(!probe.IsCompleted)return;
            var finished=probe;probe=null;
            if(finished.IsFaulted){var ignored=finished.Exception;return;}
            if(finished.Result==0 || (nativeGame!=0 && finished.Result!=nativeGame))return;
            view.Write(8,finished.Result);
            helper=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--workspace-guard "+parent){UseShellExecute=false,CreateNoWindow=true});
        }
        internal void Update(int flags){
            if(flags==state)return;
            state=flags;view.Write(0,nativeGame!=0 && flags>0?flags|32:flags);wake.Set();
            watch.Enabled=flags>=0 && (flags&VisibleWindow)!=0 && (flags&(Audio|Input))!=0;
            if(watch.Enabled)CheckGame();
        }
        internal void FocusChanged(){wake.Set();if(watch.Enabled)CheckGame();}
        internal string Status(int options){
            int status=view.ReadInt32(4);if((status&16)==0)return "";
            return ((options&Input)==0?"手台正常":(status&Input)!=0?"手台已锁":"手台未锁 · 检查游戏联动")+
                "   "+((options&Audio)==0?"游戏原音":(status&Audio)!=0?"游戏已静音":"等待游戏音频");
        }
        public void Dispose(){
            Update(-1);
            watch.Dispose();
            try{if(helper!=null)helper.WaitForExit(1200);}finally{if(helper!=null)helper.Dispose();wake.Dispose();view.Dispose();map.Dispose();}
        }
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        internal static void Run(int parent){
            try{
                using(var owner=Process.GetProcessById(parent))
                using(var map=MemoryMappedFile.OpenExisting(Name(parent)))
                using(var view=map.CreateViewAccessor())
                using(var wake=EventWaitHandle.OpenExisting(Name(parent)+".changed"))
                using(var mutex=new Mutex(false,OwnerMutex))
                using(var mute=new GameMute())
                using(var game=GameRecorder.FindGame()){
                    if(game==null || game.Id!=view.ReadInt32(8))return;
                    ControllerLock controls=null;bool acquired=false,locked=false,muted=false;
                    long nextAudio=0,nextInput=0;
                    try{while(true){
                        if(game.HasExited)break;
                        int flags=view.ReadInt32(0);bool closed=owner.HasExited || flags<0;
                        if(closed)flags=0;
                        bool inside=(flags&VisibleWindow)!=0 && HasFocus((flags&32)!=0?game.Id:parent);
                        int want=inside?flags&(Input|Audio):0;
                        if(want!=0 && !acquired)try{acquired=mutex.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
                        long now=Stopwatch.GetTimestamp(),hz=Stopwatch.Frequency;
                        bool useInputs=acquired && (want&Input)!=0;
                        if(useInputs && !locked && now>=nextInput){
                            try{
                                if(controls==null)controls=new ControllerLock(game);
                                controls.Set(true);locked=true;
                            }catch(Exception){nextInput=now+hz*2;}
                        }
                        if(!useInputs && controls!=null && controls.Pending){
                            try{controls.Set(false);controls=null;locked=false;nextInput=0;}
                            catch(Exception){locked=false;}
                        }
                        if(acquired && (want&Audio)!=0){
                            if(now>=nextAudio){try{muted=mute.Apply(game.Id);}catch(COMException){muted=false;}catch(IOException){muted=false;}catch(UnauthorizedAccessException){muted=false;}nextAudio=now+hz*2;}
                        }else if(nextAudio!=0){mute.Dispose();nextAudio=0;muted=false;}
                        view.Write(4,(inside?16:0)|(locked?Input:0)|(muted?Audio:0));
                        if(want==0 && acquired && (controls==null || !controls.Pending)){mutex.ReleaseMutex();acquired=false;}
                        if(closed && !acquired)break;
                        wake.WaitOne(closed?900:200);
                    }}finally{
                        if(acquired){
                            try{if(!game.HasExited && controls!=null && controls.Pending)controls.Set(false);}catch(Exception){}
                            mute.Release(game.HasExited);mutex.ReleaseMutex();
                        }
                    }
                }
            }catch(ArgumentException){}catch(FileNotFoundException){}catch(WaitHandleCannotBeOpenedException){}
        }
    }
}
