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
        [STAThread] static void Main(string[] args){
            try{Run(args);}catch(Exception e){Console.WriteLine("FAIL "+e.GetType().FullName);try{Console.WriteLine(e.Message);}catch{}
                Console.WriteLine(new StackTrace(e,false).ToString());Environment.ExitCode=1;}
        }
        static void Run(string[] args){
            if(args.Length>0 && args[0]=="--game-replay"){CheckOutput(int.Parse(args[1]),Environment.GetEnvironmentVariable("VOLTEX_TEST_PASSWORD")??"");return;}
            if(args.Length>0 && args[0]=="--library"){
                var songs=Library.Read(args[1]);var charts=songs.SelectMany(s=>s.Charts).ToArray();
                Check(songs.Count>0 && songs.Select(s=>s.Id).Distinct().Count()==songs.Count,"song index");
                Console.WriteLine("{0} songs, {1} charts, {2} jackets, {3} soundtracks, {4} preview clips",
                    songs.Count,charts.Length,charts.Count(c=>c.Jacket!=null),charts.Count(c=>c.Audio!=null),charts.Count(c=>c.Preview!=null));
                foreach(var group in charts.Where(c=>c.Audio!=null && c.Preview!=null).GroupBy(c=>Path.GetExtension(c.Audio))){
                    var c=group.First();var song=songs.First(s=>s.Charts.Contains(c));
                    Check(c.Level>0 && c.Jacket!=null && song.SearchKey.Contains(Library.SearchText(song.Title)),"indexed metadata");
                    using(var a=new SongAudio()){
                        a.Open(c.Preview);Check(a.Length>1,"preview length");a.Play(0);Thread.Sleep(400);
                        Check(a.Position>0,"preview transport");
                        a.Open(c.Audio);Check(a.Length>2,"full track length");a.Play(1);Thread.Sleep(400);
                        Check(a.Position>1,"full track transport");a.Pause();double paused=a.Position;Thread.Sleep(140);
                        Check(Math.Abs(a.Position-paused)<.03,"audio pause");a.Play(2);Thread.Sleep(300);
                        Check(a.Position>2,"seek and resume");
                    }
                    Console.WriteLine("PASS "+group.Key+" preview, full track, pause and seek: "+song.Title);
                }return;
            }
            if(args.Length>0 && args[0]=="--controller"){
                var binding=ControllerBindings.Load(args[1]);
                using(var reader=new ControllerReader(binding)){
                    reader.Start();
                    for(int i=0;i<80;i++){
                        Thread.Sleep(50);
                        foreach(var sample in reader.Drain())if(sample.Knobs.Left.Position.HasValue && sample.Knobs.Right.Position.HasValue){
                            Console.WriteLine(reader.Status+" · "+binding.Summary+" · "+sample.Knobs.Left.Position.Value.ToString("P1")+" / "+sample.Knobs.Right.Position.Value.ToString("P1"));
                            return;
                        }
                    }
                    throw new Exception("No physical axis report: "+reader.Status);
                }
            }
            if(args.Length>0 && args[0]=="--spice"){
                using(var reader=new SpiceReader(int.Parse(args[1]),Environment.GetEnvironmentVariable("VOLTEX_TEST_PASSWORD")??"")){
                    reader.Start();bool ok=false;
                    for(int i=0;i<80 && !ok;i++){Thread.Sleep(100);ok=reader.Drain().Any(s=>s.Mask>=0 && s.Baseline);}
                    Check(ok,"Live SpiceAPI: "+reader.Status);
                    Console.WriteLine("Local spice64 returned six SDVX button states via Studio reader.");
                }return;
            }
            string dir=args[0],p=Path.Combine(dir,"tempo.vox");
            CheckControllerMapping(dir);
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
            estimate.RecordKeys(-.1,0,true);estimate.RecordKeys(.1,16,false);estimate.RecordKeys(.12,0,false);
            estimate.RecordKeys(.492,3,false);estimate.RecordKeys(.52,0,false);
            estimate.RecordKeys(2,1,false);estimate.RecordKeys(2.5,0,false);estimate.RecordKeys(2.65,1,false);estimate.RecordKeys(3.002,0,false);
            estimate.EndOfTake=5.2;estimate.HiSpeed=3.7;estimate.SongId=123;estimate.Difficulty="EXH";
            var turn=new Knobs{Left=new KnobState(.98f,1),Right=new KnobState(null,-1)};
            estimate.RecordKnobs(.8,turn);estimate.RecordKnobs(1.4,new Knobs());
            string csv=Path.Combine(dir,"estimate.csv");Readers.SaveEstimate(estimate,csv);Readers.SaveEstimate(estimate,csv);
            var back=Readers.Load(csv);Check(back.Estimated && back.Replay && back.Notes.Count==4 &&
                Math.Abs(back.Notes.Single(n=>n.Offset.HasValue).Offset.Value-30)<.0001,"estimate round trip");
            Check(back.Keys.Count==estimate.Keys.Count && back.MaskAt(.495)==3 && back.MaskAt(.6)==0 && back.MaskAt(2.7)==1 &&
                back.Actions.Count==10 && back.Actions.Any(a=>a.Label.StartsWith("长条早松")) && back.Actions.Any(a=>a.Label.StartsWith("空按")) &&
                back.Actions.Any(a=>a.Label.StartsWith("长条中途")) && back.SongId==123 && back.HiSpeed==3.7,"raw edges, chords, empty press, hold, song and speed");
            var gameFrame=new Frame{Time=1.8,Tempo=back.Tempo,HiSpeed=3,KeyActions=back.RecentActions(.5,8)};
            Check(back.Tempo.BpmAt(1.8)==120 && back.Tempo.BpmAt(2.2)==60 &&
                Math.Abs(gameFrame.Units(2.2)-gameFrame.Units(1.8)-1.8)<1e-8 && Frame.Decode(gameFrame.Encode()).KeyActions.Length==gameFrame.KeyActions.Length,
                "tempo integral across transition / game display IPC");
            Check(back.KnobsAt(1).Same(turn) && !back.KnobsAt(.1).Left.Known && !back.KnobsAt(2).Right.Known,"knob trace seek");
            var motion=new KnobMotion();long t=Stopwatch.Frequency;
            Check(motion.Read(.98f,0,false,t).Direction==0 && motion.Read(.02f,0,false,t+1).Direction==1 &&
                motion.Read(.98f,0,false,t+2).Direction==-1 && motion.Read(.98f,0,false,t*2).Direction==0,"knob wrap and rest");
            File.WriteAllText(csv,"Summary,Total,4\nTickIdx,NoteID,NoteTickIdx,Measure,SectionIdx,TargetTimeSec,JudgeTimeSec,Lane,NoteType,GradeId,GradeName,OffsetMs\n0,1,0,1,1,1,0.98,BT-A,Chip,3,CRITICAL (EARLY),-20\n1,2,0,1,1,2,2.1,BT-B,Chip,10,ERROR (MISS),0\n2,3,0,1,1,3,3,VOL-R,HoldOrLaser,5,S-CRITICAL (HOLD/LASER),0\n3,4,0,1,1,4,0,FX-L,Chip,0,NONE,0");
            var rec=Readers.Load(csv);Check(!rec.Estimated && rec.Notes[0].Offset==-20 &&
                !rec.Notes[1].Offset.HasValue && !rec.Notes[2].Offset.HasValue && !rec.Notes[3].Hit.HasValue,"CSV grade semantics");
            string id=Guid.NewGuid().ToString("N");
            using(var sender=new FrameChannel(id,true))using(var receiver=new FrameChannel(id,false)){
                sender.Write(new Frame{Time=1.5,Source="test",Notes=rec.Notes,Mask=4,ScrollSpeed=2,Knobs=turn});
                var received=receiver.Read();Check(received.Time==1.5 && received.Mask==4 && received.Notes[0].Offset==-20 &&
                    Math.Abs(received.Ahead-1.3)<1e-9 && Math.Abs(received.Behind-.275)<1e-9 && received.Knobs.Same(turn) && receiver.Read()==null,"IPC / scroll / knobs");
            }
            byte[] v=Encoding.ASCII.GetBytes("Plaintext");new SpiceCipher("Key").Transform(v,v.Length);
            Check(BitConverter.ToString(v)=="BB-F3-16-E8-D9-40-AF-0A-D3","RC4 test vector");
            Peer("");Peer("private-test");ReplayPeer(true);ReplayPeer(false);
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
            Console.WriteLine("PASS: controller mappings, chart timing, grades, knobs, estimates, IPC, fragmented plain/encrypted API, reconnect.");
        }
        static void ReplayPeer(bool offline){
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            var writes=new List<string>();var reset=new HashSet<string>();Exception serverError=null;
            using(var wrote=new ManualResetEvent(false)){
                var server=new Thread(delegate(){
                    try{using(var c=listener.AcceptTcpClient())using(var stream=c.GetStream()){
                        var json=new JavaScriptSerializer();
                        while(true){
                            var bytes=new List<byte>();int b;
                            while((b=stream.ReadByte())>0)bytes.Add((byte)b);if(b<0)break;
                            var req=json.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(bytes.ToArray()));
                            string module=(string)req["module"],fn=(string)req["function"];object data=new object[0];
                            if(fn=="launcher")data=new[]{new{args=offline?new[]{"-ea"}:new string[0]}};
                            else if(fn=="read")data=(module=="buttons"?Chart.Lanes.Take(6):Chart.Lanes.Skip(6)).Select(n=>new object[]{n,0,false}).ToArray();
                            else{
                                foreach(System.Collections.IList a in (System.Collections.IList)req["params"]){
                                    if(fn=="write_reset"){Check(a.Count==1,"named reset");reset.Add((string)a[0]);}
                                    else{writes.Add((string)a[0]);if("BT-A".Equals(a[0]) && Convert.ToDouble(a[1])==1)wrote.Set();}
                                }
                            }
                            byte[] reply=Encoding.UTF8.GetBytes(json.Serialize(new{id=req["id"],errors=new string[0],data=data})+"\0");stream.Write(reply,0,reply.Length);
                        }
                    }}catch(Exception e){serverError=e;}
                });server.IsBackground=true;server.Start();
                var chart=Chart.Demo().CopyForInput();chart.RecordKeys(0,0,true);chart.RecordKeys(.03,1,false);chart.RecordKeys(3,0,false);
                chart.RecordKnobs(0,new Knobs{Left=new KnobState(.2f,0),Right=new KnobState(.9f,0)});chart.EndOfTake=3.1;
                var r=new GameReplay(chart,((IPEndPoint)listener.LocalEndpoint).Port,"",()=>true);r.Prepare();
                try{
                    for(int i=0;i<120 && !r.Ready && !r.Done;i++)Thread.Sleep(10);
                    Check(r.Ready==offline && !wrote.WaitOne(0),"no pre-cue writes / offline detection");
                    if(offline){r.Cue(Stopwatch.GetTimestamp());Check(wrote.WaitOne(1000),"scheduled down");r.Cancel();}
                    r.Wait();Check(server.Join(1800) && serverError==null,"replay peer shutdown");
                    Check(offline?reset.SetEquals(Chart.Lanes):writes.Count==0 && reset.Count==0,"cancel reset and online refusal");
                }finally{r.Cancel();r.Wait();listener.Stop();}
            }
        }
        static void CheckOutput(int port,string password){
            var c=Chart.Demo().CopyForInput();c.RecordKeys(0,0,true);c.RecordKeys(.1,3,false);c.RecordKeys(.37,2,false);c.RecordKeys(.57,0,false);
            c.RecordKeys(.65,32,false);c.RecordKeys(.86,0,false);c.EndOfTake=1;
            c.RecordKnobs(0,new Knobs{Left=new KnobState(.15f,0),Right=new KnobState(.8f,0)});
            c.RecordKnobs(.4,new Knobs{Left=new KnobState(.35f,1),Right=new KnobState(.6f,-1)});
            using(var monitor=new SpiceReader(port,password)){
                monitor.Start();var replay=new GameReplay(c,port,password,()=>true);
                try{
                    replay.Prepare();for(int i=0;i<80 && !replay.Ready && !replay.Done;i++)Thread.Sleep(25);
                    Check(replay.Ready,replay.Status);Thread.Sleep(120);
                    replay.Cue(Stopwatch.GetTimestamp());replay.Wait();Thread.Sleep(100);
                    Check(replay.Status=="本局输入回放完毕。",replay.Status);
                    var samples=monitor.Drain();
                    Check(new[]{3,2,32,0}.All(m=>samples.Any(x=>x.Mask==m)) && samples.Any(x=>x.Knobs.Left.Position.HasValue &&
                        x.Knobs.Right.Position.HasValue && Math.Abs(x.Knobs.Left.Position.Value-.35)<.002 && Math.Abs(x.Knobs.Right.Position.Value-.6)<.002),
                        "spice64 observed button edges / sustained holds / analog writes");
                    using(var client=new TcpClient("127.0.0.1",port)){
                        client.ReceiveTimeout=1000;
                        var cipher=password.Length==0?null:new SpiceCipher(password);int id=0;
                        foreach(string module in new[]{"buttons","analogs"}){
                            var state=SpiceReader.Request(client.GetStream(),cipher,new JavaScriptSerializer(),ref id,module);
                            Check(state!=null && state.Cast<System.Collections.IList>().Where(row=>Chart.Lanes.Contains(row[0] as string))
                                .All(row=>!true.Equals(row[2])),"all replay overrides released");
                        }
                    }
                    Console.WriteLine("PASS: real spice64 returned chord, staggered release, extra FX press and both analogs.");
                }finally{replay.Cancel();replay.Wait();}
            }
        }
        static void CheckControllerMapping(string dir){
            string file=Path.Combine(dir,"controller.xml");
            string[] lanes=Chart.Lanes.Take(6).ToArray();
            const string device=@"\\?\HID#test";
            string buttons=string.Concat(lanes.Select((lane,i)=>string.Format("<button name='{0}' devid='{1}' vkey='{2}' analogtype='0'/>",lane,device,i+1)));
            File.WriteAllText(file,"<games><game name='Sound Voltex'><buttons>"+buttons+
                "<button name='BT-A' devid='keyboard' vkey='68'/></buttons><analogs>"+
                "<analog name='VOL-L' devid='"+device+"' index='1' invert='true'/>"+
                "<analog name='VOL-R' devid='"+device+"' index='0'/></analogs></game></games>");
            var binding=ControllerBindings.Load(file);
            Check(binding.Device==device && binding.Axes.SequenceEqual(new[]{1,0}) && binding.Inverted[0],"configured HID and axis order");
            var caps=Enumerable.Range(0,7).Select(i=>new Hid.Capability{DataIndex=(ushort)(20+i),Report=(byte)(i<5?1:2)}).ToList();
            var values=new Dictionary<ushort,uint>();
            for(int lane=0;lane<6;lane++){
                var cap=caps[lane+1];values.Clear();values[cap.DataIndex]=1;
                int pressed=binding.ReadButtons(0,cap.Report,caps,values);
                Check(pressed==(1<<lane),"HID to "+lanes[lane]);
                values.Clear();
                Check(binding.ReadButtons(pressed,(byte)(3-cap.Report),caps,values)==pressed &&
                    binding.ReadButtons(pressed,cap.Report,caps,values)==0,"report-specific release for "+lanes[lane]);
            }
        }
        static void Peer(string password){
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            Exception fail=null;
            var server=new Thread(delegate(){
                try{for(int session=0;session<2;session++){
                    using(var c=listener.AcceptTcpClient())using(var s=c.GetStream()){
                        var cipher=password.Length>0?new SpiceCipher(password):null;
                        int buttons=0;
                        while(buttons<3){
                            var data=new List<byte>();
                            for(;;){int b=s.ReadByte();if(b<0)throw new EndOfStreamException();byte[] one={(byte)b};
                                if(cipher!=null)cipher.Transform(one,1);if(one[0]==0)break;data.Add(one[0]);}
                            var j=new JavaScriptSerializer();var req=j.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(data.ToArray()));
                            string module=(string)req["module"];
                            Check((module=="buttons" || module=="analogs") && "read".Equals(req["function"]),"read-only wire");
                            var rows=module=="buttons"?Chart.Lanes.Take(6).Select((n,i)=>new object[]{n,buttons>0 && i<2?1:0,false}).ToArray():
                                new[]{new object[]{"VOL-L",.23,false},new object[]{"VOL-R",.54,false}};
                            if(module=="buttons")buttons++;
                            var errors=module=="analogs" && session==1?new[]{"unsupported"}:new string[0];
                            byte[] reply=Encoding.UTF8.GetBytes(j.Serialize(new{id=req["id"],errors=errors,data=rows})+"\0");
                            if(cipher!=null)cipher.Transform(reply,reply.Length);
                            s.Write(reply,0,3);Thread.Sleep(3);s.Write(reply,3,reply.Length-3);
                        }
                    }
                }}catch(Exception e){fail=e;}
            });server.IsBackground=true;server.Start();
            try{using(var reader=new SpiceReader(((IPEndPoint)listener.LocalEndpoint).Port,password)){
                reader.Start();Check(server.Join(7000),"reconnect timeout");Thread.Sleep(60);
                var samples=reader.Drain();Check(fail==null && samples.Count(s=>s.Mask==3)>=2 && samples.Any(s=>s.Knobs.Left.Position==.23f && s.Knobs.Right.Position==.54f) &&
                    samples.Count(s=>s.Baseline && s.Mask==0)==2 && samples.Any(s=>s.Mask==-1),
                    "polling / reconnect: "+reader.Status+" samples "+string.Join(",",samples.Select(s=>s.Mask))+" server "+(fail==null?"OK":fail.GetType().Name+" "+fail.Message));
            }}finally{listener.Stop();}
        }
    }
}
