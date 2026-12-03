using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

// Install an application/port-specific inbound IPv4 filter before enabling SpiceAPI.
// Its TCP and WebSocket listeners bind to INADDR_ANY. WFP also works when a
// Windows Defender Firewall profile is disabled. Local loopback traffic passes.
public static class VoltexLoopbackFilter {
    [StructLayout(LayoutKind.Sequential)] struct Value {public uint type;public IntPtr data;}
    [StructLayout(LayoutKind.Sequential)] struct Condition {public Guid field;public uint match;public Value value;}
    [StructLayout(LayoutKind.Sequential)] struct Blob {public uint length;public IntPtr data;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Filter {
        public Guid key; public string name,description;public uint flags;public IntPtr provider;
        public Blob providerData;public Guid layer,sublayer;public Value weight;public uint count;
        public IntPtr conditions;public uint action;public Guid actionKey;public ulong context1,context2;
        public IntPtr reserved;public ulong id;public Value effectiveWeight;
    }
    const string dll="fwpuclnt.dll";
    [DllImport(dll,CharSet=CharSet.Unicode)] static extern uint FwpmEngineOpen0(string server,uint auth,IntPtr identity,IntPtr session,out IntPtr engine);
    [DllImport(dll)] static extern uint FwpmEngineClose0(IntPtr engine);
    [DllImport(dll,CharSet=CharSet.Unicode)] static extern uint FwpmGetAppIdFromFileName0(string path,out IntPtr id);
    [DllImport(dll)] static extern void FwpmFreeMemory0(ref IntPtr p);
    [DllImport(dll)] static extern uint FwpmFilterAdd0(IntPtr engine,ref Filter filter,IntPtr security,out ulong id);
    [DllImport(dll)] static extern uint FwpmFilterDeleteByKey0(IntPtr engine,ref Guid key);
    static Guid Key(string app,int port){
        byte[] hash;using(var sha=SHA256.Create())hash=sha.ComputeHash(Encoding.UTF8.GetBytes("VoltexStudio local API "+app.ToUpperInvariant()+" "+port));
        Array.Resize(ref hash,16);return new Guid(hash);
    }
    public static void Remove(string app,int port){
        if(port<1 || port>65533)throw new ArgumentOutOfRangeException("port");
        IntPtr engine;Check(FwpmEngineOpen0(null,10,IntPtr.Zero,IntPtr.Zero,out engine));
        try{for(int p=port;p<=port+2;p++){Guid key=Key(app,p);uint rc=FwpmFilterDeleteByKey0(engine,ref key);if(rc!=0x80320003)Check(rc);}}
        finally{FwpmEngineClose0(engine);}
    }
    static void Check(uint rc){if(rc!=0)throw new Win32Exception((int)rc,"Windows Filtering Platform: 0x"+rc.ToString("X8"));}
    static Condition Term(string field,uint match,uint type,IntPtr data){return new Condition{field=new Guid(field),match=match,value=new Value{type=type,data=data}};}
    public static void Install(string app,int port){
        if(IntPtr.Size!=8 || port<1 || port>65533)throw new ArgumentException("Requires x64 and a valid port.");
        IntPtr engine,appId=IntPtr.Zero,terms=IntPtr.Zero;Check(FwpmEngineOpen0(null,10,IntPtr.Zero,IntPtr.Zero,out engine));
        try{
            Check(FwpmGetAppIdFromFileName0(app,out appId));
            int size=Marshal.SizeOf(typeof(Condition));terms=Marshal.AllocHGlobal(3*size);
            for(int p=port;p<=port+2;p++){
                var conditions=new[]{Term("d78e1e87-8644-4ea5-9437-d809ecefc971",0,12,appId),
                    Term("0c1ba1af-5765-453f-af22-a8f791ac775b",0,2,new IntPtr(p)),
                    Term("632ce23b-5167-435c-86d7-e903684aa80c",8,3,new IntPtr(1))};
                for(int j=0;j<3;j++)Marshal.StructureToPtr(conditions[j],IntPtr.Add(terms,j*size),false);
                var f=new Filter{key=Key(app,p),name="VoltexStudio local SpiceAPI "+p,flags=1,
                    layer=new Guid("e1cd9fe7-f4b5-4273-96c0-592e487b8650"),sublayer=new Guid("eebecc03-ced4-4380-819a-2734397b2b74"),
                    count=3,conditions=terms,action=0x1001};
                ulong id;uint rc=FwpmFilterAdd0(engine,ref f,IntPtr.Zero,out id);
                if(rc!=0x80320009)Check(rc); // FWP_E_ALREADY_EXISTS
            }
        }finally{if(terms!=IntPtr.Zero)Marshal.FreeHGlobal(terms);if(appId!=IntPtr.Zero)FwpmFreeMemory0(ref appId);FwpmEngineClose0(engine);}
    }
}
