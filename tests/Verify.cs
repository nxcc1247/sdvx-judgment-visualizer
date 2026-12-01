using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace VoltexScope {
    internal static class Verify {
        static void Check(bool pass,string message){if(!pass)throw new Exception(message);}
        static void Main(string[] args){
            try{Run(args);}catch(Exception e){Console.WriteLine("FAIL "+e.GetType().FullName);try{Console.WriteLine(e.Message);}catch{}
                Console.WriteLine(new StackTrace(e,false).ToString());Environment.ExitCode=1;}
        }
        static void Run(string[] args){
            if(args.Length>0 && args[0]=="--spice"){
                using(var reader=new SpiceReader(int.Parse(args[1]),Environment.GetEnvironmentVariable("VOLTEX_TEST_PASSWORD")??"")){
                    reader.Start();bool ok=false;
                    for(int i=0;i<80 && !ok;i++){Thread.Sleep(100);ok=reader.Drain().Any(s=>s.Mask>=0 && s.Baseline);}
                    Check(ok,"Live SpiceAPI: "+reader.Status);
                    Console.WriteLine("Local spice64 returned six SDVX button states via Studio reader.");
                }return;
            }
            string dir=args[0],p=Path.Combine(dir,"tempo.vox");
            File.WriteAllText(p,"#FORMAT VERSION\n12\n#END\n#BEAT INFO\n001,01,00 4 4\n002,01,00 3 4\n#END\n#BPM INFO\n001,01,00 120 4\n002,01,00 60 4\n#END\n#TRACK3\n001,02,00 0 0\n002,01,00 48 0\n003,01,00 0 0\n#END\n#TRACK1\n001,01,00 0.0 1\n001,02,00 1.0 2\n#END\n");
            var chart=Readers.Load(p);var keys=chart.Notes.Where(n=>n.Lane==0).ToList();
            Check(keys.Count==3 && keys[0].Time==.5 && keys[1].End==3 && keys[2].Time==5,"VOX clock / meter / hold");
            Check(chart.Notes.Any(n=>n.Segment && n.EndX==1),"Laser");
            string high=Path.Combine(dir,"resolution.vox");
            File.WriteAllText(high,File.ReadAllText(p).Replace("#BEAT INFO","#BEAT RESOLUTION\n240\n#END\n#BEAT INFO")
                .Replace("002,01,00 48 0","002,01,00 240 0").Replace("001,02,00 0 0","001,01,225 0 0"));
            var hires=Readers.Load(high);Check(hires.Notes.Any(n=>n.Lane==0 && Math.Abs(n.Time-.46875)<.000001) &&
                hires.Notes.Any(n=>n.Time==2 && n.End==3),"240-tick VOX");
            Check(chart.Match(0,.475)!=null && Math.Abs(keys[0].Offset.Value+25)<.0001,"signed timing");
            Check(chart.Match(0,.49)==null && chart.Match(1,5)==null && chart.Match(0,2)==null,"no duplicate / cross-lane / hold matches");
            var estimate=chart.CopyForInput();estimate.Match(0,5.03);
            string csv=Path.Combine(dir,"estimate.csv");Readers.SaveEstimate(estimate,csv);Readers.SaveEstimate(estimate,csv);
            var back=Readers.Load(csv);Check(back.Estimated && back.Replay && back.Notes.Count==4 &&
                Math.Abs(back.Notes.Single(n=>n.Offset.HasValue).Offset.Value-30)<.0001,"estimate round trip");
            File.WriteAllText(csv,"Summary,Total,4\nTickIdx,NoteID,NoteTickIdx,Measure,SectionIdx,TargetTimeSec,JudgeTimeSec,Lane,NoteType,GradeId,GradeName,OffsetMs\n0,1,0,1,1,1,0.98,BT-A,Chip,3,CRITICAL (EARLY),-20\n1,2,0,1,1,2,2.1,BT-B,Chip,10,ERROR (MISS),0\n2,3,0,1,1,3,3,VOL-R,HoldOrLaser,5,S-CRITICAL (HOLD/LASER),0\n3,4,0,1,1,4,0,FX-L,Chip,0,NONE,0");
            var rec=Readers.Load(csv);Check(!rec.Estimated && rec.Notes[0].Offset==-20 &&
                !rec.Notes[1].Offset.HasValue && !rec.Notes[2].Offset.HasValue && !rec.Notes[3].Hit.HasValue,"CSV grade semantics");
            string id=Guid.NewGuid().ToString("N");
            using(var sender=new FrameChannel(id,true))using(var receiver=new FrameChannel(id,false)){
                sender.Write(new Frame{Time=1.5,Source="test",Notes=rec.Notes,Mask=4});
                var received=receiver.Read();Check(received.Time==1.5 && received.Mask==4 && received.Notes[0].Offset==-20 &&
                    receiver.Read()==null,"IPC");
            }
            byte[] v=Encoding.ASCII.GetBytes("Plaintext");new SpiceCipher("Key").Transform(v,v.Length);
            Check(BitConverter.ToString(v)=="BB-F3-16-E8-D9-40-AF-0A-D3","RC4 test vector");
            Peer("");Peer("private-test");
            foreach(string music in args.Skip(1)){
                var files=Directory.GetFiles(music,"*.vox",SearchOption.AllDirectories).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
                int complete=0,failed=0;long notes=0;
                foreach(string file in files){
                    try{var song=Readers.Load(file);Check(song.Duration>0 && song.Duration<86400,"duration");
                        notes+=song.Notes.Count;complete++;}
                    catch(Exception e){if(++failed<=15)Console.WriteLine(Path.GetFileName(file)+" "+e.Message);}
                }
                Console.WriteLine("VOX library: "+complete+"/"+files.Length+", objects "+notes);
                Check(complete==files.Length && complete>0,"VOX library regressions");
            }
            Console.WriteLine("PASS: chart timing, grades, estimates, IPC, fragmented plain/encrypted API, reconnect.");
        }
        static void Peer(string password){
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            Exception fail=null;
            var server=new Thread(delegate(){
                try{for(int session=0;session<2;session++){
                    using(var c=listener.AcceptTcpClient())using(var s=c.GetStream()){
                        var cipher=password.Length>0?new SpiceCipher(password):null;
                        for(int frame=0;frame<2;frame++){
                            var data=new List<byte>();
                            for(;;){int b=s.ReadByte();if(b<0)throw new EndOfStreamException();byte[] one={(byte)b};
                                if(cipher!=null)cipher.Transform(one,1);if(one[0]==0)break;data.Add(one[0]);}
                            var j=new JavaScriptSerializer();var req=j.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(data.ToArray()));
                            Check("buttons".Equals(req["module"]) && "read".Equals(req["function"]),"read-only wire");
                            var rows=Chart.Lanes.Take(6).Select((n,i)=>new object[]{n,frame==1 && i<2?1:0,false}).ToArray();
                            byte[] reply=Encoding.UTF8.GetBytes(j.Serialize(new{id=req["id"],errors=new object[0],data=rows})+"\0");
                            if(cipher!=null)cipher.Transform(reply,reply.Length);
                            s.Write(reply,0,3);Thread.Sleep(3);s.Write(reply,3,reply.Length-3);
                        }
                    }
                }}catch(Exception e){fail=e;}
            });server.IsBackground=true;server.Start();
            try{using(var reader=new SpiceReader(((IPEndPoint)listener.LocalEndpoint).Port,password)){
                reader.Start();Check(server.Join(7000),"reconnect timeout");Thread.Sleep(60);
                var samples=reader.Drain();Check(fail==null && samples.Count(s=>s.Mask==3)==2 &&
                    samples.Count(s=>s.Baseline && s.Mask==0)==2 && samples.Any(s=>s.Mask==-1),
                    "polling / reconnect: "+reader.Status+" samples "+string.Join(",",samples.Select(s=>s.Mask))+" server "+(fail==null?"OK":fail.GetType().Name+" "+fail.Message));
            }}finally{listener.Stop();}
        }
    }
}
