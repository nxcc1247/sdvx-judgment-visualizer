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
    internal struct Sample { public int Mask; public long Stamp; public bool Baseline; }
    internal sealed class SpiceReader : IDisposable {
        readonly object sync=new object();
        readonly Queue<Sample> queue=new Queue<Sample>();
        readonly int port; readonly string password;
        volatile bool stopped;
        TcpClient active;
        string status="正在连接本机 SpiceAPI…";
        public string Status {get{lock(sync)return status;}}
        public SpiceReader(int port,string password){this.port=port;this.password=password;}
        public void Start(){var worker=new Thread(Run);worker.Name="SpiceAPI buttons.read";worker.IsBackground=true;worker.Start();}
        public Sample[] Drain(){lock(sync){var a=queue.ToArray();queue.Clear();return a;}}
        void Push(int mask,bool first){
            lock(sync){
                if(queue.Count>=256){queue.Clear();queue.Enqueue(new Sample{Mask=-1});first=true;}
                queue.Enqueue(new Sample{Mask=mask,Baseline=first,Stamp=Stopwatch.GetTimestamp()});
            }
        }
        void Run(){
            while(!stopped){
                try{using(var client=new TcpClient(AddressFamily.InterNetwork)){
                    lock(sync){if(stopped)return;active=client;}
                    client.NoDelay=true;client.ReceiveTimeout=900;client.SendTimeout=900;
                    client.Connect(IPAddress.Loopback,port);
                    var cipher=password.Length==0?null:new SpiceCipher(password);
                    var json=new JavaScriptSerializer();int last=-1,id=0;
                    using(var stream=client.GetStream()){
                        while(!stopped){
                            id=(id%1000000)+1;
                            string request="{\"id\":"+id+",\"module\":\"buttons\",\"function\":\"read\",\"params\":[]}\0";
                            byte[] bytes=Encoding.UTF8.GetBytes(request);if(cipher!=null)cipher.Transform(bytes,bytes.Length);
                            stream.Write(bytes,0,bytes.Length);
                            int mask=Parse(json,ReadReply(stream,cipher),id);
                            if(last!=mask)Push(mask,last==-1);
                            last=mask;lock(sync)status="已连接 · 本机端口 "+port;
                            Thread.Sleep(8);
                        }
                    }
                }}catch(Exception e){
                    if(stopped)return;
                    lock(sync)status=e is FormatException?e.Message:e is SocketException || e is IOException?
                        "未连接 · 检查端口、密码及游戏状态":"回包解析失败 · "+e.GetType().Name;
                    Push(-1,true);
                }finally{lock(sync)active=null;}
                for(int i=0;i<15 && !stopped;i++)Thread.Sleep(100);
            }
        }
        static string ReadReply(NetworkStream stream,SpiceCipher cipher){
            byte[] buffer=new byte[4096];
            using(var body=new MemoryStream()){
                while(body.Length<65536){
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
        static int Parse(JavaScriptSerializer json,string message,int id){
            var root=json.Deserialize<Dictionary<string,object>>(message);
            if(root==null || Convert.ToInt32(root["id"])!=id || ((IList)root["errors"]).Count!=0)
                throw new FormatException("SpiceAPI 未接受 buttons.read。");
            int mask=0,seen=0;
            foreach(object raw in (IList)root["data"]){
                var row=raw as IList;if(row==null || row.Count<2)continue;
                int lane=Array.IndexOf(Chart.Lanes,Convert.ToString(row[0]));
                if(lane<0 || lane>=6)continue;
                seen|=1<<lane;if(Convert.ToDouble(row[1],CultureInfo.InvariantCulture)>.5)mask|=1<<lane;
            }
            if(seen!=63)throw new FormatException("此端口没有返回 SDVX 的六个按键。");
            return mask;
        }
        public void Dispose(){lock(sync){stopped=true;if(active!=null)active.Close();}}
    }
}
