using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace VoltexScope {
    // x64 Windows ETW. Subscribe only to file opens in the selected game process.
    // Raw timestamps are QPC ticks, the same clock as ControllerReader's samples.
    internal sealed class GameChartTrace : IDisposable {
        [StructLayout(LayoutKind.Sequential)]
        struct Filter {public long Pointer;public uint Size,Type;}
        [StructLayout(LayoutKind.Sequential)]
        struct EnableParameters {public uint Version,Property,Flags;public Guid Source;public IntPtr Filters;public uint Count;}
        [StructLayout(LayoutKind.Explicit, Size=448)]
        struct LogFile { // EVENT_TRACE_LOGFILEW, including its inline trace headers.
            [FieldOffset(8)] public IntPtr LoggerName;
            [FieldOffset(28)] public uint Mode;
            [FieldOffset(424)] public IntPtr EventRecordCallback;
        }
        [StructLayout(LayoutKind.Explicit,Size=112)]
        struct Record {
            [FieldOffset(4)] public ushort Flags;
            [FieldOffset(12)] public int Pid;
            [FieldOffset(16)] public long Stamp;
            [FieldOffset(40)] public ushort EventId;
            [FieldOffset(42)] public byte Version;
            [FieldOffset(86)] public ushort Length;
            [FieldOffset(96)] public IntPtr Data;
        }
        delegate void OnRecord(ref Record record);
        [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern uint StartTraceW(out ulong handle,string name,IntPtr properties);
        [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern uint ControlTraceW(ulong handle,string name,IntPtr properties,uint code);
        [DllImport("advapi32")] static extern uint EnableTraceEx2(ulong handle,ref Guid provider,uint enable,byte level,ulong any,ulong all,uint timeout,ref EnableParameters options);
        [DllImport("advapi32",CharSet=CharSet.Unicode,SetLastError=true)] static extern ulong OpenTraceW(ref LogFile file);
        [DllImport("advapi32")] static extern uint ProcessTrace(ulong[] handles,uint count,IntPtr start,IntPtr end);
        [DllImport("advapi32")] static extern uint CloseTrace(ulong handle);

        readonly string name="VoltexStudio-Chart-"+System.Diagnostics.Process.GetCurrentProcess().SessionId;
        readonly int pid;
        readonly Action<string,long> opened;
        readonly OnRecord callback;
        IntPtr properties,logger;
        ulong session,consumer=ulong.MaxValue;
        Thread worker;
        internal GameChartTrace(int pid,Action<string,long> opened,string suffix=""){
            this.pid=pid;this.opened=opened;callback=Read;name+=suffix;
            try{
                // EVENT_TRACE_PROPERTIES followed by the UTF-16 session name buffer.
                int size=120+2*(name.Length+1);
                properties=Marshal.AllocHGlobal(size);Marshal.Copy(new byte[size],0,properties,size);
                Marshal.WriteInt32(properties,0,size);Marshal.WriteInt32(properties,40,1); // QPC
                Marshal.WriteInt32(properties,44,0x20000); // WNODE_FLAG_TRACED_GUID
                Marshal.WriteInt32(properties,48,16);Marshal.WriteInt32(properties,52,2);Marshal.WriteInt32(properties,56,8);
                Marshal.WriteInt32(properties,64,0x10000100);Marshal.WriteInt32(properties,68,1); // shared buffers, real-time, flush once/s
                Marshal.WriteInt32(properties,116,120);
                uint rc=StartTraceW(out session,name,properties);
                if(rc==183){ // The recorder owns a per-session mutex. Recover an orphan from a crash.
                    ControlTraceW(0,name,properties,1);
                    rc=StartTraceW(out session,name,properties);
                }
                Check(rc);
                Guid provider=new Guid("edd08927-9cc4-4e65-b970-c2560fb5c289");
                IntPtr values=Marshal.AllocHGlobal(12),filters=Marshal.AllocHGlobal(32);
                try{
                    Marshal.WriteInt32(values,pid);
                    Marshal.WriteInt32(values,4,0x00010001);Marshal.WriteInt16(values,8,12); // include event 12
                    Marshal.StructureToPtr(new Filter{Pointer=values.ToInt64(),Size=4,Type=0x80000004},filters,false);
                    Marshal.StructureToPtr(new Filter{Pointer=values.ToInt64()+4,Size=6,Type=0x80000200},IntPtr.Add(filters,16),false);
                    var options=new EnableParameters{Version=2,Filters=filters,Count=2};
                    Check(EnableTraceEx2(session,ref provider,1,5,0x80,0,3000,ref options));
                }finally{Marshal.FreeHGlobal(filters);Marshal.FreeHGlobal(values);}
                logger=Marshal.StringToHGlobalUni(name);
                var log=new LogFile{LoggerName=logger,Mode=0x10001100,EventRecordCallback=Marshal.GetFunctionPointerForDelegate(callback)};
                consumer=OpenTraceW(ref log);
                if(consumer==ulong.MaxValue)throw new Win32Exception(Marshal.GetLastWin32Error());
                worker=new Thread(delegate(){ProcessTrace(new[]{consumer},1,IntPtr.Zero,IntPtr.Zero);});
                worker.IsBackground=true;worker.Start();
            }catch{Dispose();throw;}
        }
        static void Check(uint rc){if(rc!=0)throw new Win32Exception((int)rc);}
        void Read(ref Record r){
            if(r.Pid!=pid || r.EventId!=12 || r.Version>1 || r.Data==IntPtr.Zero)return;
            int pointer=(r.Flags&0x20)!=0?4:8;
            int offset=(r.Version==0?3*pointer:2*pointer+4)+12;
            if(r.Length<offset+10)return;
            int end=r.Length-2;
            if(Marshal.ReadInt16(r.Data,end)==0)end-=2;
            // Almost every game file is unrelated. Avoid allocating a string for those events.
            if(Marshal.ReadInt16(r.Data,end-6)!='.' || (Marshal.ReadInt16(r.Data,end-4)|32)!='v' ||
                (Marshal.ReadInt16(r.Data,end-2)|32)!='o' || (Marshal.ReadInt16(r.Data,end)|32)!='x')return;
            opened(Marshal.PtrToStringUni(IntPtr.Add(r.Data,offset),(end-offset)/2+1),r.Stamp);
        }
        public void Dispose(){
            if(session!=0){ControlTraceW(session,null,properties,1);session=0;}
            if(consumer!=ulong.MaxValue){CloseTrace(consumer);consumer=ulong.MaxValue;}
            if(worker!=null){worker.Join();worker=null;}
            if(properties!=IntPtr.Zero){Marshal.FreeHGlobal(properties);properties=IntPtr.Zero;}
            if(logger!=IntPtr.Zero){Marshal.FreeHGlobal(logger);logger=IntPtr.Zero;}
        }
    }
}
