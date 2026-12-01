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
        public static string FindFile(string root=null){
            root=root??Library.DefaultRoot();
            string config=Path.Combine(LocalTakes.Root,"bindings-path.txt"),saved=null;
            try{if(File.Exists(config))saved=File.ReadAllText(config).Trim();}catch(IOException){}
            return new[]{saved,root==null?null:Path.Combine(root,"lazy","spicetools.xml"),root==null?null:Path.Combine(root,"spicetools.xml"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"spice2x","spicetools.xml"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"spicetools.xml")}.FirstOrDefault(File.Exists);
        }
        public static ControllerBindings Load(string file){
            var doc=new XmlDocument{XmlResolver=null};
            using(var reader=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}))doc.Load(reader);
            var game=doc.SelectSingleNode("//game[@name='Sound Voltex']");
            if(game==null)throw new FormatException("所选文件没有 Sound Voltex 绑定。");
            var b=new ControllerBindings();
            foreach(XmlElement e in game.SelectNodes("buttons/button|analogs/analog")){
                string path=e.GetAttribute("devid");
                if(!path.StartsWith(@"\\?\HID#",StringComparison.OrdinalIgnoreCase))continue;
                string name=e.GetAttribute("name");int index;
                bool axis=e.Name=="analog";
                int slot=axis?Array.IndexOf(Chart.Lanes,name)-6:Array.IndexOf(Names,name);
                if(slot<0 || !int.TryParse(e.GetAttribute(axis?"index":"vkey"),out index) || index<0)continue;
                if(!axis && (index==255 || (e.HasAttribute("analogtype") && e.GetAttribute("analogtype")!="0")))continue;
                if(b.Device!=null && !path.Equals(b.Device,StringComparison.OrdinalIgnoreCase))
                    throw new FormatException("这份配置使用多个 HID 设备，请通过「连接 spice2x」读取组合输入。");
                b.Device=path;
                bool invert=e.GetAttribute("invert").Equals("true",StringComparison.OrdinalIgnoreCase);
                if(axis){b.Axes[slot]=index;b.Inverted[slot]=invert;}
                else{b.Buttons[slot]=index;b.ButtonInverted[slot]=invert;}
            }
            if(b.Buttons.Take(6).Any(i=>i<0))
                throw new FormatException("配置未包含六个手台 HID 按钮。请选用游戏实际使用的 spicetools.xml，或连接 spice2x。");
            return b;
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

    internal sealed class ControllerReader : IInputReader {
        readonly ControllerBindings bindings;
        readonly InputQueue queue=new InputQueue();
        volatile string status="正在打开已绑定手台…";
        volatile bool stopped;
        public ControllerReader(ControllerBindings bindings){this.bindings=bindings;}
        public string Status {get{return status;}}
        public void Start(){new Thread(Run){IsBackground=true,Name="SDVX HID input"}.Start();}
        public Sample[] Drain(){return queue.Drain();}
        public void Dispose(){stopped=true;}
        void Run(){
            while(!stopped){
                try{
                    using(var file=Hid.CreateFile(bindings.Device,0x80000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero)){
                        if(file.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
                        IntPtr descriptor;
                        if(!Hid.HidD_GetPreparsedData(file,out descriptor))throw new IOException("无法读取 HID 描述符。");
                        try{ReadDevice(file,descriptor);}finally{Hid.HidD_FreePreparsedData(descriptor);}
                    }
                }catch(Exception e){
                    if(stopped)return;
                    status=e is Win32Exception?"手台未就绪 · 请检查连接和绑定文件":e.Message;
                    queue.Push(-1,true,new Knobs(),Stopwatch.GetTimestamp());
                }
                for(int i=0;i<12 && !stopped;i++)Thread.Sleep(100);
            }
        }
        void ReadDevice(SafeFileHandle file,IntPtr descriptor){
            var caps=new ushort[32];
            if(Hid.HidP_GetCaps(descriptor,caps)!=Hid.Success || caps[2]==0)throw new IOException("HID 输入报告无效。");
            ushort buttonCount=caps[23],axisCount=caps[24];
            var buttonCaps=new Hid.Capability[buttonCount];var axes=new Hid.Capability[axisCount];
            if(buttonCount==0 || Hid.HidP_GetButtonCaps(0,buttonCaps,ref buttonCount,descriptor)!=Hid.Success ||
                (axisCount>0 && Hid.HidP_GetValueCaps(0,axes,ref axisCount,descriptor)!=Hid.Success))
                throw new IOException("无法读取手台按钮或轴描述。");
            var buttons=new List<Hid.Capability>();
            foreach(var cap in buttonCaps){
                int length=cap.Range==0?1:cap.LastUsage-cap.Usage+1;
                for(int i=0;i<length;i++){var item=cap;item.DataIndex=(ushort)(cap.DataIndex+i);buttons.Add(item);}
            }
            if(bindings.Buttons.Any(i=>i>=buttons.Count) || bindings.Axes.Any(i=>i>=axes.Length))
                throw new IOException("设备描述与绑定槽号不符，请核对 spice2x 配置。");
            var product=new StringBuilder(128);Hid.HidD_GetProductString(file,product,256);
            string deviceName=product.Length==0?"HID 手台":product.ToString();
            var raw=new Hid.Data[Hid.HidP_MaxDataListLength(0,descriptor)];
            var values=new Dictionary<ushort,uint>();
            byte[] report=new byte[caps[2]];
            int bits=0,previous=-1;
            var motions=new[]{new KnobMotion(),new KnobMotion()};
            var pos=new float?[2];var previousKnobs=new Knobs();
            status=deviceName+" · 已连接";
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
                        var knobs=new Knobs{
                            Left=motions[0].Read(pos[0],((bits>>7)&1)-((bits>>6)&1),bindings.Buttons[6]>=0 || bindings.Buttons[7]>=0,stamp),
                            Right=motions[1].Read(pos[1],((bits>>9)&1)-((bits>>8)&1),bindings.Buttons[8]>=0 || bindings.Buttons[9]>=0,stamp)};
                        if(bits!=previous || !knobs.Same(previousKnobs))queue.Push(bits&63,previous<0,knobs,stamp);
                        previous=bits;previousKnobs=knobs;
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
