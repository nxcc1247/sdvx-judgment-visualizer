using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace VoltexScope {
    // SpiceAPI uses one continuous RC4 stream for a request and its reply.
    internal sealed class SpiceCipher {
        readonly byte[] box=new byte[256]; int a,b;
        public SpiceCipher(string password){
            byte[] key=Encoding.UTF8.GetBytes(password);
            for(int i=0;i<256;i++)box[i]=(byte)i;
            int j=0;
            for(int i=0;i<256;i++){j=(j+box[i]+key[i%key.Length])&255;Swap(i,j);}
        }
        void Swap(int i,int j){byte v=box[i];box[i]=box[j];box[j]=v;}
        public void Transform(byte[] bytes,int count){
            for(int i=0;i<count;i++){a=(a+1)&255;b=(b+box[a])&255;Swap(a,b);bytes[i]^=box[(box[a]+box[b])&255];}
        }
    }
    internal struct Sample { public int Mask; public long Stamp; public bool Baseline; public Knobs Knobs; }
    internal interface IInputReader : IDisposable {
        string Status {get;}
        void Start();
        Sample[] Drain();
    }
    internal sealed class InputQueue {
        readonly Queue<Sample> samples=new Queue<Sample>();
        public Sample[] Drain(){lock(samples){var result=samples.ToArray();samples.Clear();return result;}}
        public void Push(int mask,bool first,Knobs knobs,long stamp){
            lock(samples){
                if(samples.Count>=65536){if(samples.Count==65536)samples.Enqueue(new Sample{Mask=-1,Stamp=stamp});return;}
                samples.Enqueue(new Sample{Mask=mask,Baseline=first,Stamp=stamp,Knobs=knobs});
            }
        }
    }

    internal sealed class KnobMotion {
        float? previous;
        int direction;
        long moved;
        public KnobState Read(float? position,int digital,bool hasDigital,long stamp){
            if(position.HasValue && previous.HasValue){
                float delta=position.Value-previous.Value;
                if(delta>.5f)delta-=1;
                else if(delta<-.5f)delta+=1;
                if(Math.Abs(delta)>=.0005f){
                    direction=Math.Sign(delta);moved=stamp;previous=position;
                }
            }else{previous=position;direction=0;}
            if(stamp-moved>Stopwatch.Frequency*.12)direction=0;
            return position.HasValue || hasDigital?new KnobState(position,digital==0?direction:digital):new KnobState();
        }
    }
    internal sealed class SpiceReader : IInputReader {
        readonly object sync=new object();
        readonly InputQueue queue=new InputQueue();
        readonly int port; readonly string password;
        readonly LocalGameApi gameApi;
        internal SpiceReader(LocalGameApi api){gameApi=api;}
        volatile bool stopped;
        TcpClient active;
        string status="正在连接本机 SpiceAPI…";
        public string Status {get{lock(sync)return status;}}
        public SpiceReader(int port,string password){this.port=port;this.password=password;}
        public void Start(){var worker=new Thread(Run);worker.Name="SpiceAPI input";worker.IsBackground=true;worker.Start();}
        public Sample[] Drain(){return queue.Drain();}
        void Run(){
            while(!stopped){
                try{using(var client=gameApi==null?new TcpClient(AddressFamily.InterNetwork):gameApi.Open(900)){
                    lock(sync){if(stopped)return;active=client;}
                    client.NoDelay=true;client.ReceiveTimeout=900;client.SendTimeout=900;
                    if(gameApi==null)client.Connect(IPAddress.Loopback,port);
                    var cipher=gameApi!=null?gameApi.Cipher():password.Length==0?null:new SpiceCipher(password);
                    var json=new JavaScriptSerializer();int last=-1,id=0;
                    var left=new KnobMotion();var right=new KnobMotion();var knobs=new Knobs();
                    bool analogSupported=true;int reported=-1;
                    long nextAnalog=0;
                    float? leftPos=null,rightPos=null;
                    using(var stream=client.GetStream()){
                        while(!stopped){
                            int digital,available;
                            int mask=Buttons(Request(stream,cipher,json,ref id,"buttons"),out digital,out available);
                            long stamp=Stopwatch.GetTimestamp();
                            if(last!=mask)queue.Push(mask,last==-1,knobs,stamp);
                            last=mask;
                            if(analogSupported && stamp>=nextAnalog){
                                var rows=Request(stream,cipher,json,ref id,"analogs");
                                analogSupported=rows!=null;
                                leftPos=Axis(rows,"VOL-L");rightPos=Axis(rows,"VOL-R");
                                nextAnalog=stamp+Stopwatch.Frequency/60;
                            }
                            stamp=Stopwatch.GetTimestamp();
                            var next=new Knobs{
                                Left=left.Read(leftPos,((digital>>1)&1)-(digital&1),(available&3)!=0,stamp),
                                Right=right.Read(rightPos,((digital>>3)&1)-((digital>>2)&1),(available&12)!=0,stamp)};
                            if(!next.Same(knobs)){knobs=next;queue.Push(mask,false,knobs,stamp);}
                            int known=(next.Left.Known?1:0)|(next.Right.Known?2:0);
                            if(known!=reported){reported=known;
                                lock(sync)status="SpiceAPI 已连接 · 六键 / 左旋钮"+(next.Left.Known?"可读":"无数据")+" / 右旋钮"+(next.Right.Known?"可读":"无数据");
                            }
                            Thread.Sleep(8);
                        }
                    }
                }}catch(Exception e){
                    if(stopped)return;
                    lock(sync)status=e is FormatException?e.Message:e is SocketException || e is IOException?
                        "未连接 · 检查端口、密码及游戏状态":"回包解析失败 · "+e.GetType().Name;
                    queue.Push(-1,true,new Knobs(),Stopwatch.GetTimestamp());
                }finally{lock(sync)active=null;}
                for(int i=0;i<15 && !stopped;i++)Thread.Sleep(100);
            }
        }
        static string ReadReply(NetworkStream stream,SpiceCipher cipher,int limit){
            byte[] buffer=new byte[4096];
            using(var body=new MemoryStream()){
                while(body.Length<limit){
                    int n=stream.Read(buffer,0,buffer.Length);
                    if(n==0)throw new EndOfStreamException();
                    if(cipher!=null)cipher.Transform(buffer,n);
                    int end=Array.IndexOf(buffer,(byte)0,0,n);
                    body.Write(buffer,0,end<0?n:end);
                    if(end>=0)return Encoding.UTF8.GetString(body.ToArray());
                }
            }
            throw new FormatException("SpiceAPI 回包无效，请检查密码。");
        }
        internal static IList Request(NetworkStream stream,SpiceCipher cipher,JavaScriptSerializer json,ref int id,string module,string function="read",params object[] args){
            id=id%1000000+1;
            string request=json.Serialize(new{id=id,module=module,function=function,@params=args})+"\0";
            byte[] bytes=Encoding.UTF8.GetBytes(request);if(cipher!=null)cipher.Transform(bytes,bytes.Length);
            stream.Write(bytes,0,bytes.Length);
            var root=json.Deserialize<Dictionary<string,object>>(ReadReply(stream,cipher,module=="capture"?json.MaxJsonLength:65536));
            if(root==null || Convert.ToInt32(root["id"])!=id)throw new FormatException("SpiceAPI 回包编号不符。");
            return ((IList)root["errors"]).Count==0?(IList)root["data"]:null;
        }
        static float? Axis(IList rows,string name){
            if(rows==null)return null;
            foreach(var raw in rows){
                var row=raw as IList;
                if(row==null || row.Count<2 || !name.Equals(row[0]))continue;
                float value;
                if(float.TryParse(Convert.ToString(row[1],CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out value)
                    && value>=0 && value<=1)return value;
            }
            return null;
        }
        static readonly string[] Turns={"VOL-L Left","VOL-L Right","VOL-R Left","VOL-R Right"};
        static int Buttons(IList rows,out int digital,out int available){
            if(rows==null)throw new FormatException("SpiceAPI 未接受 buttons.read。");
            digital=available=0;
            int mask=0,seen=0;
            foreach(object raw in rows){
                var row=raw as IList;if(row==null || row.Count<2)continue;
                string name=Convert.ToString(row[0]);
                int turn=Array.IndexOf(Turns,name);
                if(turn>=0){
                    available|=1<<turn;
                    if(Convert.ToDouble(row[1],CultureInfo.InvariantCulture)>.5)digital|=1<<turn;
                    continue;
                }
                int lane=Array.IndexOf(Chart.Lanes,name);
                if(lane<0 || lane>=6)continue;
                seen|=1<<lane;if(Convert.ToDouble(row[1],CultureInfo.InvariantCulture)>.5)mask|=1<<lane;
            }
            if(seen!=63)throw new FormatException("此端口没有返回 SDVX 的六个按键。");
            return mask;
        }
        public void Dispose(){lock(sync){stopped=true;if(active!=null)active.Close();}}
    }
}
