using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;
using Microsoft.Win32.SafeHandles;

namespace VoltexScope {
    internal sealed class ControllerBindings {
        public string Device;
        public readonly int[] Buttons=Enumerable.Repeat(-1,10).ToArray();
        public readonly bool[] ButtonInverted=new bool[10];
        public readonly int[] Axes={-1,-1};
        public readonly bool[] Inverted=new bool[2];
        static readonly string[] Names={"BT-A","BT-B","BT-C","BT-D","FX-L","FX-R","VOL-L Left","VOL-L Right","VOL-R Left","VOL-R Right"};
        internal static string BindingMap(string root){
            string key=Path.GetFullPath(root).TrimEnd('\\','/').ToUpperInvariant();
            using(var sha=System.Security.Cryptography.SHA256.Create())
                return Path.Combine(LocalTakes.Root,"Bindings",BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","")+".txt");
        }
        static string SavedPath(string file){
            try{return File.Exists(file)?File.ReadAllText(file).Trim():null;}catch(IOException){}catch(UnauthorizedAccessException){}return null;
        }
        public static string FindFile(string root=null){
            root=root??Library.DefaultRoot();
            if(!string.IsNullOrEmpty(root)){
                root=Path.GetFullPath(root);
                string saved=SavedPath(BindingMap(root));
                if(File.Exists(saved))return saved;
                string legacy=SavedPath(Path.Combine(LocalTakes.Root,"bindings-path.txt"));
                if(File.Exists(legacy) && Path.GetFullPath(legacy).StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return legacy;
                foreach(string rel in new[]{@"lazy\spicetools.xml","spicetools.xml"}){
                    string file=Path.Combine(root,rel);if(File.Exists(file))return file;
                }
            }
            string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return new[]{Path.Combine(roaming,"spice2x","spicetools.xml"),Path.Combine(roaming,"spicetools.xml")}.FirstOrDefault(File.Exists);
        }
        internal static string LauncherConfig(TextReader reader,string home){
            bool arguments=false,nextPath=false;string line;
            for(int i=0;i<512 && (line=reader.ReadLine())!=null;i++){
                if(!arguments){arguments=line.EndsWith("launcher: arguments:",StringComparison.Ordinal);continue;}
                line=line.Trim();if(line.StartsWith("[",StringComparison.Ordinal))break;
                string value;
                if(nextPath)value=line;
                else if(line=="-cfgpath"){nextPath=true;continue;}
                else if(line.StartsWith("-cfgpath ",StringComparison.OrdinalIgnoreCase) || line.StartsWith("-cfgpath=",StringComparison.OrdinalIgnoreCase))
                    value=line.Substring(9);
                else continue;
                value=value.Trim().Trim('"');return value.Length==0?null:Path.GetFullPath(Path.Combine(home,value));
            }
            return null;
        }
        internal static string FindForGame(Process game,string root){
            try{
                string home=Path.GetDirectoryName(game.MainModule.FileName);
                string log=GameRecorder.ResolveLogPath(home,root,"log.txt");
                if(File.GetLastWriteTime(log)>=game.StartTime.AddSeconds(-2)){
                    using(var stream=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    using(var reader=new StreamReader(stream)){
                        string specified=LauncherConfig(reader,Path.GetDirectoryName(log));
                        if(specified!=null)return File.Exists(specified)?specified:null;
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(Win32Exception){}catch(InvalidOperationException){}catch(ArgumentException){}
            return FindFile(root);
        }
        public static ControllerBindings[] Load(string file){
            var doc=new XmlDocument{XmlResolver=null};
            using(var reader=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}))doc.Load(reader);
            var game=doc.SelectSingleNode("//game[@name='Sound Voltex']");
            if(game==null)throw new FormatException("所选文件没有 Sound Voltex 绑定。");
            var devices=new Dictionary<string,ControllerBindings>(StringComparer.OrdinalIgnoreCase);
            foreach(XmlElement e in game.SelectNodes("buttons/button|analogs/analog")){
                string path=e.GetAttribute("devid");
                if(!path.StartsWith(@"\\?\HID#",StringComparison.OrdinalIgnoreCase))continue;
                string name=e.GetAttribute("name");int index;
                bool axis=e.Name=="analog";
                int slot=axis?Array.IndexOf(Chart.Lanes,name)-6:Array.IndexOf(Names,name);
                if(slot<0 || !int.TryParse(e.GetAttribute(axis?"index":"vkey"),out index) || index<0)continue;
                if(!axis && (index==255 || (e.HasAttribute("analogtype") && e.GetAttribute("analogtype")!="0")))continue;
                ControllerBindings b;
                if(!devices.TryGetValue(path,out b)){b=new ControllerBindings{Device=path};devices.Add(path,b);}
                bool invert=e.GetAttribute("invert").Equals("true",StringComparison.OrdinalIgnoreCase);
                if(axis){b.Axes[slot]=index;b.Inverted[slot]=invert;}
                else{b.Buttons[slot]=index;b.ButtonInverted[slot]=invert;}
            }
            if(Enumerable.Range(0,6).Any(lane=>!devices.Values.Any(b=>b.Buttons[lane]>=0)))
                throw new FormatException("配置未包含六个手台 HID 按钮。请选用游戏实际使用的 spicetools.xml，或连接 spice2x。");
            return devices.Values.ToArray();
        }
        internal bool HasKnob(int side){return Axes[side]>=0 || Buttons[6+2*side]>=0 || Buttons[7+2*side]>=0;}
        internal static string CheckInputs(Process game,string path){
            if(path==null)return "未找到当前游戏的手台配置";
            try{
                var groups=Load(path);var online=new List<ControllerBindings>();
                foreach(var d in groups)using(var h=Hid.CreateFile(d.Device,0x80000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero)){
                    if(!h.IsInvalid)online.Add(d);
                }
                bool keys=Enumerable.Range(0,6).All(i=>online.Any(d=>d.Buttons[i]>=0));
                if(!keys && online.Count==0){
                    try{var api=new LocalGameApi(game,path);if(api.GameOwnsPort())return "手台将通过本机 SpiceAPI 读取";}
                    catch(IOException){}catch(XmlException){}catch(UnauthorizedAccessException){}
                }
                return "六键"+(keys?"可读":"未就绪")+" / 左旋钮"+(online.Any(d=>d.HasKnob(0))?"已绑定":"未就绪")+
                    " / 右旋钮"+(online.Any(d=>d.HasKnob(1))?"已绑定":"未就绪");
            }catch(Exception e){
                try{var api=new LocalGameApi(game,path);if(api.GameOwnsPort())return "手台将通过本机 SpiceAPI 读取";}catch(IOException){}catch(XmlException){}catch(UnauthorizedAccessException){}
                return e.Message;
            }
        }
        public string Summary {
            get{return "BT "+string.Join("/",Buttons.Take(4))+"　FX "+string.Join("/",Buttons.Skip(4).Take(2))+
                "　VOL "+string.Join("/",Axes.Select(i=>i<0?"—":i.ToString()));}
        }
        public int ReadButtons(int bits,byte report,List<Hid.Capability> buttons,Dictionary<ushort,uint> values){
            for(int lane=0;lane<Buttons.Length;lane++){
                int slot=Buttons[lane];
                if(slot<0 || buttons[slot].Report!=report)continue;
                uint value;
                bool pressed=values.TryGetValue(buttons[slot].DataIndex,out value) && (value&255)!=0;
                if(pressed!=ButtonInverted[lane])bits|=1<<lane;else bits&=~(1<<lane);
            }
            return bits;
        }
    }

    internal sealed class RecordingInputs : IInputReader {
        ControllerReader hid;
        SpiceReader api;
        readonly LocalGameApi endpoint;
        readonly bool missingLeft,missingRight;
        internal RecordingInputs(Process game,string file){
            try{endpoint=new LocalGameApi(game,file);}catch(IOException){}catch(XmlException){}catch(UnauthorizedAccessException){}
            try{
                var devices=ControllerBindings.Load(file);
                missingLeft=!devices.Any(d=>d.HasKnob(0));missingRight=!devices.Any(d=>d.HasKnob(1));
                hid=new ControllerReader(devices);
            }catch(FormatException){if(endpoint==null)throw;}
        }
        public void Start(){if(hid!=null)hid.Start();else StartApi();}
        void StartApi(){api=new SpiceReader(endpoint);api.Start();}
        public string Status {get{return hid==null?api.Status:hid.Status+(api==null?"":" · "+api.Status);}}
        public Sample[] Drain(){
            if(hid==null)return api.Drain();
            if(api==null && endpoint!=null && (hid.NeedsFallback || missingLeft || missingRight))StartApi();
            var direct=hid.Drain();
            if(api==null)return direct;
            var backup=api.Drain();
            int first=Array.FindIndex(backup,s=>s.Mask>=0 && (hid.NeedsFallback ||
                ((!missingLeft || s.Knobs.Left.Known) && (!missingRight || s.Knobs.Right.Known))));
            if(first<0)return direct;
            // Keep HID edges predating the first usable API snapshot. The baseline
            // at the switch prevents a held button from becoming a new strike.
            hid.Dispose();hid=null;backup[first].Baseline=true;
            return direct.Where(s=>s.Stamp<backup[first].Stamp).Concat(backup.Skip(first)).ToArray();
        }
        public void Dispose(){if(hid!=null)hid.Dispose();if(api!=null)api.Dispose();}
    }

    internal static class Hid {
        internal const int Success=0x110000;
        [StructLayout(LayoutKind.Explicit,Size=72)]
        internal struct Capability {
            [FieldOffset(2)] public byte Report;
            [FieldOffset(12)] public byte Range;
            [FieldOffset(18)] public ushort Bits;
            [FieldOffset(40)] public int Minimum;
            [FieldOffset(44)] public int Maximum;
            [FieldOffset(56)] public ushort Usage;
            [FieldOffset(58)] public ushort LastUsage;
            [FieldOffset(68)] public ushort DataIndex;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Data {public ushort Index,Reserved;public uint Value;}
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        internal static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
        [DllImport("kernel32.dll")] internal static extern bool CancelIoEx(SafeFileHandle file,IntPtr operation);
        [DllImport("hid.dll")] internal static extern bool HidD_GetPreparsedData(SafeFileHandle file,out IntPtr descriptor);
        [DllImport("hid.dll")] internal static extern bool HidD_FreePreparsedData(IntPtr descriptor);
        [DllImport("hid.dll",CharSet=CharSet.Unicode)] internal static extern bool HidD_GetProductString(SafeFileHandle file,StringBuilder value,int bytes);
        [DllImport("hid.dll")] internal static extern int HidP_GetCaps(IntPtr descriptor,[Out]ushort[] caps);
        [DllImport("hid.dll")] internal static extern int HidP_GetButtonCaps(int type,[Out]Capability[] caps,ref ushort count,IntPtr descriptor);
        [DllImport("hid.dll")] internal static extern int HidP_GetValueCaps(int type,[Out]Capability[] caps,ref ushort count,IntPtr descriptor);
        [DllImport("hid.dll")] internal static extern uint HidP_MaxDataListLength(int type,IntPtr descriptor);
        [DllImport("hid.dll")] internal static extern int HidP_GetData(int type,[Out]Data[] items,ref uint count,IntPtr descriptor,byte[] report,int length);
    }

    // A report only changes controls owned by its device. Merge under one lock so edges
    // from two HID threads enter the replay in timestamp order.
    internal sealed class ControllerMixer {
        readonly ControllerBindings[] devices;
        readonly int[] buttons;
        readonly float?[,] positions;
        readonly bool[] online;
        readonly KnobMotion[] motion={new KnobMotion(),new KnobMotion()};
        readonly InputQueue queue=new InputQueue();
        int previous=-1;
        Knobs previousKnobs;
        internal ControllerMixer(ControllerBindings[] devices){
            this.devices=devices;buttons=new int[devices.Length];positions=new float?[devices.Length,2];online=new bool[devices.Length];
        }
        internal Sample[] Drain(){return queue.Drain();}
        internal void Report(int device,int bits,float? left,float? right,bool first,bool connected=true){
            lock(buttons){
                if(!connected && !online[device])return;
                online[device]=connected;buttons[device]=bits;positions[device,0]=left;positions[device,1]=right;
                long stamp=Stopwatch.GetTimestamp();
                if(!connected && !online.Any(v=>v)){
                    queue.Push(-1,true,new Knobs(),stamp);previous=-1;previousKnobs=new Knobs();
                    motion[0]=new KnobMotion();motion[1]=new KnobMotion();return;
                }
                int combined=0;float? l=null,r=null;bool dl=false,dr=false;
                for(int i=0;i<buttons.Length;i++)if(online[i]){
                    combined|=buttons[i];l=l??positions[i,0];r=r??positions[i,1];
                    dl|=devices[i].Buttons[6]>=0 || devices[i].Buttons[7]>=0;
                    dr|=devices[i].Buttons[8]>=0 || devices[i].Buttons[9]>=0;
                }
                var knobs=new Knobs{
                    Left=motion[0].Read(l,((combined>>7)&1)-((combined>>6)&1),dl,stamp),
                    Right=motion[1].Read(r,((combined>>9)&1)-((combined>>8)&1),dr,stamp)};
                int mask=combined&63;
                if(mask!=previous || !knobs.Same(previousKnobs))
                    queue.Push(mask,previous<0 || (first && mask!=previous),knobs,stamp);
                previous=mask;previousKnobs=knobs;
            }
        }
    }

    internal sealed class ControllerReader : IInputReader {
        readonly ControllerBindings[] devices;
        readonly ControllerMixer mixer;
        readonly string[] errors;
        readonly bool[] connected;
        volatile bool stopped;
        public ControllerReader(ControllerBindings[] devices){
            this.devices=devices;mixer=new ControllerMixer(devices);errors=new string[devices.Length];connected=new bool[devices.Length];
        }
        internal bool NeedsFallback {get{lock(errors)return errors.Any(e=>e!=null);}}
        public string Status {get{lock(errors){
            string error=Array.Find(errors,e=>e!=null);
            bool keys=Enumerable.Range(0,6).All(lane=>devices.Where((d,i)=>connected[i]).Any(d=>d.Buttons[lane]>=0));
            Func<int,bool> knob=side=>devices.Where((d,i)=>connected[i]).Any(d=>d.HasKnob(side));
            return "六键"+(keys?"就绪":"未就绪")+" / 左旋钮"+(knob(0)?"就绪":"未就绪")+" / 右旋钮"+(knob(1)?"就绪":"未就绪")+(error==null?"":" · "+error);
        }}}
        public void Start(){for(int i=0;i<devices.Length;i++){int device=i;new Thread(()=>Run(device)){IsBackground=true,Name="SDVX HID input"}.Start();}}
        public Sample[] Drain(){return mixer.Drain();}
        public void Dispose(){stopped=true;}
        void Run(int device){
            var bindings=devices[device];
            while(!stopped){
                try{
                    using(var file=Hid.CreateFile(bindings.Device,0x80000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero)){
                        if(file.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
                        IntPtr descriptor;
                        if(!Hid.HidD_GetPreparsedData(file,out descriptor))throw new IOException("无法读取 HID 描述符。");
                        try{ReadDevice(file,descriptor,device,bindings);}finally{Hid.HidD_FreePreparsedData(descriptor);}
                    }
                }catch(Exception e){
                    if(stopped)return;
                    lock(errors){connected[device]=false;errors[device]=e is Win32Exception?"请检查设备连接":e.Message;}
                    mixer.Report(device,0,null,null,true,false);
                }
                for(int i=0;i<12 && !stopped;i++)Thread.Sleep(100);
            }
        }
        void ReadDevice(SafeFileHandle file,IntPtr descriptor,int device,ControllerBindings bindings){
            var caps=new ushort[32];
            if(Hid.HidP_GetCaps(descriptor,caps)!=Hid.Success || caps[2]==0)throw new IOException("HID 输入报告无效。");
            ushort buttonCount=caps[23],axisCount=caps[24];
            var buttonCaps=new Hid.Capability[buttonCount];var axes=new Hid.Capability[axisCount];
            if((buttonCount>0 && Hid.HidP_GetButtonCaps(0,buttonCaps,ref buttonCount,descriptor)!=Hid.Success) ||
                (axisCount>0 && Hid.HidP_GetValueCaps(0,axes,ref axisCount,descriptor)!=Hid.Success))
                throw new IOException("无法读取手台按钮或轴描述。");
            var buttons=new List<Hid.Capability>();
            foreach(var cap in buttonCaps){
                int length=cap.Range==0?1:cap.LastUsage-cap.Usage+1;
                for(int i=0;i<length;i++){var item=cap;item.DataIndex=(ushort)(cap.DataIndex+i);buttons.Add(item);}
            }
            if(bindings.Buttons.Any(i=>i>=buttons.Count) || bindings.Axes.Any(i=>i>=axes.Length))
                throw new IOException("设备描述与绑定槽号不符，请核对 spice2x 配置。");
            var raw=new Hid.Data[Hid.HidP_MaxDataListLength(0,descriptor)];
            var values=new Dictionary<ushort,uint>();
            byte[] report=new byte[caps[2]];
            int bits=0,previous=-1;
            var pos=new float?[2];
            lock(errors){connected[device]=true;errors[device]=null;}
            long opened=Stopwatch.GetTimestamp();
            using(var stream=new FileStream(file,FileAccess.Read,report.Length,true)){
                IAsyncResult read=null;
                try{
                    while(!stopped){
                        if(read==null)read=stream.BeginRead(report,0,report.Length,null,null);
                        bool ready=read.AsyncWaitHandle.WaitOne(18);
                        if(ready){
                            var completed=read;read=null;
                            int len;
                            using(completed.AsyncWaitHandle)len=stream.EndRead(completed);
                            if(len==0)throw new EndOfStreamException("手台已断开。");
                            uint count=(uint)raw.Length;
                            if(Hid.HidP_GetData(0,raw,ref count,descriptor,report,len)!=Hid.Success)continue;
                            values.Clear();for(int i=0;i<count;i++)values[raw[i].Index]=raw[i].Value;
                            bits=bindings.ReadButtons(bits,report[0],buttons,values);
                            for(int i=0;i<2;i++){
                                int slot=bindings.Axes[i];if(slot<0)continue;
                                var cap=axes[slot];uint v;
                                if(cap.Report==report[0] && values.TryGetValue(cap.DataIndex,out v))
                                    pos[i]=Normalize(v,cap,bindings.Inverted[i]);
                            }
                        }
                        long stamp=Stopwatch.GetTimestamp();
                        // Some devices send reports only when touched. Establish a released baseline while idle.
                        if(!ready && previous<0 && stamp-opened<Stopwatch.Frequency/12)continue;
                        mixer.Report(device,bits,pos[0],pos[1],previous<0);
                        previous=bits;
                    }
                }finally{
                    if(read!=null){
                        Hid.CancelIoEx(file,IntPtr.Zero);
                        using(read.AsyncWaitHandle){try{stream.EndRead(read);}catch(IOException){}}
                    }
                }
            }
        }
        static float? Normalize(uint value,Hid.Capability cap,bool invert){
            long signed=value;
            if(cap.Minimum<0 && cap.Bits>0 && cap.Bits<=32){
                signed&=(1L<<cap.Bits)-1;
                if((signed&(1L<<(cap.Bits-1)))!=0)signed-=1L<<cap.Bits;
            }
            if(cap.Maximum<=cap.Minimum)return null;
            float x=(float)Math.Max(0,Math.Min(1,(signed-cap.Minimum)/(double)((long)cap.Maximum-cap.Minimum)));
            return invert?1-x:x;
        }
    }
}
