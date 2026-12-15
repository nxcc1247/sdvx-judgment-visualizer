using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace VoltexScope {
    internal static class Verify {
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern uint GetShortPathName(string path,StringBuilder result,int capacity);
        static void Check(bool pass,string message){if(!pass)throw new Exception(message);}
        static void CheckGameViewport(){
            using(var main=new System.Windows.Forms.Form())
            using(var sub=new System.Windows.Forms.Form()){
                IntPtr subHandle=sub.Handle;var previous=sub.Bounds;
                var monitor=System.Windows.Forms.Screen.FromHandle(main.Handle).Bounds;
                GamePicture.Fullscreen(main.Handle);GamePicture.Fullscreen(main.Handle);
                Check(main.RectangleToScreen(main.ClientRectangle)==monitor,"game client fills the physical monitor including the taskbar area");
                Check(sub.Bounds==previous && !sub.Visible && sub.Handle==subHandle,"full screen leaves the native sub screen alone");
            }
        }
        // Game view chords: a BT chip together with an FX chip on its side takes the narrow notes_BT_onFX texture.
        static void CheckChipsOverFx(){
            var notes=new List<Note>{
                new Note{Lane=4,Time=1,End=1},new Note{Lane=5,Time=2,End=2},new Note{Lane=4,Time=3,End=3.5},
                new Note{Lane=5,Time=4,End=4,Segment=true}};
            Func<int,double,bool> over=(lane,time)=>GameScene.OverFxChip(new Note{Lane=lane,Time=time,End=time},notes);
            Check(over(0,1) && over(1,1) && !over(2,1) && !over(3,1),"FX-L chip lies under BT A and B only");
            Check(over(2,2) && over(3,2) && !over(0,2) && !over(1,2),"FX-R chip lies under BT C and D only");
            Check(over(1,1.0004) && !over(1,1.01),"chord partners share the note time");
            Check(!over(0,3) && !over(2,4),"an FX hold or hold segment keeps the plain BT chip");
            Check(!GameScene.OverFxChip(new Note{Lane=0,Time=1,End=1.5},notes) && !GameScene.OverFxChip(notes[0],notes),"only BT chips change");
        }
        static void CheckStageContinuity(){
            var invalid=new byte[1024];invalid[0]=(byte)'M';invalid[1]=(byte)'Z';
            Array.Copy(BitConverter.GetBytes(int.MaxValue),0,invalid,60,4);
            var empty=StageBindings.Parse(invalid);
            Check(empty.CommandCount==0 && empty.Movies.Count==0 && empty.Resolve("i9")=="i9",
                "invalid or missing application metadata must leave fallback cues unchanged");
            var commands=new[]{"i0","i4","i6","i7","bogus"}.Select((value,i)=>new StageCue{
                Kind="EXMC_LABEL",Channel=value,Value="x00000004",Time=new[]{0,3,7,7,9}[i]
            }).ToArray();
            var nested=StageChannel.Read(commands);
            StageCue sample;
            Check(nested.Length==1 && nested[0].Points.Length==4 && commands[1].Channel=="i4" &&
                !nested[0].At(-1,out sample) && nested[0].At(7,out sample) && sample.Channel=="in7" &&
                nested[0].At(3,out sample) && sample.Channel=="in4","nested VOX steps preserve ties and rewind");
            var slots=new Dictionary<string,HashSet<string>>{
                {"left",new HashSet<string>{"in","in4","in6","in7"}},
                {"right",new HashSet<string>{"in","in4","in6","in7"}}
            };
            StageChannel.Bind(nested,slots,s=>s,(s,c)=>{},true);
            Check(nested[0].Target==null,"ambiguous labels must not select the first instance");
            slots.Remove("left");
            StageChannel.Bind(nested,slots,s=>s,(s,c)=>{},true);
            Check(nested[0].Target=="right","EXMC matches by labels without a song ID");
            var clock=new StageClock();
            clock.Add(10,0);clock.Add(1080,960);clock.Add(4200,4080);
            Check(clock.Position(20,1059,12000).Frame==1079 && clock.Position(20,1060,12000).Frame==960,
                "AP2 uses the authored loop point, not the next label");
            Check(clock.Position(20,1060+120*64+37,12000).Frame==997,"long loop seek");
            var frame=clock.Position(1680,4200-1680+9,12000);
            Check(frame.Frame==4089 && frame.ChildAge(3500)==709 && frame.ChildAge(4085)==4,
                "a continuing child keeps its age while a new one starts in the current pass");
            var cut=new StageClock();cut.Add(130,130);cut.Add(239,239);
            Check(cut.Position(163,2,300).ChildAge(60)==105,"hidden cut seeks into its child");
            Check(cut.Position(60,200,300).Frame==130,"one-shot effect parks at its stop");
            var orb=new StageClock();orb.Add(901,0);
            var wrapped=orb.Position(0,912,1200);
            Check(wrapped.SharedFrame(912,true)==11 && wrapped.SharedFrame(912,false)==912,"bound image strip and independent effect clocks");
            Check(orb.Position(0,901,1200).RestartOpacity(0,1,5)<.1 &&
                orb.Position(0,0,1200).RestartOpacity(0,1,5)==1,"only a repeated transparent layer can ramp");
            Check(new StageClock().Position(0,750,700).Frame==699,"do not restart an unlabelled one-shot");
            Check(LiveModel.Fade(0,1.2)==0 && Math.Abs(LiveModel.Fade(.6,1.2)-.5)<.0001 &&
                LiveModel.Fade(1.2,1.2)==1 && LiveModel.Fade(0,0)==1,"model fade at the authored time");

            var chart=new Chart("666",new List<Note>{new Note{Time=99,End=99,Lane=0}},false){
                SongId=1580,Background=93,Difficulty="MXM",
                Stage=new[]{"i1","i9","i10","i11","i5"}.Select((cmd,i)=>new StageCue{
                    Time=new[]{74.685,74.685,80,109.91,117.117}[i],Kind="LIVE2D",Value=cmd,Channel="i0"
                }).ToArray()
            };
            var show=new StageTimeline(chart);
            Check(show.Background==83 && StageCatalog.Pack(show.Background)=="kac9th_kureha" &&
                show.Models.Length==1 && show.Models[0].Contains("kureha_9thkac"),"666 stage must agree with the MXM actor");
            Check(!show.At(74).Cast[0].Enabled && show.At(79).Cast[0].Motion=="In" &&
                show.At(80).Cast[0].PreviousMotion=="In" && show.At(80).Cast[0].PreviousStart==74.685 &&
                show.At(110).Cast[0].PreviousMotion=="Ken" && show.At(110).Cast[0].PreviousLoop=="Idle2" &&
                show.At(118).Cast[0].PreviousMotion=="Last","666 phase and same-slot predecessor survive a seek");
            chart.SongId=666;chart.Background=30;chart.Stage=new StageCue[0];
            var unrelated=new StageTimeline(chart);
            Check(unrelated.Background==30 && unrelated.Models.Length==0,"song ID 666 is not the title 666");
        }
        static void CheckStages(string dir){
            CheckStageContinuity();
            string path=Path.Combine(dir,"stage.vox");
            File.WriteAllText(path,"#FORMAT VERSION\n13\n#END\n#BEAT INFO\n001,01,00 4 4\n#END\n#BPM INFO\n001,01,00 120 4\n002,01,00 60 4\n#END\n"+
                "#TRACK3\n001,02,00 0 0\n004,01,00 0 0\n#END\n#LOCKED_SPCONTROLER\n"+
                "002,02,24 SpecialN 0 0 LIVE2D LIVE2D_ON i1 0\n"+
                "002,02,24 SpecialN 0 0 LIVE2D LIVE2D_V2026_PILICA_IN i1 0\n"+
                "002,03,00 SpecialN 0 0 LANECOL x80ffffff i0 i0\n"+
                "003,01,00 SpecialN 0 0 LIVE2D LIVE2D_OFF i1 0\n"+
                "003,01,00 BAROFF 0 0 ON 0 0 0\n003,02,00 HudY 2 48 0 -800 0 0\n"+
                "003,02,00 LaneY 2 48 0 1024 0 0\n003,03,00 SpecialN 0 0 NEMSYS i5 0 0\n"+
                "003,04,00 LaneY 2 0 1024 0 0 0\n003,04,00 SpecialN 0 0 NEMSYS i0 0 0\n"+
                "001,02,00 SpecialN 0 0 LIVE2D ../../bad i1 0\n"+
                "bad SpecialN 0 0 LIVE2D LIVE2D_OFF i1 0\n#END\n");
            var chart=Readers.Load(path);
            Check(chart.Stage.Length==10 && chart.Stage[0].Time==3.5 && chart.Stage[1].Time==3.5,"stage follows BPM and subdivision");
            var timeline=new StageTimeline(chart);
            string part=Path.Combine(dir,"stage-cut.vox");
            new PracticeChart(path,chart,3,4).Write(part);
            var cut=new StageTimeline(Readers.Load(part));
            Check(cut.At(0).Cast[1].Enabled && cut.At(0).Cast[1].Motion=="In","practice cut retains both visibility and motion");
            Check(timeline.At(7.5).HudOffset(7.5)==-400 && timeline.At(6).HudOffset(6)==0,"HUD animation follows the chart clock");
            Check(Math.Abs(timeline.At(7.5).LaneVisibility(7.5)-64f/255)<.0001 &&
                timeline.At(8).LaneVisibility(8)==0 && timeline.At(9).LaneVisibility(9)>0,"lane surface can disappear without moving notes");
            Check(timeline.At(8).Deck==5 && timeline.At(9).Deck==0 && timeline.At(3).Deck==0,"deck switch and reverse seek");
            Check(timeline.Background==120 && timeline.Models.Length==1,"infer stage for stand-alone VOX");
            Check(timeline.At(6).HideBars && !timeline.At(6).Cast[1].Enabled && !timeline.At(3.49).HideBars,"reverse seek resets stage");
            Check(!timeline.At(3.49).Cast[1].Enabled && timeline.At(3.5).Cast[1].Enabled && timeline.At(3.5).Cast[1].Motion=="In",
                "equal-time model activation and motion");
            Check(Math.Abs(timeline.At(4).LaneAlpha-128/255.0)<.0001 && timeline.At(3.9).LaneAlpha==1,"lane opacity timing");
            chart.Background=120;var take=chart.CopyForInput();take.AutoTiming="matched";take.EndOfTake=chart.Duration;
            using(var stream=new MemoryStream()){
                Readers.WriteRecord(take,stream);stream.Position=0;
                var saved=Readers.ReadCsv(stream,"stage",true);
                Check(saved.Background==120 && saved.Stage.SequenceEqual(chart.Stage),"stage metadata round trip");
                saved.Stage=new StageCue[0];
                Check(saved.RestoreCameraFrom(chart) && saved.Stage.Length==10,"matching chart restores old take");
                saved.VoxHash=new string('0',64);saved.Stage=new StageCue[0];
                Check(!saved.RestoreCameraFrom(chart) && saved.Stage.Length==0,"do not borrow a different chart's stage");
            }
            var curve=new MotionCurve(new float[]{0,0,0,1,1,2,2,3,3,3,6},true);
            Check(curve.At(-1)==0 && curve.At(.25f)==.25f && curve.At(1.5f)==1 && curve.At(2.25f)==6 && curve.At(10)==6,"motion step and linear curves");
            var bezier=new MotionCurve(new float[]{0,0,1,.2f,0,.8f,1,1,1},false);
            Check(Math.Abs(bezier.At(.5f)-.5f)<.0002 && bezier.At(0)==0 && bezier.At(1)==1,"time-parametric Bezier");
            string local=Path.Combine(dir,"sdvx-test"),others=Path.Combine(local,"data","others"),music=Path.Combine(local,"data","music","0001_stage");
            Directory.CreateDirectory(others);Directory.CreateDirectory(music);
            string graphics=Path.Combine(local,"data","graphics"),modules=Path.Combine(local,"modules");
            Directory.CreateDirectory(graphics);Directory.CreateDirectory(modules);
            Check(StageBindings.Read(graphics).Movies.Count==0,"assets-only installation");
            File.WriteAllBytes(Path.Combine(modules,"soundvoltex.dll"),new byte[512]);
            Check(StageBindings.Read(graphics).Resolve("i9")=="i9","unrecognized module uses the original numeric fallback");
            File.WriteAllText(Path.Combine(others,"music_db.xml"),"<mdb><music id=\"1\"><info><bg_no>93</bg_no></info></music></mdb>");
            var opened=Readers.Load(path);
            Library.MatchInstalledVox(local,Path.Combine(dir,"0001_stage_5m.vox"),opened);
            Check(opened.SongId==0 && opened.Background<0,"external VOX does not borrow a stage by filename");
            string localVox=Path.Combine(music,"0001_stage_5m.vox");File.Copy(path,localVox);
            Library.MatchInstalledVox(local,localVox,opened);
            Check(opened.SongId==1 && opened.Background==93 && opened.Difficulty=="MXM","direct local VOX resolves the library stage");
            var multiple=new Chart("stage",new List<Note>{new Note{Time=1,End=1,Lane=0}},false){Stage=new[]{
                new StageCue{Time=1,Kind="LIVE2D",Value="LIVE2D_ON",Channel="i0"},
                new StageCue{Time=1,Kind="LIVE2D",Value="LIVE2D_BPL5_EFFECT_IN",Channel="i0"},
                new StageCue{Time=2,Kind="LIVE2D",Value="LIVE2D_OFF",Channel="i0"}}};
            var layers=new StageTimeline(multiple);
            Check(layers.Models.Length==2 && layers.At(1).Cast.Take(2).All(p=>p.Enabled) &&
                layers.At(2).Cast.All(p=>!p.Enabled),"actor and effect share on/off state");
        }
        // Optional local integration test. No desktop interaction, game process, screenshots or real replay files.
        static void CheckBackgroundLibrary(string root,bool registered=false){
            int count=0,steps=0;var missing=new List<string>();var packs=new HashSet<string>();
            using(var skin=GameSkin.Open(root))
            using(var game=new GameView(skin))
            using(var image=new Bitmap(252,448,System.Drawing.Imaging.PixelFormat.Format32bppRgb)){
                Check(skin!=null,"installed graphics required");
                GameScene.StageMode=1;
                var songs=Library.Read(root).Where(s=>s.Background>=0 && s.Charts.Count!=0);
                if(registered){
                    var table=skin.Bindings.Value;
                    Check(table.CommandCount>0 && table.Movies.Count>0,"installed stage registration data required");
                    Check(table.Resolve("i9")=="KUREHA_IN" && table.Resolve("i10")=="KUREHA_KEN" &&
                        table.Resolve("i40")=="AKASHA_IN" && table.Resolve("i99999")=="i99999","numeric Live2D commands");
                    Check(table.Follow("Gun2")=="Idle3" && table.Follow("In")==null && table.Follow("Change1")==null,
                        "accept a single continuation, reject conflicting and one-shot uses");
                    var numeric=new Chart("command lookup",new List<Note>{new Note{Lane=0,Time=3,End=3}},false){Stage=new[]{
                        new StageCue{Time=0,Kind="LIVE2D",Value="i1",Channel="i0"},
                        new StageCue{Time=1,Kind="LIVE2D",Value="i15",Channel="i0"}
                    }};
                    var pose=new StageTimeline(numeric,skin.Bindings).At(2).Cast[0];
                    Check(pose.Enabled && pose.Motion=="Gun2" && pose.Loop=="Idle3","numeric actor transition at chart time");
                    Console.WriteLine("Found {0} Live2D commands and {1} movie registrations",table.CommandCount,table.Movies.Count);
                }else songs=songs.GroupBy(s=>s.Background).Select(g=>g.First());
                foreach(var song in songs.OrderBy(s=>s.Background))foreach(var item in registered?song.Charts.ToArray():new[]{song.Charts.Last()}){
                    if(registered && !File.ReadLines(item.Path).Any(line=>line.Contains("EXMC_LABEL")))continue;
                    var chart=Readers.Load(item.Path);
                    int expectedSteps=chart.Stage.Count(e=>e.Kind=="EXMC_LABEL");
                    if(registered && expectedSteps==0)continue;
                    chart.SongId=song.Id;chart.Difficulty=item.Kind;chart.Background=song.Background;
                    game.Chart=chart;game.Info=new HudInfo{Title=song.Title,Kind=item.Kind};
                    var stage=StageCatalog.Pack(song.Background);
                    string label=song.Background+" "+song.Id+" "+item.Kind+" "+stage;
                    bool drew=false;
                    Action<double> draw=time=>{
                        var f=new Frame{Time=time,Tempo=chart.Tempo,Scroll=chart.Scroll,HiSpeed=3,FixedLane=700,
                            PreviewChart=chart,KnobTargets=true,Notes=chart.Visible(time-3,time+3).ToList()};
                        f.ReadInputTrack(chart,false);
                        var data=image.LockBits(new Rectangle(Point.Empty,image.Size),System.Drawing.Imaging.ImageLockMode.ReadWrite,image.PixelFormat);
                        try{
                            var clock=Stopwatch.StartNew();
                            do{
                                Check(game.ReadScene(image.Size,data.Scan0,f),label+" GL read");
                                Check(clock.Elapsed.TotalSeconds<35,label+" stage timeout");
                                if(game.Scene.StagePending)Thread.Sleep(5);
                            }while(game.Scene.StagePending);
                        }finally{image.UnlockBits(data);}
                        Check(game.Scene.MovieError==null,label+" "+game.Scene.MovieError);
                        Check(game.Scene.ActorsDrawn==0,label+" stage-only mode started a model");
                        drew|=game.Scene.MovieObjects>0;
                    };
                    draw(Math.Min(12.0,chart.Duration*.25));
                    draw(Math.Min(71.25,chart.Duration*.8));
                    if(registered){
                        var bound=game.Scene.MovieChannels;
                        Check(bound!=null && bound.All(c=>c.Path!=null && c.Target!=null) &&
                            bound.Sum(c=>c.Points.Length)==expectedSteps,label+" did not resolve every EXMC command from the installed tables");
                        steps+=expectedSteps;
                        foreach(var channel in bound){
                            Check(channel.Points.All(p=>!string.IsNullOrWhiteSpace(p.Channel)),label+" invalid slot");
                        }
                        if(song.Id==2037)Check(bound.Length==14 && bound.Select(c=>c.Path).Distinct().Count()==14,label+" independent emitters");
                        if(song.Id==2152)Check(bound.Single().Pair=="monitor_screen_L_usr",label+" paired monitors");
                        if(song.Id==2161)Check(bound.Any(c=>c.Target=="blade_usr" && c.Labels.SetEquals(new[]{"stop","loop"})),label+" blade timing");
                        if(song.Id==271)Check(bound.All(c=>c.Export=="bg_vallisneria"),label+" chart-specific gate");
                        draw(chart.Stage.Last(e=>e.Kind=="EXMC_LABEL").Time+.1);
                    }
                    if(stage!=null && stage.StartsWith("exgate",StringComparison.Ordinal)){
                        var routes=game.Scene.MovieChannels;
                        Check(routes!=null && routes.All(c=>c.Target!=null),label+" unmatched subclip");
                        Console.WriteLine(label+" "+string.Join(" ",routes.OrderBy(c=>c.Address).Select(c=>c.Target)));
                        if(song.Id==636 && item.Kind=="ULT"){
                            var expected=new[]{"usr_eff","usr_maingate","usr_gate","usr_window","usr_rasis","usr_rasis_a","usr_rasis_b2"};
                            Check(routes.OrderBy(c=>c.Address).Select(c=>c.Target).SequenceEqual(expected),label+" nested stage routing");
                            // Compare the same frame with and without the character entrance.
                            // Comparing two different times would also pick up changes in the notes.
                            Func<int[]> sample=()=>Enumerable.Range(0,40).Select(i=>image.GetPixel(111+i%8*4,95+i/8*5).ToArgb()).ToArray();
                            const double at=71.34783;
                            draw(at);var shown=sample();draw(93);draw(at);
                            Check(shown.SequenceEqual(sample()),label+" restore character at chain 2236 after seek");
                            var original=chart.Stage;
                            chart.Stage=original.Where(c=>!(c.Kind=="EXMC_LABEL" && c.Value=="x00000004" && c.Channel=="i4")).ToArray();
                            draw(at);
                            Check(!shown.SequenceEqual(sample()),label+" character entrance changes the image behind the lane");
                            chart.Stage=original;
                            draw(at);
                            Check(shown.SequenceEqual(sample()),label+" restore after changing cues");
                        }
                    }
                    if(!drew)missing.Add(label);
                    else{count++;packs.Add(stage);}
                    if(count%10==0)Console.WriteLine("Rendered "+count+(registered?" charts":" stage IDs"));
                }
                GameScene.StageMode=2;
            }
            Check(count>0 && missing.Count==0,"No AP2 geometry for "+string.Join(", ",missing));
            if(registered)Console.WriteLine("PASS {0} charts with {1} EXMC commands",count,steps);
            else Console.WriteLine("PASS {0} stage IDs from {1} stage packs, two sampled positions per ID",count,packs.Count);
        }
        static void CheckStageLibrary(string root){
            var ids=new[]{1580,1766,1767,1902,1938,2085,2152,2330,2406};
            int tested=0,events=0;
            using(var skin=GameSkin.Open(root))
            using(var game=new GameView(skin))
            using(var image=new Bitmap(360,640,System.Drawing.Imaging.PixelFormat.Format32bppRgb)){
                Check(skin!=null && Cubism.Local.Value!=null,"installed graphics and a local Cubism Core are required");
                var songs=Library.Read(root).Where(s=>ids.Contains(s.Id)).ToArray();
                foreach(var song in songs)foreach(var item in song.Charts){
                    var chart=Readers.Load(item.Path);
                    var live=chart.Stage.Where(e=>e.Kind=="LIVE2D").ToArray();if(live.Length==0)continue;
                    string label=song.Id+" "+item.Kind;
                    chart.Background=song.Background;chart.SongId=song.Id;chart.Difficulty=item.Kind;
                    var original=new StageTimeline(chart,skin.Bindings);
                    Check(original.Models.Length>0 && StageCatalog.Pack(song.Background)!=null,label+" mapping");
                    var take=chart.CopyForInput();take.AutoTiming="matched";take.EndOfTake=chart.Duration;
                    Chart back;
                    using(var mem=new MemoryStream()){
                        Readers.WriteRecord(take,mem);mem.Position=0;back=Readers.ReadCsv(mem,label,true);
                    }
                    Check(back.Stage.SequenceEqual(chart.Stage) && back.Background==chart.Background,label+" stage reload");
                    bool replay=(tested%2)==1;
                    var source=replay?back:chart;game.Chart=source;
                    game.Info=new HudInfo{Title=song.Title,Kind=item.Kind,Jacket=item.Jacket};
                    Func<double,string> draw=now=>{
                        var f=new Frame{Time=now,Tempo=source.Tempo,Scroll=source.Scroll,HiSpeed=3,FixedLane=700,Review=replay,
                            PreviewChart=replay?null:source,KnobTargets=!replay,ReplayChart=replay?source:null,
                            Notes=source.Visible(now-3,now+3).ToList()};
                        f.ReadInputTrack(source,false);
                        var data=image.LockBits(new Rectangle(Point.Empty,image.Size),System.Drawing.Imaging.ImageLockMode.ReadWrite,image.PixelFormat);
                        try{
                            var clock=Stopwatch.StartNew();
                            do{
                                Check(game.ReadScene(image.Size,data.Scan0,f),label+" GL read");
                                Check(clock.Elapsed.TotalSeconds<45,label+" stage timeout");
                                if(game.Scene.StagePending)Thread.Sleep(18);
                            }while(game.Scene.StagePending);
                            Check(game.Scene.StageError==null,label+" "+game.Scene.StageError);
                            Check(game.Scene.MovieError==null,label+" "+game.Scene.MovieError);
                            byte[] pixels=new byte[data.Stride*data.Height];
                            System.Runtime.InteropServices.Marshal.Copy(data.Scan0,pixels,0,pixels.Length);
                            using(var hash=System.Security.Cryptography.SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(pixels));
                        }finally{image.UnlockBits(data);}
                    };
                    var at=live.Select(e=>e.Time).Distinct().Where(t=>original.At(t).Cast.Any(p=>p.Enabled && p.Model!=null)).ToArray();
                    Check(at.Length>0,label+" has an active cast");
                    // The KISKIL intro starts off-canvas, with the visible effect arriving several seconds later.
                    // Check both the entrance and the settled pose, including exact seeks to both instants.
                    double key=at[0]+1.5,settled=at[0]+9.5;string first=draw(key);
                    Check(game.Scene.ActorsDrawn>0,label+" missing actor");
                    Check(game.Scene.MovieObjects>0,label+" expected an AP2 layer behind the actor");
                    string visible=draw(settled);
                    foreach(double start in at){draw(start+.35);events++;}
                    if(song.Id==1580 && item.Kind=="MXM"){
                        var cuts=source.Stage.Where(e=>e.Kind=="EXBG" && (e.Value=="EX3_IN" || e.Value=="EX3_IN1")).ToArray();
                        Check(cuts.Length==2 && original.Background==83 && original.Models.Single().Contains("kureha_9thkac"),label+" dedicated cast and cut cues");
                        var stageFile=IfsArchive.Open(Path.Combine(root,"data","graphics","game_bg","gmbg_kac9th_kureha.ifs"));
                        var effect=new StageMovie(stageFile,"kac9th_kureha","bg_kureha_eff");
                        // The loop precedes the next scene. The installed asset supplies both the
                        // rewind and its destination, independently of the UI frame rate.
                        var position=effect.Segment("in2",2);
                        Check(position.LoopFrom==effect.Label("loop2") && position.LoopEnd<effect.Label("in3"),label+" authored effect loop");
                        Check(effect.Segment("in2",2+(position.LoopEnd-position.LoopFrom)/effect.Rate).Frame==position.Frame,
                            label+" exact seek one cycle later");
                        foreach(var cue in cuts){
                            string crossing=draw(cue.Time+.25);
                            Check(game.Scene.CutObjects>0,label+" cut crosses track");
                            draw(cue.Time+1.6);Check(game.Scene.CutObjects==0,label+" cut ends");
                            Check(crossing==draw(cue.Time+.25),label+" cut restored on rewind");
                        }
                    }
                    draw(0);Check(first==draw(key) && visible==draw(settled),label+" seeking back produces the same pixels");
                    GameScene.StageMode=1;var empty=draw(key);
                    Check(game.Scene.ActorsDrawn==0,label+" stage only");
                    string only=draw(settled);
                    Check(visible!=only && game.Scene.ActorsDrawn==0,label+" settled model is visible");
                    if(song.Id==2330)Check(first==empty,label+" off-canvas introduction");
                    else Check(first!=empty,label+" visible introduction");
                    GameScene.StageMode=0;Check(draw(key)!=empty,label+" stars only");
                    GameScene.StageMode=2;
                    tested++;Console.WriteLine("PASS "+label+(replay?" replay":" preview"));
                }
            }
            Check(tested>0,"no Live2D chart found");
            Console.WriteLine("PASS {0} charts, {1} entry/transition samples",tested,events);
        }
        [STAThread] static void Main(string[] args){
            SongAudio.MasterVolume=0; // Keep audio silent in this test process only.
            try{Run(args);}catch(Exception e){Console.WriteLine("FAIL "+e.GetType().FullName);try{Console.WriteLine(e.Message);}catch{}
                Console.WriteLine(new StackTrace(e,false).ToString());Environment.ExitCode=1;}
        }
        static void Run(string[] args){
            if(args.Length==2 && args[0]=="--workspace-guard"){WorkspaceGuard.Run(int.Parse(args[1]));return;}
            if(args.Length==2 && args[0]=="--background-library"){CheckBackgroundLibrary(args[1]);return;}
            if(args.Length==2 && args[0]=="--binding-library"){CheckBackgroundLibrary(args[1],true);return;}
            if(args.Length==2 && args[0]=="--stage-library"){CheckStageLibrary(args[1]);return;}
            if(args.Length==1 && args[0]=="--live-guard"){CheckLiveGuard();return;}
            if(args.Length==3 && args[0]=="--practice-library"){
                var all=Library.Read(args[1]).SelectMany(s=>s.Charts).ToArray();
                int passed=0;var failures=new System.Collections.Concurrent.ConcurrentQueue<string>();
                System.Threading.Tasks.Parallel.ForEach(all,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=4},item=>{
                    string tmp=Path.Combine(args[2],Guid.NewGuid().ToString("N")+".vox");
                    try{
                        var c=Readers.Load(item.Path);
                        int total=c.Measures.Length-1,first=Math.Max(1,total/2),last=Math.Min(total,first+3);
                        var crop=new PracticeChart(item.Path,c,first,last);crop.Write(tmp);
                        if(c.Notes.Any(n=>n.Time>=c.Measures[first-1] && n.Time<c.Measures[last])){
                            var cut=Readers.Load(tmp);
                            Check(cut.Notes.All(n=>n.Time>=0),"invalid sliced time");
                        }
                        Interlocked.Increment(ref passed);
                    }catch(Exception e){failures.Enqueue(Path.GetFileName(item.Path)+" "+e.Message);}
                    finally{File.Delete(tmp);}
                });
                foreach(var error in failures.Take(25))Console.WriteLine(error);
                Console.WriteLine("Cropped {0}/{1} indexed charts",passed,all.Length);Check(failures.IsEmpty,"practice corpus");return;
            }
            if(args.Length==2 && args[0]=="--practice-slot"){CheckPracticeSlot(args[1]);return;}
            if(args.Length==2 && (args[0]=="--game-fixture" || args[0]=="--grade-fixture")){
                string log=Path.Combine(args[1],"log.txt");
                Action<string> scene=line=>File.AppendAllText(log,"["+DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss")+"] I:"+line+"\r\n");
                Thread.Sleep(1500);
                string vox=Directory.GetFiles(Path.Combine(args[1],"data","music"),"*.vox",SearchOption.AllDirectories).Single();
                Action<string> gradeEvent=line=>File.AppendAllText(Path.Combine(args[1],"sdvx_accuracy.log"),
                    "["+DateTime.Now.ToString("HH:mm:ss.fff",System.Globalization.CultureInfo.InvariantCulture)+"] [sdvx_accuracy] "+line+"\r\n");
                using(var map=args[0]=="--grade-fixture"?System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(
                    @"Local\VoltexStudio.Judgments.1."+Process.GetCurrentProcess().Id,2097152):null){
                    if(map!=null){
                        gradeEvent("Loading chart: vox='/data/music/0001_fixture/0001_fixture_3e.vox', chart_end=8.0s");
                        Thread.Sleep(1200);scene("Attach: in DEMO_GAME");
                        Thread.Sleep(600);scene("Detach: in DEMO_GAME");Thread.Sleep(1100);
                    }
                    for(int i=0;i<2;i++){
                        long begin=Stopwatch.GetTimestamp();
                        using(var stream=File.OpenRead(vox))stream.ReadByte();
                        if(i==0 || map==null)scene("Attach: in ALTERNATIVE_GAME_SCENE");
                        if(map!=null)gradeEvent("Loading chart: vox='/data/music/0001_fixture/0001_fixture_3e.vox', chart_end=8.0s");
                        Thread.Sleep(7200);
                        if(map!=null)using(var view=map.CreateViewAccessor()){
                            var bytes=GradeFixtureBytes(vox,begin,Stopwatch.GetTimestamp(),6);
                            view.WriteArray(0,bytes,0,bytes.Length);
                        }
                        if(i==0 || map==null){scene("Detach: in ALTERNATIVE_GAME_SCENE");scene("Attach: in RESULT_SCENE");}
                        if(map!=null)gradeEvent("Entered Score / Result Screen (CResultScene::on_attach)");
                        Thread.Sleep(2700);
                    }
                }
                return;
            }
            if(args.Length==2 && (args[0]=="--auto-game" || args[0]=="--auto-grades")){
                bool native=args[0]=="--auto-grades";
                string bindingPath=ControllerBindings.FindFile();
                string root=args[1],music=Path.Combine(root,"data","music","0001_fixture");
                Directory.CreateDirectory(music);Directory.CreateDirectory(Path.Combine(root,"lazy"));
                if(!native)File.Copy(bindingPath,Path.Combine(root,"lazy","spicetools.xml"));
                else File.WriteAllText(Path.Combine(root,"lazy","spicetools.xml"),"<games/>");
                File.WriteAllText(Path.Combine(music,"0001_fixture_3e.vox"),"#FORMAT VERSION\n12\n#END\n#BEAT INFO\n001,01,00 4 4\n#END\n#BPM INFO\n001,01,00 120 4\n#END\n#TRACK3\n001,02,00 0 0\n005,01,00 0 0\n#END\n");
                Environment.SetEnvironmentVariable("VOLTEX_REPLAY_DIR",root);
                using(var process=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,(native?"--grade-fixture":"--game-fixture")+" \""+root+"\""){UseShellExecute=false,CreateNoWindow=true}))
                using(var recorder=new GameRecorder(false)){
                    var shortName=new StringBuilder(32768);
                    uint length=GetShortPathName(root,shortName,shortName.Capacity);
                    recorder.Watch(process,native && length>0 && length<shortName.Capacity?shortName.ToString():root);
                    Check(process.ExitCode==0,"game fixture exit");
                }
                var files=LocalTakes.List();
                Check(files.Length==2,"two same-chart stages, exactly once each: "+File.ReadAllText(GameRecorder.StatusFile));
                foreach(var path in files){
                    var take=LocalTakes.Open(path);
                    if(native){
                        Check(take.AutoTiming=="game" && !take.Estimated && take.Keys.Count==0 && take.SongId==1 &&
                            take.Notes.Any(n=>n.Lane==6 && n.Grade=="ERROR (MISS)"),"two private takes use game grades with no hand input");
                        continue;
                    }
                    Check(take.SongId==1 && take.Difficulty=="EXH" && take.KnobTrace.Count>0 && take.Keys.Count>0,"ETW chart, real HID and encrypted save");
                    Check(take.AutoTiming=="scene" && !take.Notes.Any(n=>n.Hit.HasValue),"no false timed misses when insufficient strikes");
                }
                Console.WriteLine(native?"PASS two automatic same-song native grade stages without a controller, encrypted reload":
                    "PASS two automatic game stages, exact file identification, repeat, real HID, encrypted reload");return;
            }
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
                            Console.WriteLine(reader.Status+" · "+string.Join(" + ",binding.Select(b=>b.Summary))+" · "+sample.Knobs.Left.Position.Value.ToString("P1")+" / "+sample.Knobs.Right.Position.Value.ToString("P1"));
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
            CheckGameViewport();
            CheckChipsOverFx();
            CheckStages(dir);
            CheckDeck();
            CheckHoldReleases();
            CheckComparison();
            CheckScrollSpeed();
            CheckLaneSpeed();
            CheckChartScroll(dir);
            CheckLaneCamera(dir);
            CheckReplayOpening();
            CheckPreviewChain(dir);
            CheckReplayChain();
            CheckGameGradeSnapshot();
            CheckSideLaserRibbon();
            CheckSoftwareOptions(args[0]);
            CheckComboMessages();
            var ix=new Song{Title="IX",Id=393,SearchKey="IX TAKA"};
            var mix=new Song{Title="Powerless Mix",Id=1,SearchKey="POWERLESS MIX"};
            ix.Charts.Add(new SongChart{Kind="MXM",Level=20});ix.Charts.Add(new SongChart{Kind="NOV",Level=6});
            mix.Charts.Add(new SongChart{Kind="EXH",Level=18});
            Check(Library.FindSongs(new[]{mix,ix},"Ⅸ",null,0).First()==ix &&
                Library.FindSongs(new[]{mix,ix},"ix",null,20).Single().Charts.Count==2,"exact song and song-level filtering");
            CheckLaserRibbon();
            CheckLaserFeedback();
            CheckAutoAlignment();
            File.WriteAllText(p,"#FORMAT VERSION\n12\n#END\n#BEAT INFO\n001,01,00 4 4\n002,01,00 3 4\n#END\n#BPM INFO\n001,01,00 120 4\n002,01,00 60 4\n#END\n#TRACK3\n001,02,00 0 0\n002,01,00 48 0\n003,01,00 0 0\n#END\n#TRACK1\n001,01,00 0.0 1\n001,02,00 1.0 2\n#END\n");
            var chart=Readers.Load(p);var keys=chart.Notes.Where(n=>n.Lane==0).ToList();
            Check(keys.Count==3 && keys[0].Time==.5 && keys[1].End==3 && keys[2].Time==5,"VOX clock / meter / hold");
            Check(chart.Notes.Any(n=>n.Segment && n.EndX==1),"Laser");
            string high=Path.Combine(dir,"resolution.vox");
            File.WriteAllText(high,File.ReadAllText(p).Replace("#BEAT INFO","#BEAT RESOLUTION\n240\n#END\n#BEAT INFO")
                .Replace("002,01,00 48 0","002,01,00 240 0").Replace("001,02,00 0 0","001,01,225 0 0"));
            var hires=Readers.Load(high);Check(hires.Notes.Any(n=>n.Lane==0 && Math.Abs(n.Time-.46875)<.000001) &&
                hires.Notes.Any(n=>n.Time==2 && n.End==3),"240-tick VOX");
            chart.RecordKeys(.475,1,false,true);chart.RecordKeys(.48,0,false,true);chart.RecordKeys(.49,1,false,true);
            Check(Math.Abs(keys[0].Offset.Value+25)<.0001 && chart.Actions.Last().Marker=="多按","signed timing / repeated input");
            chart.RecordKeys(.55,0,false,true);chart.RecordKeys(2,1,false,true);chart.RecordKeys(5,2,false,true);
            Check(!keys[1].Hit.HasValue && !keys[2].Hit.HasValue,"no chip judgment for hold or wrong lane");
            var estimate=chart.CopyForInput();
            estimate.RecordKeys(-.1,0,true);estimate.RecordKeys(.1,16,false);estimate.RecordKeys(.12,0,false);
            estimate.RecordKeys(.492,3,false);estimate.RecordKeys(.52,0,false);
            estimate.RecordKeys(2,1,false);estimate.RecordKeys(2.5,0,false);estimate.RecordKeys(2.65,1,false);estimate.RecordKeys(3.002,0,false);
            estimate.RecordKeys(5.03,1,false,true);estimate.RecordKeys(5.1,0,false,true);
            estimate.EndOfTake=5.2;estimate.HiSpeed=3.7;estimate.SongId=123;estimate.Difficulty="EXH";
            var turn=new Knobs{Left=new KnobState(.98f,1),Right=new KnobState(null,-1)};
            estimate.RecordKnobs(.8,turn);estimate.RecordKnobs(1.4,new Knobs());
            Environment.SetEnvironmentVariable("VOLTEX_REPLAY_DIR",dir);
            string csv=Path.Combine(dir,"game.csv");
            string saved=LocalTakes.Save(estimate,"test");
            Check(LocalTakes.List().Contains(saved) && !Encoding.UTF8.GetString(File.ReadAllBytes(saved)).Contains("ScopeEstimate"),"local encrypted replay");
            var back=LocalTakes.Open(saved);Check(back.Estimated && back.Replay && back.Notes.Count==4 &&
                Math.Abs(back.Notes.Single(n=>n.Offset.HasValue).Offset.Value-30)<.0001,"estimate round trip");
            Check(back.Keys.Count==estimate.Keys.Count && back.MaskAt(.495)==3 && back.MaskAt(.6)==0 && back.MaskAt(2.7)==1 &&
                back.Actions.Count==12 && back.Actions.Any(a=>a.Label.StartsWith("长条早松")) && back.Actions.Any(a=>a.Label.StartsWith("空按")) &&
                back.Actions.Any(a=>a.Label.StartsWith("长条中途")) && back.SongId==123 && back.HiSpeed==3.7,"raw edges, chords, empty press, hold, song and speed");
            var spans=back.PressesBetween(2.2,2.7);
            Check(spans.Any(k=>k.Lane==0 && !k.Press && k.Release && k.Start==2.2 && k.End==2.5) &&
                spans.Any(k=>k.Lane==0 && k.Press && !k.Release && k.Start==2.65 && k.End==2.7),"actual held intervals across viewport boundaries");
            var spanFrame=Frame.Decode(new Frame{Review=true,Presses=spans}.Encode());
            Check(spanFrame.Review && spanFrame.Presses.Length==2 && spanFrame.Presses[0].Release,"review HUD intervals");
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
            Check(rec.Notes[0].DisplayGrade(true)=="CRITICAL" && rec.Notes[2].DisplayGrade(true)=="S-CRITICAL" &&
                rec.Notes[2].DisplayGrade(false)=="CRITICAL" && rec.Notes[1].DisplayGrade(true)=="ERROR (MISS)","recorded grades");
            var imported=LocalTakes.Open(LocalTakes.Save(rec,"游戏判定"));
            Check(!imported.Estimated && imported.Notes[0].DisplayGrade(true)=="CRITICAL","saved source grades");
            var chip=new Note{Grade="估算",Offset=-20};Check(chip.DisplayGrade(true)=="S-CRITICAL" && chip.DisplayGrade(false)=="CRITICAL","strict display");
            chip.Offset=21;Check(chip.DisplayGrade(true)=="CRITICAL","strict boundary");chip.Offset=42;Check(chip.DisplayGrade(true)=="NEAR","near boundary");
            var missed=chart.CopyForInput();missed.MarkMisses(.7);Check(missed.Notes.Any(n=>n.Chip && n.DisplayGrade(false)=="ERROR (MISS)"),"unpressed chip");
            var preview=chart.TargetKnobsAt(.25);Check(preview.Left.Direction==1 && preview.Left.Position==.5f,"chart knob interpolation");
            string old=Path.Combine(dir,"last-take.csv");
            using(var legacy=File.Create(old))Readers.WriteRecord(estimate,legacy);
            bool denied=false;try{Readers.Load(old);}catch(FormatException){denied=true;}Check(denied,"private plain records cannot be imported");
            LocalTakes.MigrateLast();Check(!File.Exists(old) && LocalTakes.List().Length==3,"legacy migration");
            byte[] modified=File.ReadAllBytes(saved);modified[modified.Length-4]^=8;File.WriteAllBytes(saved,modified);
            denied=false;try{LocalTakes.Open(saved);}catch(InvalidDataException){denied=true;}Check(denied,"modified private record refused");
            string id=Guid.NewGuid().ToString("N");
            using(var sender=new FrameChannel(id,true))using(var receiver=new FrameChannel(id,false)){
                sender.Write(new Frame{Time=1.5,Source="test",Strict=true,KnobTargets=true,Notes=rec.Notes,Mask=4,ScrollSpeed=2,Knobs=turn});
                var received=receiver.Read();Check(received.Strict && received.KnobTargets && received.Time==1.5 && received.Mask==4 && received.Notes[0].Offset==-20 &&
                    Math.Abs(received.Ahead-1.3)<1e-9 && Math.Abs(received.Behind-.275)<1e-9 && received.Knobs.Same(turn) && receiver.Read()==null,"IPC / scroll / knobs");
            }
            byte[] v=Encoding.ASCII.GetBytes("Plaintext");new SpiceCipher("Key").Transform(v,v.Length);
            Check(BitConverter.ToString(v)=="BB-F3-16-E8-D9-40-AF-0A-D3","RC4 test vector");
            Peer("");Peer("private-test");Peer("private-test",true);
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
        // Messages other than key presses may carry a handle or pointer in wParam that does not fit an int; the drop-down
        // must pass them on, as a 64-bit wParam once raised OverflowException while a demo opened.
        static void CheckComboMessages(){
            Exception failure=null;
            System.Threading.ThreadExceptionEventHandler caught=(s,e)=>failure=e.Exception;
            System.Windows.Forms.Application.ThreadException+=caught;
            try{
                using(var combo=new GameCombo()){
                    combo.Items.Add("A");combo.CreateControl();
                    SendMessage(combo.Handle,0,new IntPtr(0x1234567890L),IntPtr.Zero); // WM_NULL
                }
            }finally{System.Windows.Forms.Application.ThreadException-=caught;}
            Check(failure==null,"drop-down rejects a 64-bit wParam: "+(failure==null?"":failure.Message));
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
        static void CheckSoftwareOptions(string temp){
            string previous=Environment.GetEnvironmentVariable("VOLTEX_REPLAY_DIR");
            string root=Path.Combine(temp,"software-settings"),folder=Path.Combine(root,"Replays");
            Directory.CreateDirectory(folder);Environment.SetEnvironmentVariable("VOLTEX_REPLAY_DIR",root);
            try{
                var options=SoftwareOptions.Load();Check(options.RecordReplay && !options.OpenWithGame && options.ReplayLimit==0 && !options.UnlimitedFrames &&
                    options.Volume==35 && options.StageMode==2,"factory software options");
                Check(SongAudio.MciVolume(0)==0 && SongAudio.MciVolume(50)==250 && SongAudio.MciVolume(100)==1000 && SongAudio.MciVolume(50,0.75)<250,"perceptual volume curve attenuates mid-range and preview");
                SongAudio.MasterVolume=28;SongAudio.SaveMasterVolume();
                Check(SoftwareOptions.Load().Volume==28,"global master volume persists across reloads");
                foreach(string legacy in new[]{"recordReplay=1","frameLimit=invalid"}){
                    File.WriteAllText(Path.Combine(root,"software-options.txt"),legacy);
                    Check(!SoftwareOptions.Load().UnlimitedFrames,"old and invalid frame settings default to 120");
                }
                foreach(string invalid in new[]{"volume=300","volume=-5","volume=x"}){
                    File.WriteAllText(Path.Combine(root,"software-options.txt"),invalid);
                    Check(SoftwareOptions.Load().Volume==35,"invalid volume falls back to gentle default");
                }
                for(int i=0;i<55;i++)File.WriteAllText(Path.Combine(folder,i.ToString("D3")+".take"),"fixture");
                LocalTakes.TrimToLimit();Check(LocalTakes.List().Length==55,"unlimited by default");
                options.OpenWithGame=true;options.RecordReplay=false;
                foreach(int cap in new[]{50,20}){
                    options.UnlimitedFrames=cap==50;options.ReplayLimit=cap;options.Volume=cap==50?0:85;options.StageMode=cap==50?1:0;options.Save();var read=SoftwareOptions.Load();
                    Check(read.OpenWithGame && !read.RecordReplay && read.ReplayLimit==cap && read.UnlimitedFrames==options.UnlimitedFrames &&
                        read.Volume==options.Volume && read.StageMode==options.StageMode,"software settings round trip");
                    LocalTakes.TrimToLimit();
                    Check(LocalTakes.List().Length==cap && Path.GetFileName(LocalTakes.List().Last())==(55-cap).ToString("D3")+".take","keep most recent saves");
                }
                Directory.CreateDirectory(Path.Combine(root,"PracticeAudio"));File.WriteAllText(Path.Combine(root,"PracticeAudio","sample.2dx"),"audio");
                Maintenance.ClearProfile(root,true);
                Check(LocalTakes.List().Length==20 && SoftwareOptions.Load().ReplayLimit==0 && !SoftwareOptions.Load().UnlimitedFrames && File.Exists(Path.Combine(root,"PracticeAudio","sample.2dx")),"factory reset retains replay audio");
                Maintenance.ClearProfile(root,false);Check(!Directory.Exists(root),"explicit full data removal");
            }finally{Environment.SetEnvironmentVariable("VOLTEX_REPLAY_DIR",previous);}
        }
        static void CheckLiveGuard(){
            using(var game=GameRecorder.FindGame()){
                Check(game!=null,"SDVX must be running");
                var xml=new System.Xml.XmlDocument{XmlResolver=null};xml.Load(ControllerBindings.FindFile(GameRecorder.GameRoot(game)));
                var options=xml.SelectSingleNode("//game[@name='Sound Voltex']/options");
                int port=int.Parse(options.SelectSingleNode("option[@name='api']/@value").Value);
                string password=options.SelectSingleNode("option[@name='apipass']/@value").Value;
                Func<string,bool[]> inputs=module=>{
                    using(var socket=new TcpClient("127.0.0.1",port)){
                        socket.ReceiveTimeout=1500;var cipher=string.IsNullOrEmpty(password)?null:new SpiceCipher(password);
                        int id=0;var rows=SpiceReader.Request(socket.GetStream(),cipher,new JavaScriptSerializer(),ref id,module);
                        return rows.Cast<System.Collections.IList>().Where(r=>module=="analogs" || Chart.Lanes.Take(6).Contains((string)r[0]) ||
                            (string)r[0]=="Start" || ((string)r[0]).StartsWith("VOL-")).Select(r=>(bool)r[2]).ToArray();
                    }
                };
                Func<bool[]> audio=()=>{
                    var mutes=new List<bool>();
                    using(var devices=new NAudio.CoreAudioApi.MMDeviceEnumerator())
                    foreach(var endpoint in devices.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render,NAudio.CoreAudioApi.DeviceState.Active))using(endpoint){
                        var sessions=endpoint.AudioSessionManager.Sessions;
                        for(int i=0;i<sessions.Count;i++)using(var s=sessions[i])if(s.GetProcessID==game.Id)mutes.Add(s.SimpleAudioVolume.Mute);
                    }
                    return mutes.ToArray();
                };
                var btn=inputs("buttons");var axes=inputs("analogs");var sound=audio();
                Check(btn.Length>=7 && axes.Length==2 && sound.Length>0,"SDVX input and audio sessions");
                using(var window=new System.Windows.Forms.Form{Text="工作台联动测试",ShowInTaskbar=false})
                using(var guard=new WorkspaceGuard()){
                    window.Show();window.Activate();System.Windows.Forms.Application.DoEvents();
                    foreach(int flags in new[]{3,2,1,0,3,0}){
                        guard.Update(flags==0?0:WorkspaceGuard.VisibleWindow|flags);
                        bool ok=false;
                        for(int i=0;i<28 && !ok;i++){
                            System.Windows.Forms.Application.DoEvents();Thread.Sleep(125);
                            ok=((flags&1)!=0?inputs("buttons").All(v=>v) && inputs("analogs").All(v=>v):inputs("buttons").SequenceEqual(btn) && inputs("analogs").SequenceEqual(axes)) &&
                                ((flags&2)!=0?audio().All(v=>v):audio().SequenceEqual(sound));
                        }
                        Check(ok,"input/audio transitions "+flags+" "+guard.Status(flags));
                    }
                }
                Console.WriteLine("PASS live spice2x: "+btn.Length+" controls, "+axes.Length+" encoders, "+sound.Length+" audio sessions; both independent switches and restore.");
            }
        }
        static void CheckPracticeSlot(string root){
            string original=Path.Combine(root,"edge-test.vox"),clipped=Path.Combine(root,"cut.vox");
            File.WriteAllText(original,"#FORMAT VERSION\n12\n#END\n#BEAT INFO\n001,01,00 4 4\n#END\n"+
                "#BPM INFO\n001,01,00 120 4\n002,03,00 240 4\n#END\n#END POSITION\n004,01,00\n#END\n"+
                "#TRACK1\n001,01,00 0 1 0 0\n004,01,00 1 2 0 0\n#END\n"+
                "#TRACK3\n001,04,00 288 0\n003,01,00 0 0\n#END\n"+
                "#LOCKED_SPCONTROLER\n001,01,00 SpecialN 0 0 EXMC_LABEL 5 i1\n001,02,00 SpecialN 0 0 EXMC_LABEL 5 i2\n"+
                "002,03,08  SpecialN 0 0 EXMC_LABEL 5 i3 // payload\n003,01,00 SpecialN 0 0 EXMC_LABEL 5 i4\n#END\n"+
                "#FUTURE EVENTS\n002,02,12  cue\tdata // retained\n003,01,00 at_end\n#END\n#STATIC TABLE\nmetadata\n#END\n");
            var edgeChart=Readers.Load(original);
            new PracticeChart(original,edgeChart,2,2).Write(clipped);
            var edgeCut=Readers.Load(clipped);
            string written=File.ReadAllText(clipped);
            Check(written.Contains("001,01,00 SpecialN 0 0 EXMC_LABEL 5 i2") && !written.Contains(" 5 i1") &&
                written.Contains("002,03,08  SpecialN 0 0 EXMC_LABEL 5 i3 // payload") && !written.Contains(" 5 i4") &&
                written.Contains("002,02,12  cue\tdata // retained") && !written.Contains("at_end") && written.Contains("metadata"),"control state, timed extensions, payload and exclusive end");
            var disk=Path.Combine(root,"离线磁盘");
            Directory.CreateDirectory(Path.Combine(disk,"other rhythm","data","music"));
            var offline=Path.Combine(disk,"cabinet collection","renamed","content package");
            Directory.CreateDirectory(Path.Combine(offline,"data","music","0001_song"));Directory.CreateDirectory(Path.Combine(offline,"modules"));
            File.Copy(original,Path.Combine(offline,"data","music","0001_song","0001_song_3e.vox"));
            File.WriteAllText(Path.Combine(offline,"modules","soundvoltex.dll"),"fixture");
            Check(Installation.SearchDisk(new[]{disk},CancellationToken.None)==offline && Installation.Nearby(Path.Combine(offline,"modules"))==offline,
                "offline discovery under arbitrary directories, ignoring an unrelated game");
            bool cancelled=false;try{Installation.SearchDisk(new[]{disk},new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled,"installation search cancellation");
            var laser=edgeCut.Notes.Single(n=>n.Segment);var hold=edgeCut.Notes.Single(n=>!n.Segment);
            Check(Math.Abs(laser.X-1.0/3)<.00001 && Math.Abs(laser.EndX-2.0/3)<.00001,"both laser boundaries interpolate normalized positions");
            Check(Math.Abs(hold.Time-2)<.0001 && Math.Abs(hold.End-3.5)<.0001,"crossing hold clipped at A and B through BPM change; chip at B excluded");
            string installed=Library.DefaultRoot();
            var songs=Library.Read(installed);
            Directory.CreateDirectory(Path.Combine(root,"data","music"));Directory.CreateDirectory(Path.Combine(root,"data","others"));
            Directory.CreateDirectory(Path.Combine(root,"modules"));File.WriteAllText(Path.Combine(root,"modules","ifs_hook.dll"),"fixture");
            var meta=new System.Xml.XmlDocument{XmlResolver=null};meta.LoadXml("<mdb><music id='2450'/></mdb>");
            bool initial=true;
            foreach(string ext in new[]{".s3v",".2dx","2393"}){
                var song=ext=="2393"?songs.FirstOrDefault(s=>s.Id==2393):songs.First(s=>s.Charts.Any(c=>c.Audio!=null && c.Audio.EndsWith(ext)));
                if(song==null)continue;
                var item=ext=="2393"?song.Charts.First(c=>c.Kind=="EXH"):song.Charts.First(c=>c.Audio!=null && c.Audio.EndsWith(ext));
                var q=meta.CreateElement("music");q.SetAttribute("id",song.Id.ToString());q.InnerXml="<info><ascii>fixture</ascii><title_name>Fixture</title_name></info><difficulty><novice><difnum>10</difnum></novice></difficulty>";
                meta.DocumentElement.AppendChild(q);meta.Save(Path.Combine(root,"data","others","music_db.xml"));
                var chart=Readers.Load(item.Path);int first=ext=="2393"?70:5,last=ext=="2393"?125:15;
                Check(PracticeSlot.Apply(root,song,item,chart,first,last)==initial,"practice slot create and re-use");initial=false;
                var dest=Path.Combine(root,"data_mods",PracticeSlot.Layer);
                if(ext=="2393"){
                    string sliceText=File.ReadAllText(Directory.GetFiles(dest,"*_1n.vox",SearchOption.AllDirectories).Single());
                    Check(sliceText.Contains("#LOCKED_SPCONTROLER") && sliceText.Contains("010,03,24"),"2393 EXH 70-125 extended controller timing");
                }
                var output=Readers.Load(Directory.GetFiles(dest,"*_1n.vox",SearchOption.AllDirectories).Single());
                var crop=new PracticeChart(item.Path,chart,first,last);double from=chart.Measures[first-1],until=chart.Measures[last];
                var expected=chart.Notes.Where(n=>n.Chip && n.Time>=from-.00001 && n.Time<until-.00001).ToArray();
                var actual=output.Notes.Where(n=>n.Chip).ToArray();
                Check(expected.Length==actual.Length && expected.Zip(actual,(l,r)=>l.Lane==r.Lane && Math.Abs(l.Time-from+crop.Lead-r.Time)<.001).All(v=>v),"practice chip timing and lanes");
                string archive=Directory.GetFiles(dest,"*.2dx",SearchOption.AllDirectories).First(p=>!p.EndsWith("_pre.2dx"));
                using(var player=new SongAudio()){player.Open(archive);Check(Math.Abs(player.Length-(until-from+crop.Lead+.4))<.15,"practice audio sync/length "+player.Length);}
                string cache=Path.Combine(root,"data_mods","_cache","others","music_db.xml");
                Directory.CreateDirectory(Path.GetDirectoryName(cache));
                File.WriteAllText(cache,"<mdb/>");
                Check(PracticeSlot.InMergedIndex(root)==false,"existing slot absent from game's merged index");
                File.Copy(Path.Combine(dest,"others","music_db.merged.xml"),cache,true);
                Check(PracticeSlot.InMergedIndex(root)==true,"existing slot registered in game's merged index");
                File.Delete(cache);Check(!PracticeSlot.InMergedIndex(root).HasValue,"unknown cache is not a confirmed registration");
                if(ext==".2dx")CheckPracticeFeedback(root,song,item,chart);
                Console.WriteLine("PASS "+ext+" -> native 2DX, chart slice, and reusable practice song");
            }
        }
        static IEnumerable<System.Windows.Forms.Control> Descendants(System.Windows.Forms.Control c){
            foreach(System.Windows.Forms.Control child in c.Controls){yield return child;foreach(var nested in Descendants(child))yield return nested;}
        }
        static void CheckPracticeFeedback(string root,Song song,SongChart item,Chart chart){
            string module=Path.Combine(root,"modules","ifs_hook.dll");
            File.Delete(module); // Only the placeholder in the temporary test installation.
            Exception failure=null;
            using(var box=new PracticeDialog(root,song,item,chart,SystemFonts.MessageBoxFont,true)){
                box.Opacity=0;box.ShowInTaskbar=false;box.StartPosition=System.Windows.Forms.FormStartPosition.Manual;
                box.Location=new Point(-10000,-10000);
                box.Shown+=async delegate{
                    try{
                        var apply=Descendants(box).OfType<System.Windows.Forms.Button>().Single(c=>c.Text=="应用到游戏");
                        foreach(bool retry in new[]{false,true}){
                            if(retry)File.WriteAllText(module,"fixture");
                            apply.PerformClick();
                            Check(!apply.Enabled && box.Writing,"apply gives immediate feedback");
                            var watch=Stopwatch.StartNew();
                            while(box.Writing && watch.ElapsedMilliseconds<20000)await System.Threading.Tasks.Task.Delay(20);
                            Check(!box.Writing && box.Visible && apply.Enabled,"result remains in open practice dialog");
                            if(!retry)Check(apply.Text=="重试写入" && box.Summary.Contains("LayeredFS"),"failure reason and retry");
                        }
                        Check(apply.Text=="切到游戏" && box.Summary.Contains("1–8") && Descendants(box).Any(c=>c.Text.Contains("LEVEL 1")),"successful apply retains range and game steps");
                        Descendants(box).OfType<BarStepper>().Single(n=>n.AccessibleName=="结束小节").Value=7;
                        Check(apply.Text=="应用到游戏" && box.Summary==null,"changed range can be applied again");
                    }catch(Exception e){failure=e;}finally{box.Close();}
                };
                box.ShowDialog();
            }
            if(failure!=null)throw failure;
        }
        static void CheckAutoAlignment(){
            long hz=Stopwatch.Frequency,start=Stopwatch.GetTimestamp();
            var stage=new AutoTake(start);var notes=new List<Note>();
            stage.Receive(new Sample{Stamp=start,Mask=0,Baseline=true});
            for(int i=0;i<60;i++){
                int key=(i*i+3*i/2)%6;double t=1.0+i*.287+(i%7)*.037+(i%11)*.019;
                var n=new Note{Time=t,End=t,Lane=key};notes.Add(n);
                if(i%11==0)continue;
                long down=start+(long)((5.73+t+(i%3-1)*.018)*hz);
                stage.Receive(new Sample{Stamp=down,Mask=1<<key});stage.Receive(new Sample{Stamp=down+hz/30,Mask=0});
            }
            var chart=stage.Build(new Chart("自动对时",notes,false),start+30*hz);
            Check(chart.AutoTiming=="matched" && chart.Notes.Count(n=>n.Offset.HasValue)>45 &&
                chart.Notes.Where(n=>n.Offset.HasValue).All(n=>Math.Abs(n.Offset.Value)<23),"robust automatic timing despite missing the first key");
        }
        static void CheckDeck(){
            using(var view=new Highway{Size=new Size(420,640)})
            using(var image=new Bitmap(view.Width,view.Height)){
                var lanes=Highway.TrackLanes(view.ClientSize);
                Func<int,Color> lamp=lane=>{var b=Highway.LampBox(lanes,lane);return image.GetPixel((int)(b.Left+b.Width/2),(int)(b.Top+b.Height/2));};
                // Both rails are searched across the lanes for the colour of each turn direction.
                Func<int,Color,bool> turning=(side,colour)=>{
                    int row=(int)Math.Round(Highway.RailRow(lanes,side));
                    for(int y=row-4;y<=row+4;y++)for(int x=(int)lanes.Left;x<(int)lanes.Right;x++)
                        if(image.GetPixel(x,y).ToArgb()==colour.ToArgb())return true;
                    return false;
                };
                var frame=new Frame{Mask=63,Knobs=new Knobs{Left=new KnobState(.5f,-1),Right=new KnobState(.5f,1)}};
                view.Current=frame;view.DrawToBitmap(image,view.ClientRectangle);
                Check(turning(0,Palette.TurnLeft) && turning(1,Palette.TurnRight) && !turning(0,Palette.TurnRight) && !turning(1,Palette.TurnLeft),
                    "two distinct turn indicators on the knob rails");
                for(int i=0;i<4;i++)Check(lamp(i).ToArgb()==Palette.Text.ToArgb(),"four lit BT lamps under their lanes");
                var litFx=lamp(4);
                Check(litFx.R>200 && litFx.R>litFx.G+60 && litFx.G>litFx.B+60 && lamp(5)==litFx,"two lit FX lamps");
                frame.Mask=0;view.Current=frame;view.DrawToBitmap(image,view.ClientRectangle);
                Check(lamp(0).ToArgb()!=Palette.Text.ToArgb() && lamp(4)!=litFx,"button releases clear the deck");
                var song=new Chart("Automatic controller",new List<Note>{
                    new Note{Lane=0,Time=1,End=1},new Note{Lane=0,Time=1.05,End=1.05},
                    new Note{Lane=1,Time=1,End=1.6},new Note{Lane=4,Time=1,End=1.3},
                    new Note{Lane=5,Time=1,End=1},new Note{Lane=3,Time=1.2,End=1.2,Tick=true},
                    new Note{Lane=6,Time=1,End=1.6,X=.9f,EndX=.2f,Segment=true},
                    new Note{Lane=7,Time=1,End=1.6,X=.2f,EndX=.9f,Segment=true}},false);
                var demo=new Frame{PreviewChart=song,KnobTargets=true,Notes=song.Notes};
                Check(demo.ButtonMaskAt(.99)==0 && demo.ButtonMaskAt(1)==51 && demo.ButtonMaskAt(1.04)==50 &&
                    demo.ButtonMaskAt(1.05)==51 && demo.ButtonMaskAt(1.2)==18 && demo.ButtonMaskAt(1.3)==2 &&
                    demo.ButtonMaskAt(1.6)==0 && demo.ButtonMaskAt(1.2)==18,"chords, distinct repeated chips, hold and seek");
                demo.Time=1.2;view.Current=demo;view.DrawToBitmap(image,view.ClientRectangle);
                Check(lamp(1).ToArgb()==Palette.Text.ToArgb() && lamp(0).ToArgb()!=Palette.Text.ToArgb() &&
                    lamp(4)==litFx && lamp(5)!=litFx,"automatic BT and FX on the rendered deck");
                Check(turning(0,Palette.TurnLeft) && turning(1,Palette.TurnRight),"both automatic knob directions on the rendered deck");
                demo.Time=.99;view.DrawToBitmap(image,view.ClientRectangle);
                Check(lamp(1).ToArgb()!=Palette.Text.ToArgb() && lamp(4)!=litFx,"seek before hold clears the deck");
                Check(song.Keys.Count==0 && song.Actions.Count==0,"preview never records its simulated presses");
                song.RecordKeys(1,8,true);
                Check(new Frame{ReplayChart=song}.ButtonMaskAt(1.2)==8,"replay deck uses recorded inputs");
            }
        }
        // Holds are judged by their ticks, as the chain count is: a long hold's last one or two ticks are not judged, and
        // holds that meet end to end on a lane are one hold.
        static void CheckHoldReleases(){
            // 120 BPM by default: a 1–5 s hold has ticks every quarter beat from beat 2 to 9.75; the last two are not
            // judged, so the last judged tick is at beat 9.25, 4.625 s.
            Func<double,KeyAction> releaseAt=t=>{
                var chart=new Chart("长条松手",new List<Note>{new Note{Lane=0,Time=1,End=5}},true){Estimated=true,EndOfTake=6};
                chart.RecordKeys(0,0,true);chart.RecordKeys(1,1,false);chart.RecordKeys(t,0,false);
                return chart.Actions.Last();
            };
            var late=releaseAt(4.7);
            Check(!late.Down && !late.Problem && late.Label=="长条松开" && late.TargetTime==5,"release after the last judged tick is not an early release");
            var early=releaseAt(4.5);
            Check(early.Problem && early.Marker=="早松" && early.Label=="长条早松" && early.TargetTime==5,"release before the last judged tick is an early release");
            // Two holds meeting end to end: one press held through both.
            var first=new Note{Lane=1,Time=1,End=2};var second=new Note{Lane=1,Time=2,End=3};
            var joined=new Chart("相接长条",new List<Note>{first,second},true){Estimated=true,EndOfTake=4};
            joined.RecordKeys(0,0,true);joined.RecordKeys(1,2,false);joined.RecordKeys(3,0,false);
            var release=joined.Actions.Last();
            Check(!joined.MissedHead(second,4) && !joined.MissedButton(second,4) && !joined.MissedHead(first,4),"the joined hold has no second head to miss");
            Check(!release.Problem && release.Label=="长条松开" && release.TargetTime==3,"release is measured against the end of the joined hold");
            Check(joined.Actions.Count==2 && !joined.Actions.Any(a=>a.Problem),"holding through the joint makes no problem action");
            // Released at the joint without pressing again: the second part's ticks are missed, not a second head.
            var cut=new Chart("相接长条",new List<Note>{new Note{Lane=1,Time=1,End=2},new Note{Lane=1,Time=2,End=3}},true){Estimated=true,EndOfTake=4};
            cut.RecordKeys(0,0,true);cut.RecordKeys(1,2,false);cut.RecordKeys(2,0,false);
            Check(cut.Actions.Last().Problem && cut.Actions.Last().Marker=="早松" && !cut.MissedHead(cut.Notes[1],4),"letting go at the joint is an early release of the joined hold");
        }
        static void CheckComparison(){
            var adjacent=new Chart("相邻键位",new List<Note>{new Note{Lane=0,Time=1,End=1}},true){Estimated=true,EndOfTake=2};
            adjacent.RecordKeys(0,0,true);adjacent.RecordKeys(1,2,false);
            using(var record=new MemoryStream()){
                Readers.WriteRecord(adjacent,record);record.Position=0;
                var reopened=Readers.ReadCsv(record,adjacent.Title,true);
                var extra=reopened.Actions.Single();
                Check(extra.Lane==1 && extra.Marker=="多按" && extra.Problem && !extra.TargetTime.HasValue &&
                    reopened.MissedButton(reopened.Notes.Single(),2),"a neighboring extra press and the original lane omission stay distinct after loading");
            }
            var early=new Note{Lane=0,Time=1.5,End=1.5};
            var missed=new Note{Lane=3,Time=1.5,End=1.5};
            var hold=new Note{Lane=4,Time=1.7,End=2};
            var nearbyChip=new Note{Lane=4,Time=1.77,End=1.77};
            var afterTake=new Note{Lane=1,Time=3,End=3};
            var chart=new Chart("双轨测试",new List<Note>{early,missed,hold,nearbyChip,afterTake},false){
                EndOfTake=2.8,Tempo=new TempoMap(new TempoPoint{Bpm=120},new TempoPoint{Time=1.45,Bpm=240})};
            const double earlyPress=1.445;
            chart.RecordKeys(0,0,true);chart.RecordKeys(earlyPress,1,false,true);chart.RecordKeys(1.53,0,false,true);
            chart.RecordKeys(1.71,16,false,true);chart.RecordKeys(1.9,0,false,true);
            chart.RecordKeys(2.15,2,false,true);chart.RecordKeys(2.2,0,false,true);
            var f=new Frame{Time=1.4,Review=true,HiSpeed=2,Tempo=chart.Tempo,Notes=chart.Notes};
            f.ReadInputTrack(chart,false);
            var remote=Frame.Decode(f.Encode());
            Check(remote.HasKeys && remote.CaptureEnd==chart.EndOfTake && remote.InputEdges.Length==f.InputEdges.Length &&
                remote.MissedHeads.Any(n=>n.Time==1.77) && remote.InputEdges.Any(a=>a.Marker=="早松" && a.TargetTime==2),
                "overlay receives identical input and miss annotations");
            Check(f.InputEdges.Any(a=>a.Marker=="多按" && a.Time==2.15) &&
                f.InputEdges.Any(a=>a.Marker=="早松" && a.TargetTime==2) &&
                f.MissedHeads.SetEquals(new[]{missed,nearbyChip}) && !nearbyChip.Hit.HasValue,
                "extra, missed, early release and single target per physical press");
            var live=new Frame{Time=1.47,Tempo=chart.Tempo,HiSpeed=2,Notes=chart.Notes};
            live.ReadInputTrack(chart,true);
            Check(live.Presses.Length==1 && live.Presses[0].Start==earlyPress && live.Presses[0].End==1.47 &&
                !live.Presses[0].Release && live.MissedHeads.Count==0,"live trace ends at playhead");
            using(var view=new Highway{Size=new Size(600,640)})
            using(var image=new Bitmap(view.Width,view.Height)){
                view.Current=f;view.DrawToBitmap(image,view.ClientRectangle);
                // Locate the two track backgrounds (lanes plus laser margins) and the common judgment line in the actual drawing.
                var rails=new List<int>();bool inside=false;
                for(int x=0;x<image.Width;x++){
                    bool next=image.GetPixel(x,33).ToArgb()!=Palette.Bg.ToArgb();
                    if(next!=inside){rails.Add(x);inside=next;}
                }
                Check(rails.Count==4 && rails[1]-rails[0]==rails[3]-rails[2] &&
                    Math.Abs(rails[0]+rails[1]-view.Width)<=2,"central chart above controller and equally scaled side track");
                int judge=Enumerable.Range(31,440).First(y=>image.GetPixel(300,y).ToArgb()==Palette.Mint.ToArgb());
                Func<double,int> row=t=>(int)Math.Round(judge-(f.Units(t)-f.Units(f.Time))*(judge-31)/8);
                int margin=(int)Highway.LaserMargin(Highway.TrackLanes(view.ClientSize).Width);
                int width=rails[1]-rails[0]-2*margin,main=rails[0]+margin,input=rails[2]+margin,a=input+width/8,d=input+7*width/8;
                var targetPixel=image.GetPixel(main+width/8,row(1.5));
                Check(Math.Abs(row(1.5)-row(earlyPress))>=5 &&
                    image.GetPixel(a,row(earlyPress)).ToArgb()==Palette.Blue.ToArgb() &&
                    targetPixel.R>170 && Math.Abs(targetPixel.B-targetPixel.R)<12,
                    "early input and target occupy their respective timestamps across a BPM change");
                Func<Color,bool> red=c=>c.R>c.G+45 && c.R>c.B+40;
                int missRow=row(1.5);
                Check(red(image.GetPixel(d,missRow)) && !f.Presses.Any(p=>p.Lane==3),
                    "a missed BT has a cap at its target time without a recorded press");
                using(var unmarked=new Bitmap(view.Width,view.Height)){
                    var markers=f.MissedButtons;
                    f.MissedButtons=new Note[0];view.DrawToBitmap(unmarked,view.ClientRectangle);
                    f.MissedButtons=markers;
                    foreach(var note in new[]{missed,nearbyChip}){
                        bool fx=note.Lane>=4;int py=row(note.Time),cx=fx?input+width/4:d;
                        Func<int,int,bool> marked=(x,y)=>image.GetPixel(x,y)!=unmarked.GetPixel(x,y);
                        int markedWidth=Enumerable.Range(input,width).Count(x=>marked(x,py));
                        // The cap is 0.66 (BT) or 1.84 (FX) lanes wide and 4 px high; its dashed outline adds about a pixel.
                        const int halfHeight=2;
                        Check(Math.Abs(markedWidth-(width*(fx?1.84:.66)/4+1))<=2 &&
                            marked(cx,py) && marked(cx,py+halfHeight-1) && !marked(cx,py+halfHeight+2),
                            "miss marker follows its BT or FX cap width and thickness, even over a held key");
                    }
                }
                Check(Enumerable.Range(missRow-24,13).Any(py=>Enumerable.Range(d-10,21).Count(px=>red(image.GetPixel(px,py)))>=3),
                    "a missed button has a red caption above its block");
                Func<Color,bool> amber=c=>c.R>c.G+25 && c.G>c.B+15;
                Check(amber(image.GetPixel(main+width/8,row(1.85))) && image.GetPixel(main+width/8,row(1.85))!=image.GetPixel(a,row(1.85)),
                    "the main track draws the chart hold, the input track the recorded press");
                foreach(var side in new[]{InputSide.Right,InputSide.Left}){
                    live.Side=side;
                    view.Current=Frame.Decode(live.Encode());view.DrawToBitmap(image,view.ClientRectangle);
                    Check(image.GetPixel(300,33).ToArgb()!=Palette.Bg.ToArgb() &&
                        image.GetPixel(a,33).ToArgb()==Palette.Bg.ToArgb() &&
                        image.GetPixel(view.Width-1-a,33).ToArgb()==Palette.Bg.ToArgb(),
                        "live play shows only the centered main track for either saved side");
                }
                view.Current=f;
                foreach(var side in new[]{InputSide.Left,InputSide.Hidden}){
                    f.Side=side;view.DrawToBitmap(image,view.ClientRectangle);
                    Check(Frame.Decode(f.Encode()).Side==side &&
                        image.GetPixel(main+width/8,row(1.5))==targetPixel &&
                        image.GetPixel(a,row(earlyPress)).ToArgb()==Palette.Bg.ToArgb(),"switch side without moving central chart");
                    int leftInput=view.Width-rails[3]+margin+width/8;
                    Check(image.GetPixel(leftInput,row(earlyPress)).ToArgb()==(side==InputSide.Left?Palette.Blue:Palette.Bg).ToArgb(),
                        "left input track or hidden");
                }
                foreach(bool slope in new[]{false,true}){
                    f.Side=InputSide.Right;f.Perspective=slope;f.ClockRate=.97;
                    var alternate=Frame.Decode(f.Encode());
                    Check(alternate.Perspective==slope && alternate.ClockRate==.97,"replay projection and clock transport");
                    alternate.Mask=63;alternate.Knobs=new Knobs{Left=new KnobState(.9f,-1),Right=new KnobState(.1f,1)};
                    alternate.Presses=new KeySpan[0];alternate.InputEdges=new KeyAction[0];
                    view.Current=f;view.DrawToBitmap(image,view.ClientRectangle);
                    using(var other=new Bitmap(view.Width,view.Height)){
                        view.Current=alternate;view.DrawToBitmap(other,view.ClientRectangle);
                        bool changed=false;
                        for(int y=36;y<judge+8;y+=2)for(int x=rails[0];x<rails[1];x+=2){
                            Check(image.GetPixel(x,y)==other.GetPixel(x,y),"raw actions appeared on main replay track");
                            int sideX=x+rails[2]-rails[0];if(image.GetPixel(sideX,y)!=other.GetPixel(sideX,y))changed=true;
                        }
                        Check(changed,"side track reflects actual input in both projections");
                    }
                }
                // Legacy wire frames can still carry the retired view flag. Render them as straight replays.
                f.Side=InputSide.Hidden;f.Perspective=true;view.Current=f;view.DrawToBitmap(image,view.ClientRectangle);
                using(var flat=new Bitmap(view.Width,view.Height)){
                    f.Perspective=false;view.DrawToBitmap(flat,view.ClientRectangle);
                    for(int y=32;y<judge+10;y+=5)for(int x=25;x<view.Width-25;x+=5)
                        Check(flat.GetPixel(x,y)==image.GetPixel(x,y),"retired replay camera uses straight projection");
                }
            }
        }
        static void CheckFullscreenLayout(){
            var cabinet=new Size(1080,1920);
            foreach(var size in new[]{new Size(2560,1440),new Size(3440,1440),new Size(1440,2560),new Size(1080,2400),new Size(768,1024)}){
                var screen=new Rectangle(Point.Empty,size);var main=PlaybackLayout.Fit(size,cabinet);
                Check(screen.Contains(main) && (main.Width==size.Width || main.Height==size.Height) &&
                    Math.Abs(main.Width-main.Height*9/16.0)<=1 && Math.Abs(2*main.X+main.Width-size.Width)<=1 &&
                    Math.Abs(2*main.Y+main.Height-size.Height)<=1,"complete centred portrait game frame");
                foreach(var side in new[]{InputSide.Left,InputSide.Right}){
                    var popup=PlaybackLayout.FloatingInput(main,side,null);
                    Check(screen.Contains(popup) && popup.Height<=main.Height*.33 && popup.Width<=main.Width*.245+1 &&
                        (side==InputSide.Left?popup.Right<=size.Width/2:popup.Left>=size.Width/2),"compact floating input on selected side");
                    Check(main.Contains(popup) && popup.Top>=main.Top+main.Height*.28 && popup.Bottom<main.Top+main.Height*.70,
                        "floating lane stays inside the cabinet and clears the HUD and judgement line");
                    var moved=PlaybackLayout.FloatingInput(main,side,new PointF(1,1));
                    Check(moved.Bottom==main.Bottom && moved.Right==main.Right && moved.Size==popup.Size,
                        "floating input remains on screen after resizing");
                }
            }
        }
        static void CheckScrollSpeed(){
            bool previousLimit=FrameCadence.Unlimited;
            try{
                foreach(int hz in new[]{60,120,144,240,360}){
                    var cadence=new FrameCadence();long start=Stopwatch.Frequency;
                    foreach(bool unlimited in new[]{false,true,false}){
                        FrameCadence.Unlimited=unlimited;
                        int count=0;
                        for(int i=0;i<hz;i++)if(cadence.Due(start+(long)i*Stopwatch.Frequency/hz))count++;
                        Check(Math.Abs(count-(unlimited?hz:Math.Min(120,hz)))<=1,"animation frame budget at "+hz+" Hz");
                        start+=Stopwatch.Frequency;
                    }
                }
                var stalled=new FrameCadence();FrameCadence.Unlimited=false;
                Check(stalled.Due(0) && stalled.Due(Stopwatch.Frequency) && !stalled.Due(Stopwatch.Frequency+1),"missed frames never queue a burst");
            }finally{FrameCadence.Unlimited=previousLimit;}
            CheckFullscreenLayout();
            var normal=Highway.WorkbenchBounds(new Size(1000,717));var full=Highway.WorkbenchBounds(new Size(1080,1680));
            var small=Highway.WorkbenchBounds(new Size(430,420));
            Check(normal.Size==full.Size && full.Width==752 && full.Left*2+full.Width==1080 && Math.Abs(small.Height*696.0/655-small.Width)<1,"proportional workbench");
            var flat=new TrackProjection(60,800,925,false);var inclined=new TrackProjection(60,800,925,true);
            Check(Math.Abs(flat.Row(.9f)-flat.Row(.8f)-74)<.001 && Math.Abs(flat.Row(.2f)-flat.Row(.1f)-74)<.001 &&
                inclined.Row(1)-inclined.Row(.9f)<95 && inclined.Row(.1f)>116,"straight linear, gentle perspective near judge");
            var chart=new Chart("Shared track",new List<Note>{new Note{Lane=0,Time=1,End=1},
                new Note{Lane=6,Time=1,End=1,X=.55f,EndX=.95f,Segment=true}},false);
            var preview=new Frame{FixedLane=480,Notes=chart.Notes,KnobTargets=true,PreviewChart=chart};
            var replay=new Frame{FixedLane=480,Notes=chart.Notes,Review=true,Side=InputSide.Hidden};
            using(var view=new Highway{WorkbenchCanvas=true,DetachedInputs=true,Size=new Size(696,655)})
            using(var demoImage=new Bitmap(view.Width,view.Height))
            using(var replayImage=new Bitmap(view.Width,view.Height)){
                float judge=Highway.WorkbenchJudgeFraction*view.Height;
                var lanes=Highway.WorkbenchTrack;int laneA=(int)Math.Round(lanes.Left+lanes.Width/8);
                foreach(double time in new[]{.1,.2,.7,.8,.9}){
                    preview.Time=replay.Time=time;
                    view.Current=preview;view.DrawToBitmap(demoImage,view.ClientRectangle);
                    view.Current=replay;view.DrawToBitmap(replayImage,view.ClientRectangle);
                    int row=(int)Math.Round(lanes.Top+(judge-lanes.Top)*time);
                    Check(demoImage.GetPixel(laneA,row).ToArgb()==Palette.Text.ToArgb(),
                        "straight demo chip travels equal pixels per 100 ms");
                    for(int y=31;y<(int)judge+12;y+=3)for(int x=220;x<450;x+=3)
                        Check(demoImage.GetPixel(x,y)==replayImage.GetPixel(x,y),
                            "preview and replay share the straight track, note heads, laser and judgment line");
                }
            }
        }
        static void CheckLaneSpeed(){
            Check(LaneSpeedHud.HudRegion(new Rectangle(0,0,1080,1920))==new Rectangle(28,487,148,40),"native HUD capture is limited to the speed label and value");
            Check(LaneSpeedHud.HudRegion(new Rectangle(10,20,2020,1920))==new Rectangle(508,507,148,40),"HUD capture follows the centered portrait viewport");
            var steady=new Frame{Tempo=new TempoMap(new TempoPoint{Bpm=222}),HiSpeed=700/222.0,Time=10};
            var fixedSpeed=new Frame{FixedLane=700,Time=10};
            foreach(var frame in new[]{steady,fixedSpeed,Frame.Decode(fixedSpeed.Encode())}){
                Check(Math.Abs(frame.Ahead-4.8/7)<1e-8 && Math.Abs(frame.AheadFor(Frame.GameLaneUnits)-4.4/7)<1e-8,
                    "straight and game cameras have independent visibility windows at LANE-SPEED 7.00");
            }
            var change=new Frame{Tempo=new TempoMap(new TempoPoint{Bpm=215},new TempoPoint{Time=20,Bpm=160}),HiSpeed=833/215.0};
            foreach(double time in new[]{5.0,19.8,30.0}){
                double beats=change.Tempo.BeatAt(time+1)-change.Tempo.BeatAt(time);
                foreach(double span in new[]{8.0,Frame.GameLaneUnits}){
                    double origin=change.Units(time,span),depth=1-change.ScrollDepth(time+1,origin,span);
                    Check(Math.Abs(depth-beats*change.HiSpeed/span)<1e-6 && Math.Abs(change.TimeAt(origin+depth*span,span)-time-1)<1e-6,
                        "variable BPM and inverse time follow the selected projection");
                }
            }
            var legacy=new Frame{ScrollSpeed=2,Time=10};
            Check(Math.Abs(legacy.Ahead-1.3)<1e-8 && Math.Abs(legacy.AheadFor(Frame.GameLaneUnits)-1.3)<1e-8,
                "tempo-free records keep their relative speed in both views");
        }
        static void CheckChartScroll(string dir){
            string path=Path.Combine(dir,"scroll.vox");
            File.WriteAllText(path,"#BEAT INFO\n001,01,00 4 4\n#END\n#BPM INFO\n001,01,00 120 4\n002,01,00 240 4\n#END\n"+
                "#BPM OPTION\nConstantScroll 1\nRepresentativeBpm 180\n#END\n#LOCKED_SPCONTROLER\n"+
                "002,02,00 ManualSpeed 0 0 f0.5\n002,03,00 ManualSpeed 0 0 f0.00\n002,04,00 ManualSpeed 0 0 f2\n003,01,00 ManualSpeed 0 0 f1\n#END\n"+
                "#TRACK3\n001,01,00 0 0\n003,01,00 0 0\n#END\n");
            var c=Readers.Load(path);c.SpeedMode=3;c.SpeedValue=7.93;
            using(var stream=new MemoryStream()){
                Readers.WriteRecord(c,stream);stream.Position=0;c=Readers.ReadCsv(stream,"test",true);
            }
            var f=Frame.Decode(new Frame{Tempo=c.Tempo,Scroll=c.Scroll,HiSpeed=793/c.ReferenceBpm}.Encode());
            Func<double,double> rate=t=>(f.Units(t+.01)-f.Units(t))*60;
            Check(c.SpeedMode==3 && c.SpeedValue==7.93 && f.Tempo.BpmAt(2)==240 && Math.Abs(rate(.5)-7.93)<1e-7 &&
                Math.Abs(rate(2.1)-7.93)<1e-7 && Math.Abs(rate(2.3)-3.965)<1e-7 && rate(2.6)==0 &&
                Math.Abs(rate(2.8)-15.86)<1e-7 && Math.Abs(rate(3.1)-7.93)<1e-7 && Math.Abs(f.TimeAt(f.Units(2.8))-2.8)<1e-7,
                "chart tempo independent of visible scroll, slowdown, stop, acceleration, restore and replay transport");
            string game=Path.Combine(dir,"contents"),save=Path.Combine(dir,"asphyxia","savedata","sdvx@asphyxia.db");
            Directory.CreateDirectory(Path.GetDirectoryName(save));
            string row="{\"_id\":\"a\",\"collection\":\"profile\",\"version\":7,\"laneSpeed\":793}";
            File.WriteAllText(save,row);Check(GameSpeed.Read(game)==7.93,"game profile speed");
            File.AppendAllText(save,"\n"+row.Replace("\"a\"","\"b\""));Check(GameSpeed.Read(game)==null,"ambiguous players");
            File.AppendAllText(save,"\n{\"_id\":\"b\",\"$$deleted\":true}");Check(GameSpeed.Read(game)==7.93,"deleted profile");
            File.WriteAllText(save,row.Replace("793","0"));Check(GameSpeed.Read(game)==null,"unknown speed");
        }
        // Camera rows, tilt modes and laser widths from a VOX chart, and the roll the lasers produce (measured rules:
        // amplitude*(left+right-1) for lasers in progress, one amplitude per beat while following, a quarter of that
        // when returning to level).
        static void CheckLaneCamera(string dir){
            string path=Path.Combine(dir,"camera.vox");
            File.WriteAllText(path,"#FORMAT VERSION\n13\n#END\n#BEAT INFO\n001,01,00\t4\t4\n#END\n#BPM INFO\n001,01,00\t120.0000\t4\n#END\n"+
                "#TILT MODE INFO\n001,01,00\t0\n003,01,00\t1\n#END\n#SPCONTROLER\n"+
                "001,01,00\tRealize\t3\t0\t36.12\t60.12\t110.12\t0.00\n001,01,00\tRealize\t4\t0\t0.62\t0.72\t1.03\t0.00\n"+
                "002,01,00\tCAM_RotX\t2\t192\t0.00\t0.50\t0.00\t0.00\n002,01,00\tCAM_Radi\t2\t0\t0.00\t-0.25\t0.00\t0.00\n"+
                "002,03,00\tCAM_Radi\t2\tbad\t0.00\t0.75\t0.00\t0.00\n"+
                "003,01,00\tTilt\t2\t48\t0.00\t-0.50\t2.00\t0.00\n003,02,00\tTilt\t2\t48\t-0.50\t0.00\t3.00\t0.00\n"+
                "005,01,00\tBIL_RotZ\t2\t192\td0.00\td-20.00\td0.00\td0.00\n#END\n"+
                "#TRACK1\n001,01,00\t0.000000\t1\t0\t0\t1\t0\t0\t0\t0\n001,03,00\t1.000000\t2\t0\t0\t1\t0\t0\t0\t0\n"+
                "005,01,00\t0.000000\t1\t1\t0\t1\t0\t0\t0\t2\n005,01,00\t1.000000\t2\t0\t0\t1\t0\t0\t0\t0\n#END\n"+
                "#TRACK8\n004,01,00\t1.000000\t1\t0\t0\t2\t0\t0\t0\t0\n004,02,00\t0.000000\t2\t0\t0\t2\t0\t0\t0\t0\n#END\n"+
                "#TRACK3\n001,01,00\t0\t0\n006,01,00\t0\t0\n#END\n");
            var c=Readers.Load(path);var camera=c.Camera;
            // Pitch and distance follow the Realize rows on physical values. The horizon they give lands on the horizons
            // measured at a pulled-back chart opening: y 738 at RotX -1, 706 at -0.5 and 598.4 at 0.
            var opening=new LaneCamera(new[]{new LaneCamera.Ramp(0,0,0,-1),new LaneCamera.Ramp(6,7,-1,-.5f),new LaneCamera.Ramp(7,8,-.5f,0)},
                new[]{new LaneCamera.Ramp(1,3,.75f,-.75f)},new KeyValuePair<double,int>[0],null);
            Func<double,double> horizonAt=t=>1355-756.6*LaneCamera.HorizonRise(opening.PitchAngleAt(t));
            Check(Math.Abs(opening.PitchAngleAt(1)-.62)<1e-6 && Math.Abs(horizonAt(1)-738)<4 && Math.Abs(horizonAt(7)-706)<4 &&
                Math.Abs(horizonAt(9)-598.4)<.01,"lane pitch follows Realize 4 onto the measured horizons");
            Check(Math.Abs(opening.RadiusAt(0)-60.12)<1e-4 && Math.Abs(opening.RadiusAt(2)-(95.1825+39.6825)/2)<1e-4,
                "camera distance follows Realize 3 and ramps on distances");
            // サイハテ MXM writes Realize 4 as 0.00 0.72 1.03; its measured horizons at RotX -0.5 and -0.13 are y 977 and
            // 702, while EXH (the standard row) measured 553 and 493 at RotX 0.13 and 0.25.
            Func<float[],float,double> horizonFor=(units,v)=>1355-756.6*LaneCamera.HorizonRise(
                new LaneCamera(new[]{new LaneCamera.Ramp(0,0,0,v)},new LaneCamera.Ramp[0],new KeyValuePair<double,int>[0],null,units).PitchAngleAt(1));
            var mxm=new[]{0f,.72f,1.03f};var exh=new[]{.62f,.72f,1.03f};
            Check(Math.Abs(horizonFor(mxm,-.5f)-977)<5 && Math.Abs(horizonFor(mxm,-.13f)-702)<5 &&
                Math.Abs(horizonFor(exh,.13f)-553)<5 && Math.Abs(horizonFor(exh,.25f)-493)<15,"each chart's own Realize 4 gives its measured horizons");
            // A Tilt sequence holds the lane at -23.75 degrees a unit in place of the laser tilt, BIL_RotZ adds degrees,
            // and a slam's spin turns the lane the opposite way to the slam while the controller leans with it.
            var turning=new LaneCamera(new LaneCamera.Ramp[0],new LaneCamera.Ramp[0],new KeyValuePair<double,int>[0],null,null,
                new[]{new[]{new KeyValuePair<double,float>(1,0),new KeyValuePair<double,float>(1.1,-.5f),
                    new KeyValuePair<double,float>(3,-.5f),new KeyValuePair<double,float>(3.5,0)}},
                new[]{new LaneCamera.Spin(5,.5,1,-1),new LaneCamera.Spin(7,2,5,1)},new[]{new LaneCamera.Ramp(8,9,0,-30)});
            turning.EnsureRoll(new Note[0],null);float lean;
            Check(turning.RollAt(.5)==0 && Math.Abs(turning.RollAt(2.5)-11.875)<.01 && Math.Abs(turning.RollAt(9.5)+30)<.01,
                "a Tilt sequence sets the roll and BIL_RotZ adds to it");
            Check(Math.Abs(turning.SpinAt(5.1,out lean)-168)<.01 && lean>0 && turning.SpinAt(5.51,out lean)==0,
                "a slam to the left spins the lane clockwise once");
            Check(turning.SpinAt(7.48,out lean)<-55 && lean==-33,"a slam to the right swings the lane anticlockwise");
            var spin=camera.Spins.Single();var keys=camera.TiltSequences.Single();
            Check(keys.Length==3 && keys[1].Key==4.5 && keys[1].Value==-.5f && keys[2].Key==5 && camera.RotZChanges.Single().To==-20 &&
                spin.Start==8 && Math.Abs(spin.Length-1)<1e-9 && spin.Kind==1 && spin.Direction==1,
                "the VOX supplies a Tilt sequence, BIL_RotZ in degrees and a slam's two-beat spin");
            Check(camera.PitchAt(1)==0 && Math.Abs(camera.PitchAt(3)-.25)<1e-6 && camera.PitchAt(5)==.5f &&
                camera.ZoomAt(1.9)==0 && camera.ZoomAt(2)==-.25f && camera.ZoomAt(9)==-.25f,"lane pitch ramps and zoom steps; a malformed row is skipped");
            var lasers=c.Notes.Where(n=>n.Segment).ToList();
            Check(lasers.Any(n=>n.Lane==6 && !n.Wide) && lasers.Any(n=>n.Lane==7 && n.Wide),"wide laser flag");
            Check(Math.Abs(camera.RollAt(.5)-5)<.3 && Math.Abs(camera.RollAt(1)-10)<.3,"left laser rolls the lane right side down");
            Check(Math.Abs(camera.RollAt(2)-5)<.3 && camera.RollAt(3.5)==0,"lane levels at one amplitude per four beats");
            Check(camera.RollAt(6.5)<-16 && camera.RollAt(6.5)>-17,"tilt mode 1 takes the second Realize amplitude");
            var copy=c.CopyForInput();
            Check(copy.Camera==camera && copy.Notes.Count(n=>n.Wide)==1,"input copy keeps the camera and laser widths");
            using(var stream=new MemoryStream()){
                Readers.WriteRecord(c,stream);stream.Position=0;var take=Readers.ReadCsv(stream,"take",true);
                Check(take.Camera.PitchAt(3)==camera.PitchAt(3) && take.Camera.ZoomAt(5)==-.25f &&
                    take.Camera.AmplitudeAt(6.5)==camera.AmplitudeAt(6.5) && take.Camera.RollAt(6.5)==camera.RollAt(6.5) &&
                    take.Camera.RollAt(9)==camera.RollAt(9) && take.Camera.Spins.Single().Length==spin.Length &&
                    take.Camera.TiltSequences.Single().Length==3 && take.Camera.PitchAngleAt(3)==camera.PitchAngleAt(3),
                    "camera from the game-opened VOX survives without the installed chart");
                string legacy=string.Join("\n",System.Text.Encoding.UTF8.GetString(stream.ToArray()).Split('\n')
                    .Where(line=>!line.StartsWith("CAM_") && !line.StartsWith("Tilt")));
                using(var oldStream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(legacy))){
                    var old=Readers.ReadCsv(oldStream,"legacy take",true);
                    Check(old.Camera.PitchAt(5)==0 && old.RestoreCameraFrom(c) && old.Camera.PitchAt(5)==.5f,
                        "older takes recover camera commands from the matching local game chart");
                }
                Check(take.VoxHash==c.VoxHash && take.VoxHash.Length==64 && take.Notes.Count(n=>n.Wide)==1,"camera provenance and wide laser survive a local save");
                File.AppendAllText(path,"\n// revised VOX\n");
                Check(!take.RestoreCameraFrom(Readers.Load(path)) && take.RestoreCameraFrom(c) && take.Camera==camera,"only the recorded VOX supplies the camera");
                take.VoxHash="";
                var savedWide=take.Notes.Single(n=>n.Wide);savedWide.Wide=false;
                Check(take.RestoreCameraFrom(c) && savedWide.Wide,"matching legacy take recovers per-segment widths");
                savedWide.EndX=.5f;
                Check(!take.RestoreCameraFrom(c),"same timestamps with different laser endpoints reject legacy camera");
            }
            var grades=new GameGrades();
            grades.Notes.Add(new Note{Lane=7,Time=6.1,End=6.1,Tick=true,Hit=6.11,Grade="ERROR (MISS)"});
            var recorded=grades.WithGeometry(c);
            var frame=new Frame{Review=true,Time=6.1,FixedLane=480};
            frame.ReadInputTrack(recorded,false);
            Check(recorded.StoredCamera==c.Camera && recorded.VoxHash==c.VoxHash && frame.LaserMisses.Single().Wide &&
                frame.LaserMisses[0].X>.7f,"native laser miss retains the wide track projection");
        }
        static void DrawTestLasers(Graphics target,Frame f,float cx,float width,double origin,TrackProjection camera,float top,float bottom){
            var profiles=new[]{new[]{0x0080c8},new[]{0x0080c8},new[]{0xc80070},new[]{0xc80070}};
            using(var light=new LaserLightSurface(profiles)){
                light.Begin(new RectangleF(0,top,cx*2,bottom-top)).Clear(Color.Black);
                light.Flush();PreviewHighway.DrawLasers(light,f,f.Lasers,cx,width,origin,camera);light.Present(target);
            }
        }
        static void CheckLaserRibbon(){
            CheckLaserMix();
            foreach(int lane in new[]{6,7}){
                Func<double,double,float,float,Note> segment=(a,b,x,endX)=>new Note{
                    Lane=lane,Time=a,End=b,X=x,EndX=endX,Segment=true};
                var f=new Frame{FixedLane=20*8*60/210.0,Notes=new List<Note>{
                    segment(1,4,.2f,.2f),segment(4,7,.2f,.5f),segment(7,7,.5f,.8f),
                    segment(9,10,.8f,.8f)}};
                using(var image=new Bitmap(240,220))
                using(var g=Graphics.FromImage(image)){
                    g.Clear(Color.Black);
                    DrawTestLasers(g,f,120,200,0,new TrackProjection(0,210,220,false),0,220);
                    Func<int,int,bool> ink=(x,y)=>{
                        var color=image.GetPixel(x,y);
                        return lane==6?color.B>90 && color.B>color.R+30:color.R>90 && color.R>color.G+30;
                    };
                    // Sample perpendicular to each uninterrupted straight section.
                    Func<int,int,double,double,int> widthAt=(x,y,nx,ny)=>Enumerable.Range(-16,33).Count(d=>
                        ink(x+(int)Math.Round(d*nx),y+(int)Math.Round(d*ny)));
                    var diagonal=Math.Sqrt(.5);
                    // The ribbon is the game's 0.69-lane laser: about 29 px across a 200 px laser range.
                    foreach(var pixels in new[]{widthAt(60,160,1,0),widthAt(90,100,diagonal,diagonal),widthAt(150,70,0,1)})
                        Check(Math.Abs(pixels-PreviewHighway.LaserWidthRatio*200)<=2,"vertical, diagonal and instant slam share one lane-relative thickness");
                    // The slam's tail reaches one ribbon width above it (y 41); the next phrase starts at y 30.
                    Check(ink(120,70) && !ink(180,35) && ink(180,20),"continuous laser corner and separate next phrase");
                }
                var camera=new TrackProjection(20,400,470,true);
                var straight=new Frame{FixedLane=480,Notes=new List<Note>{segment(0,2,.5f,.5f)}};
                using(var image=new Bitmap(500,480))
                using(var g=Graphics.FromImage(image)){
                    DrawTestLasers(g,straight,250,400,8,camera,20,470);
                    foreach(int y in new[]{24,75,220,390,448}){
                        int pixels=Enumerable.Range(210,80).Count(x=>Math.Max(image.GetPixel(x,y).R,image.GetPixel(x,y).B)>125);
                        float trackWidth=400*(.14f+.86f*(y-20)/380f);
                        Check(Math.Abs(pixels-trackWidth*PreviewHighway.LaserWidthRatio)<=2,"laser keeps its fraction of the lane from far end to foot");
                    }
                    float begin=lane==6?.2f:.8f,end=1-begin;
                    var slam=new Frame{FixedLane=480,Notes=new List<Note>{segment(1,1,begin,end)}};
                    g.Clear(Color.Transparent);
                    // A laser range that keeps the ribbon 26 px wide at the line, so the face and lips fall on the probes.
                    float slamRange=26/PreviewHighway.LaserWidthRatio;
                    DrawTestLasers(g,slam,250,slamRange,8,camera,20,470);
                    int exitX=(int)(250+(end-.5f)*slamRange*camera.ScaleAt(365));
                    int entryX=(int)(250+(begin-.5f)*slamRange*camera.ScaleAt(450));
                    Func<int,int,int> intensity=(x,y)=>{var p=image.GetPixel(x,y);return Math.Max(p.R,p.B);};
                    Check(intensity(exitX,365)==200 && intensity(entryX,450)==200 &&
                          intensity(250,355)==0 && intensity(250,450)==0 && intensity(250,400)==200,
                          "isolated slam lights its face and its two lips once in both directions");
                }
            }
        }
        static void CheckLaserMix(){
            var notes=new List<Note>();
            foreach(int lane in new[]{6,7}){
                float start=lane==6?.18f:.82f;
                notes.Add(new Note{Lane=lane,Time=.05,End=.25,X=start,EndX=.38f,Segment=true});
                notes.Add(new Note{Lane=lane,Time=.25,End=.75,X=.38f,EndX=.38f,Segment=true});
                notes.Add(new Note{Lane=lane,Time=.75,End=.75,X=.38f,EndX=start,Segment=true});
                notes.Add(new Note{Lane=lane,Time=.9,End=.9,X=start,EndX=1-start,Segment=true});
            }
            using(var view=new Highway{Size=new Size(600,640)})
            using(var empty=new Bitmap(600,640))using(var left=new Bitmap(600,640))
            using(var right=new Bitmap(600,640))using(var pair=new Bitmap(600,640)){
                int leftBody=LaserLightSurface.Emission(Color.FromArgb(Highway.Ink.LaserBody,Highway.Ink.LeftLaser));
                int rightBody=LaserLightSurface.Emission(Color.FromArgb(Highway.Ink.LaserBody,Highway.Ink.RightLaser));
                Action<Bitmap,int> render=(img,mask)=>{
                    view.Current=new Frame{KnobTargets=true,FixedLane=480,Time=.4,
                        Notes=notes.Where(n=>(mask&(1<<(n.Lane-6)))!=0).ToList()};
                    view.DrawToBitmap(img,view.ClientRectangle);
                };
                render(empty,0);render(left,1);render(right,2);render(pair,3);
                int sameBody=0,sameSlam=0,sameCursor=0;
                for(int y=40;y<480;y++)for(int x=215;x<385;x++){
                    var bg=empty.GetPixel(x,y);var l=left.GetPixel(x,y);var r=right.GetPixel(x,y);
                    if(l==bg || r==bg)continue;
                    var both=pair.GetPixel(x,y);
                    Check(both.R==Math.Min(255,l.R+r.R-bg.R) && both.G==Math.Min(255,l.G+r.G-bg.G) &&
                        both.B==Math.Min(255,l.B+r.B-bg.B),"straight lasers add both contributions to the underlying track");
                    if(l.R-bg.R==(leftBody>>16&255) && l.G-bg.G==(leftBody>>8&255) && l.B-bg.B==(leftBody&255) && r.R-bg.R==(rightBody>>16&255)){
                        if(y<240)sameSlam++;else sameBody++;
                    }
                    if(both.R==255 && both.G==255 && both.B==255 && y>360)sameCursor++;
                }
                Check(sameBody>100 && sameSlam>50 && sameCursor>4,"body, crossing slam and coincident cursors use the laser body colour and additive light");
                render(pair,0);Check(pair.GetPixel(278,328)==empty.GetPixel(278,328),"seek clears previous laser light");
            }
        }
        static void CheckLaserFeedback(){
            Func<int,double,double,float,float,Note> slide=(lane,start,end,x,to)=>new Note{
                Lane=lane,Time=start,End=end,X=x,EndX=to,Segment=true};
            var chart=new Chart("旋钮测试",new List<Note>{
                slide(6,1,1.25,.1f,.3f),slide(6,1.25,1.88,.3f,.8f),slide(6,2,2.4,.7f,.7f),
                slide(7,1,1,.9f,.2f),slide(7,2.6,2.6,.1f,.8f),slide(6,3.2,3.2,.2f,.9f)
            },false){Estimated=true,EndOfTake=3};
            Check(!chart.LaserMisses(0,4,3).Any(),"no raw knob samples is unknown");
            var knobs=new Knobs{Left=new KnobState(.98f,1),Right=new KnobState(null,0)};
            chart.RecordKnobs(0,knobs);
            knobs.Right=new KnobState(null,-1);chart.RecordKnobs(1.05,knobs);
            knobs.Left=new KnobState(.02f,-1);chart.RecordKnobs(1.43,knobs);
            knobs.Right=new KnobState(null,0);chart.RecordKnobs(1.5,knobs);
            var misses=chart.LaserMisses(0,4,chart.KnobRecordingEnd).ToArray();
            Check(misses.Any(m=>m.Lane==6 && m.Time>1.5 && m.Time<1.88) &&
                misses.All(m=>m.Lane==6 && m.Time>1.5 && m.Time<1.88 || m.Lane==7 && m.Time==2.6) &&
                misses.Count(m=>m.Lane==7)==1,"sustained turn, wrapped position, late digital slam, stationary and end-of-take");
            Check(!chart.LaserMisses(2.5,2.7,2.65).Any(),"live waits for the turn window");
            knobs.Right=new KnobState();chart.RecordKnobs(2.63,knobs);
            Check(!chart.LaserMisses(2.5,2.7,3).Any(),"unknown axis inside turn window does not produce a miss");
            using(var stream=new MemoryStream()){
                Readers.WriteRecord(chart,stream);stream.Position=0;
                var loaded=Readers.ReadCsv(stream,"重开",true);
                Check(loaded.LaserMisses(0,4,3).Select(m=>m.Time).SequenceEqual(chart.LaserMisses(0,4,3).Select(m=>m.Time)),
                    "laser estimates reproducible from saved raw input");
            }
            var game=new Chart("游戏判定",new List<Note>{
                new Note{Lane=6,Time=.8,End=.8,Tick=true,Hit=.8,Grade="ERROR (MISS)"},
                new Note{Lane=7,Time=1,End=1,Tick=true,Hit=1,Grade="S-CRITICAL (HOLD/LASER)"}
            },true);
            var frame=new Frame{Review=true,Time=.9};frame.ReadInputTrack(game,false);
            var remote=Frame.Decode(frame.Encode());
            Check(!remote.HasKeys && remote.LaserMisses.Length==1 && remote.LaserMisses[0].Lane==6 &&
                remote.LaserMisses[0].Time==.8 && remote.LaserOutcomes.Length==2 && !remote.LaserOutcomes[0].Hit && remote.LaserOutcomes[1].Hit,"both laser outcomes reach the side track without button samples");
            using(var view=new Highway{InputOnly=true,InputJudge=160,Size=new Size(130,210)})
            using(var image=new Bitmap(130,210)){
                frame.Time=.75;frame.FixedLane=480;frame.ReadInputTrack(game,false);view.Current=frame;view.DrawToBitmap(image,view.ClientRectangle);
                int missY=(int)(160*frame.ScrollDepth(.8,frame.Units(.75))),hitY=(int)(160*frame.ScrollDepth(1,frame.Units(.75)));
                bool err=false;
                for(int x=0;x<36;x++)for(int y=missY-10;y<missY+10;y++){
                    var ink=image.GetPixel(x,y);if(ink.R>175 && ink.G<170 && ink.B<150)err=true;
                }
                var empty=image.GetPixel(125,hitY);
                Check(!err && empty.R<150,"grade-only side track leaves missing geometry blank without an ERR label");
            }
            foreach(bool strict in new[]{false,true}){
                foreach(string grade in new[]{"对时","NONE"})
                    Check(new Note{Grade=grade,Offset=3}.Feedback(strict)=="","quiet successful or unjudged notes");
                Check(new Note{Grade="估算",Offset=34}.Feedback(strict)==(strict?"CRITICAL":"") &&
                    new Note{Grade="CRITICAL (LATE)"}.Feedback(strict)==(strict?"CRITICAL":"") &&
                    new Note{Grade="估算",Offset=12}.Feedback(strict)=="" && new Note{Grade="S-CRITICAL (EARLY)"}.Feedback(strict)=="" && new Note{Grade="估算",Offset=-52}.Feedback(strict)=="NEAR" &&
                    new Note{Grade="ERROR (LATE)",Offset=160}.Feedback(strict)=="MISS","strict inner and outer CRITICAL and independent NEAR/MISS");
            }
        }
        static void CheckSideLaserRibbon(){
            Func<int,double,string,Note> tick=(lane,time,grade)=>new Note{Lane=lane,Time=time,End=time,Tick=true,
                Hit=grade=="NONE"?(double?)null:time,Grade=grade};
            var slide=new Note{Lane=6,Time=1,End=2,Segment=true,X=.1f,EndX=.7f};
            var slam=new Note{Lane=7,Time=1.4,End=1.4,Segment=true,X=.1f,EndX=.9f,Wide=true};
            var missedSlam=new Note{Lane=7,Time=1.6,End=1.6,Segment=true,X=.9f,EndX=.1f};
            var chart=new Chart("副轨",new List<Note>{slide,slam,missedSlam,tick(6,1,"CRITICAL"),
                tick(6,1.25,"ERROR (MISS)"),tick(6,1.375,"ERROR (MISS)"),tick(6,1.5,"CRITICAL"),tick(6,1.75,"NONE"),
                tick(7,1.4,"CRITICAL"),tick(7,1.6,"ERROR (MISS)")},true){AutoTiming="game"};
            chart.RecordKnobs(1.1,new Knobs{Left=new KnobState(.98f,1)});
            chart.RecordKnobs(1.2,new Knobs{Left=new KnobState(.02f,1)});
            var index=chart.ReplayChain.SideLasers;
            var spans=index.Between(0,3).ToArray();
            var left=spans.Where(p=>p.Lane==6).ToArray();
            Check(left.Length==2 && left[0].Time==1 && left[0].End==1.25 &&
                left[1].Time==1.5 && left[1].End==1.75 &&
                Math.Abs(left[0].EndX-.25)<1e-6 && Math.Abs(left[1].X-.4)<1e-6,
                "hit geometry ends at the miss and resumes at the recorded position");
            Check(index.Between(1.4,1.4).Any(n=>n==slam) &&
                !index.Between(1.6,1.6).Any(n=>n.Lane==7) && !index.Between(1.8,2).Any(),
                "recorded and missed slams, independent of wrapped encoder phase and seek order");
            var frame=new Frame{Review=true,ReplayChart=chart,FixedLane=480,Time=1.2,Notes=chart.Notes};
            frame.ReadInputTrack(chart,false);
            using(var view=new Highway{InputOnly=true,InputJudge=160,Size=new Size(130,210)})
            using(var bitmap=new Bitmap(130,210)){
                view.Current=frame;view.DrawToBitmap(bitmap,view.ClientRectangle);
                bool blueBefore=false,blueAfter=false,blueGap=false,pinkSlam=false;
                for(int x=0;x<130;x++){
                    Func<int,bool> blue=y=>{var c=bitmap.GetPixel(x,y);return c.B>150 && c.G>90 && c.R<80;};
                    blueBefore|=blue(175);blueAfter|=blue(100);blueGap|=blue(136);
                    var pink=bitmap.GetPixel(x,127);pinkSlam|=pink.R>140 && pink.B>70 && pink.G<100;
                }
                Check(blueBefore && blueAfter && !blueGap && pinkSlam,"painted side ribbon, empty missed section and horizontal slam");
                // The ribbon is 0.69 lanes wide as in the game, 16 px on this 96 px track, centred on the slam's row 127.5.
                Check(bitmap.GetPixel(65,121).R>140 && bitmap.GetPixel(65,134).R>140 &&
                    bitmap.GetPixel(65,117).R<140 && bitmap.GetPixel(65,138).R<140,
                    "floating slam uses the straight ribbon width on both sides of its timestamp");
            }
            var tempo=new TempoMap(new TempoPoint{Bpm=120},new TempoPoint{Time=1.5,Bpm=240});
            var changing=new Chart("变速",new List<Note>{slide,tick(6,1,"CRITICAL"),tick(6,1.75,"ERROR (MISS)")},true){Tempo=tempo,AutoTiming="game"};
            var clipped=changing.ReplayChain.SideLasers.Between(1,2).Single();
            Check(Math.Abs(clipped.EndX-.5)<1e-6 && Math.Abs(PreviewHighway.PositionAt(tempo,clipped,1.5,0)-.3)<1e-6,
                "a clipped ribbon keeps the original knob position across a tempo change");
            CheckMatchingRibbons();
            Check(chart.ReplayChain.ScoreAt(1.5)==4285714 && chart.ReplayChain.ScoreAt(1.26)==1428571,
                "eight-digit standard score follows recorded game ticks including missed turns after seeking");
            var old=new Chart("旧录制",new List<Note>{slide},false){Estimated=true};
            Check(!old.ReplayChain.ScoreAt(3).HasValue,"input-only replay never shows an estimated score");
        }
        static void CheckMatchingRibbons(){
            var paths=new List<Note>{
                new Note{Lane=6,Time=1,End=1.4,Segment=true,X=0,EndX=.3f},
                new Note{Lane=7,Time=1,End=1.4,Segment=true,X=1,EndX=.7f},
                new Note{Lane=6,Time=1.4,End=1.4,Segment=true,X=.3f,EndX=.7f},
                new Note{Lane=7,Time=1.4,End=1.4,Segment=true,X=.7f,EndX=.3f},
                new Note{Lane=6,Time=1.4,End=1.7,Segment=true,X=.7f,EndX=.7f},
                new Note{Lane=7,Time=1.4,End=1.7,Segment=true,X=.3f,EndX=.7f}
            };
            var f=new Frame{FixedLane=480,Review=true,HasKeys=true,CaptureEnd=4,Notes=paths};
            f.SideLasers=f.Lasers;
            using(var view=new Highway{Size=new Size(696,655)})
            using(var image=new Bitmap(view.Width,view.Height)){
                foreach(var side in new[]{InputSide.Right,InputSide.Left}){
                    f.Side=side;
                    foreach(double time in new[]{1.0,1.35,.85}){
                        f.Time=time;view.Current=f;view.DrawToBitmap(image,view.ClientRectangle);
                        var rails=new List<int>();bool inside=false;
                        for(int x=0;x<image.Width;x++){
                            bool next=image.GetPixel(x,33).ToArgb()!=Palette.Bg.ToArgb();
                            if(next!=inside){rails.Add(x);inside=next;}
                        }
                        Check(rails.Count==4,"two straight tracks in ribbon comparison");
                        int main=side==InputSide.Left?2:0,other=2-main,width=rails[main+1]-rails[main];
                        int bright=0,mixed=0,different=0;
                        for(int y=36;y<485;y+=2)for(int x=-4;x<width+4;x++){
                            var a=image.GetPixel(rails[main]+x,y);
                            var b=image.GetPixel(rails[other]+x,y);
                            if(a.B>150 && (a.R>120 || a.G>90)){
                                bright++;if(a.R>150 && a.G>100 && a.B>210)mixed++;
                                if(Math.Abs(a.R-b.R)>2 || Math.Abs(a.G-b.G)>2 || Math.Abs(a.B-b.B)>2)different++;
                            }
                            else if(b.B>150 && (b.R>120 || b.G>90))different++;
                        }
                        Check(bright>150 && mixed>10 && different<=2,"left/right hit ribbons match the straight track through slams, overlaps and backward seeks");
                    }
                }
            }
        }
        static byte[] GradeFixtureBytes(string chart,long stage,long clock,float at){
            using(var ms=new MemoryStream())using(var w=new BinaryWriter(ms)){
                var path=System.Text.Encoding.UTF8.GetBytes(chart);
                w.Write(2);w.Write(0x314a5356);w.Write(stage);w.Write(clock);w.Write(at);
                w.Write(path.Length);w.Write(3);w.Write(path);
                for(int i=0;i<3;i++){
                    w.Write((byte)(i==2?6:1));w.Write((byte)(i==0?1:0));w.Write((byte)(i==0?2:i==1?0:10));w.Write((byte)0);
                    w.Write(1f+i);w.Write(i==0?.95f:1f+i);w.Write(i==0?-50f:0f);
                }
                return ms.ToArray();
            }
        }
        static void CheckGameGradeSnapshot(){
            long hz=System.Diagnostics.Stopwatch.Frequency,begin=100*hz,end=120*hz;
            var bytes=GradeFixtureBytes("/data/music/test/test_4m.vox",begin+hz,begin+12*hz,10);
            const string pathOnDisk=@"D:\game\data\music\test\test_4m.vox";
            var grades=GameGrades.Decode(bytes,pathOnDisk,begin,end);
            Check(grades!=null && grades.AudioOrigin==2 && grades.Notes.Count==3 &&
                grades.Notes[0].Feedback(false)=="NEAR" && grades.Notes[0].Offset==-50 &&
                !grades.Notes[1].Hit.HasValue && grades.Notes[2].Feedback(false)=="MISS","native grades and audio clock");
            Check(GameGrades.Decode(bytes,pathOnDisk.Replace("4m","3m"),begin,end)==null &&
                GameGrades.Decode(bytes,pathOnDisk,end,end+hz)==null,"other difficulty or stage cannot consume a result");
            using(var map=System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(@"Local\VoltexStudio.Judgments.1."+Process.GetCurrentProcess().Id,2097152))
            using(var view=map.CreateViewAccessor()){
                view.WriteArray(0,bytes,0,bytes.Length);
                Check(GameGrades.Read(Process.GetCurrentProcess().Id,pathOnDisk,begin,end)!=null,"completed native snapshot read through the recorder transport");
                view.Write(0,3);Check(GameGrades.Read(Process.GetCurrentProcess().Id,pathOnDisk,begin,end)==null,"unpublished snapshot ignored");
            }
            var chart=new AutoTake(begin).Build(new Chart("test",new List<Note>{new Note{Lane=6,Time=2,End=4,Segment=true,X=0,EndX=1}},false),end,grades);
            Check(!chart.Estimated && chart.AutoTiming=="game" && chart.Keys.Count==0 && chart.ReplayChain.LasersBetween(0,4).Count()==1,
                "native grades work without raw inputs and never generate extra laser grades");
            using(var ms=new MemoryStream()){
                Readers.WriteRecord(chart,ms);ms.Position=0;var saved=Readers.ReadCsv(ms,"test",true);
                Check(saved.AutoTiming=="game" && !saved.Estimated && saved.ReplayChain.LasersBetween(0,4).Single().Hit==false,"native origin round trips");
            }
        }
        static void CheckReplayOpening(){
            foreach(var first in new[]{new Note{Lane=0},new Note{Lane=4,Time=1.5,End=3},
                    new Note{Lane=6,Time=4,End=5,Segment=true},new Note{Lane=7,Time=12.25,End=14,Segment=true}}){
                var notes=new List<Note>{new Note{Lane=0,Time=18,End=18},first};
                var take=new Chart("opening",notes,true);
                take.RecordKeys(-17,0,true);take.RecordKeys(-16,1,false);
                Check(take.PlaybackStart+4==first.Time,"replay starts four seconds before the first chart object");
                var preview=new Chart("preview",notes,false);
                Check(preview.PlaybackStart==0 && preview.CopyForInput().PlaybackStart==take.PlaybackStart,
                    "preview uses song zero and input-only replays use the same lead-in as game judgements");
            }
            Check(Chart.Empty.PlaybackStart==0,"empty workbench opens at zero");
        }
        static void CheckReplayChain(){
            CheckReplayHud();
            var tempo=new TempoMap(new TempoPoint{Bpm=120});
            foreach(int lane in new[]{0,4,5}){
                var hold=new Chart("hold",new List<Note>{new Note{Lane=lane,End=1}},true){Tempo=tempo,Estimated=true,EndOfTake=.55};
                hold.RecordKeys(0,1<<lane,true);hold.RecordKeys(.20,0,false);hold.RecordKeys(.36,1<<lane,false);
                var index=hold.ReplayChain;
                Check(index.At(.125).Chain==2 && index.At(.25).Chain==0 && index.At(.5).Chain==2 &&
                    index.At(2).Chain==2 && index.At(.125).Chain==2,"held BT/FX ticks, release, regrab, seek and partial take");
            }
            var late=new Chart("accepted hold",new List<Note>{new Note{Lane=2,Time=.5,End=.5,Grade="CRITICAL",Hit=.5},new Note{Lane=0,Time=1,End=2}},true){Tempo=tempo,Estimated=true,EndOfTake=2};
            late.RecordKeys(0,0,true);late.RecordKeys(1.03,1,false);
            Check(late.ReplayChain.At(1).Chain==1 && late.ReplayChain.At(1.03).Chain==2 && late.ReplayChain.At(1.125).Chain==3,
                "an accepted late hold head counts on the press and does not break the previous chain");
            var delayed=new Chart("regrab",new List<Note>{new Note{Lane=0,Time=1,End=2,TickBeats=.125}},true){Tempo=tempo,Estimated=true,EndOfTake=2};
            delayed.RecordKeys(0,0,true);delayed.RecordKeys(1.10,1,false);
            Check(delayed.ReplayChain.At(1.10).Chain==0 && delayed.ReplayChain.At(1.125).Chain==1,"a missed earlier subdivision is not backdated");
            const string exported="TickIdx,NoteID,NoteTickIdx,TargetTimeSec,JudgeTimeSec,Lane,NoteType,GradeId,GradeName,OffsetMs\n"+
                "0,1,0,1,1,BT-B,Chip,3,CRITICAL (LATE),0\n1,2,0,1,1,VOL-R,HoldOrLaser,10,ERROR (MISS),0\n2,3,0,1,1,BT-A,Chip,3,CRITICAL (LATE),0\n";
            using(var input=new MemoryStream(Encoding.UTF8.GetBytes(exported)))using(var saved=new MemoryStream()){
                var tied=Readers.ReadCsv(input,"export",false);Readers.WriteRecord(tied,saved);saved.Position=0;
                var reopened=Readers.ReadCsv(saved,"reopen",true);
                foreach(var record in new[]{tied,reopened}){
                    var tally=record.ReplayChain.At(1);
                    Check(tally.Chain==1 && tally.MaxChain==1,"simultaneous export rows retain tick order across local saves");
                    var replay=new Frame{ReplayChart=record,Review=true};
                    Check(replay.ChainAt(1).Value.Chain==1 && replay.ChainAt(.99).Value.Chain==0,
                        "both replay views use recorded tick order after a seek");
                }
            }
            var curve=new Note{Lane=6,Segment=true,End=1,X=.1f,EndX=.9f};
            var chart=new Chart("laser",new List<Note>{curve},true){Tempo=tempo,Estimated=true,EndOfTake=1};
            chart.RecordKnobs(-.1,new Knobs{Left=new KnobState(.99f,1)});
            chart.RecordKnobs(.20,new Knobs{Left=new KnobState(.01f,-1)});
            chart.RecordKnobs(.55,new Knobs{Left=new KnobState(.8f,1)});
            Check(chart.ReplayChain.At(.125).Chain==2 && chart.ReplayChain.At(.375).Chain==0 &&
                chart.ReplayChain.At(.875).Chain==4,"relative laser ticks, wrong direction and recovery");
            var partial=new Chart("partial laser",new List<Note>{new Note{Lane=7,Time=.5,End=.5,Segment=true,X=0,EndX=1}},true){Tempo=tempo,EndOfTake=.55};
            partial.RecordKnobs(.48,new Knobs{Right=new KnobState(null,1)});
            Check(partial.ReplayChain.At(.5).Chain==1 && partial.ReplayChain.LasersBetween(.5,.5).Single().Hit,"matching turn observed inside partial capture");
            var unknown=new Chart("unknown",chart.Notes,true){Tempo=tempo,EndOfTake=1};
            Check(unknown.ReplayChain.At(1).Chain==0,"no laser input gives no inferred chain");
            var csv=new Chart("game grades",new List<Note>{
                new Note{Lane=6,Time=0,End=.8,Segment=true,X=0,EndX=1},
                new Note{Lane=6,Tick=true,Hit=.02,Grade="S-CRITICAL (LASER)"},
                new Note{Lane=1,Time=.1,End=.1,Tick=true,Hit=.11,Grade="CRITICAL (HOLD)"},
                new Note{Lane=2,Time=.2,End=.2,Hit=.21,Grade="NEAR (LATE)"},
                new Note{Lane=6,Time=.3,End=.3,Tick=true,Hit=.35,Grade="ERROR (MISS)"},
                new Note{Lane=6,Time=.4,End=.4,Tick=true,Hit=.4,Grade="CRITICAL"},
                new Note{Lane=6,Time=.5,End=.5,Tick=true,Grade="NONE"}
            },true);
            Check(csv.ReplayChain.At(.01).Chain==0 && csv.ReplayChain.At(.34).Chain==3 && csv.ReplayChain.At(.35).Chain==0 &&
                csv.ReplayChain.At(1).Chain==1 && csv.ReplayChain.At(1).MaxChain==3 && csv.ReplayChain.At(1).Score==5833333,
                "native tick grades at judgement time override inferred geometry");
            Check(csv.ReplayChain.RecordedChainAt(.34).Value.Chain==3 && csv.ReplayChain.RecordedChainAt(.35).Value.Chain==0 &&
                csv.ReplayChain.RecordedChainAt(.4).Value.Chain==1 && !csv.ReplayChain.RecordedChainAt(.5).HasValue &&
                !late.ReplayChain.RecordedChainAt(1.03).HasValue,"show complete recorded hits and resets, hide unknown or inferred combo");
            var holdHead=new Note{Lane=4,Time=1,End=2};
            var missTick=new Note{Lane=4,Time=1.00001,End=1.00001,Tick=true,Hit=1.01,Grade="ERROR (MISS)"};
            var laterDrop=new Note{Lane=5,Time=1,End=2};
            var missedChip=new Note{Lane=0,Time=1,End=1,Hit=1.15,Grade="ERROR (MISS)"};
            var wrongTime=new Note{Lane=1,Time=1,End=1,Hit=.85,Grade="ERROR (EARLY)"};
            var misses=new Chart("miss markers",new List<Note>{holdHead,missTick,laterDrop,missedChip,wrongTime,
                new Note{Lane=5,Time=1.25,End=1.25,Tick=true,Hit=1.25,Grade="ERROR (MISS)"},
                new Note{Lane=6,Time=1,End=1,Tick=true,Hit=1,Grade="ERROR (MISS)"}},true){AutoTiming="game"};
            var sideFrame=new Frame{Review=true,Time=1,Side=InputSide.Left,Notes=misses.Notes};
            sideFrame.ReadInputTrack(misses,false);
            Check(sideFrame.MissedButtons.Length==2 && sideFrame.MissedButtons.Contains(holdHead) &&
                sideFrame.MissedButtons.Contains(missedChip),"grade-only replay marks missed chips and hold starts once, excluding timing errors, release and laser ticks");
            misses.RecordKeys(0,0,true);misses.RecordKeys(.89,1,false);misses.RecordKeys(1.05,0,false);
            sideFrame.ReadInputTrack(misses,false);
            Check(sideFrame.MissedButtons.Contains(missedChip) && sideFrame.Presses.Any(p=>p.Lane==0 && p.Start<1 && p.End>1),
                "holding a BT across a game-judged missed chip preserves both the physical hold and the missed retrigger");
            var bpm=new TempoMap(new TempoPoint{Bpm=120},new TempoPoint{Time=.5,Bpm=240});
            var notes=new List<Note>{curve,new Note{Lane=7,Segment=true,Time=.5,End=.5,X=0,EndX=.8f}};
            var targets=Chart.TargetKnobsAt(notes,bpm,.5);
            Check(Math.Abs(targets.Left.Position.Value-(.1+.8/3))<1e-5 && Math.Abs(targets.Right.Position.Value-.8)<1e-5 &&
                !Chart.TargetKnobsAt(notes,bpm,1.5).Left.Known,"both cursors follow the ribbon at the line, including BPM changes and slams");
        }
        static void CheckReplayHud(){
            var early=new Note{Lane=0,Time=1,End=1,Hit=.95,Offset=-50,Grade="NEAR (EARLY)"};
            var late=new Note{Grade="NEAR (LATE)",Offset=50.8};
            Check(early.NearTimingText()=="EARLY -50ms" && late.NearTimingText()=="LATE +51ms" &&
                early.NearTimingText(true,false)=="EARLY" && late.NearTimingText(false,true)=="+51ms" &&
                late.NearTimingText(false,false)=="" && new Note{Grade="NEAR"}.NearTimingText()=="" &&
                new Note{Grade="NEAR",Offset=0}.NearTimingText()=="0ms","NEAR text uses the recorded signed offset and the selected fields");
            var overlay=Frame.Decode(new Frame{LatestIsNear=true,Latest="BT-A   EARLY -50ms"}.Encode());
            Check(overlay.LatestIsNear && !overlay.HideReplayLabels && overlay.Latest=="BT-A   EARLY -50ms","overlay preserves the blue timing caption");
            var critical=new Note{Lane=1,Time=2,End=2,Hit=2.03,Offset=30,Grade="CRITICAL (LATE)"};
            var perfect=new Note{Lane=2,Time=3,End=3,Hit=3,Offset=0,Grade="S-CRITICAL"};
            var miss=new Note{Lane=0,Time=4,End=4,Hit=4.15,Grade="ERROR (MISS)"};
            var hold=new Note{Lane=5,Time=5,End=5,Hit=5,Tick=true,Grade="S-CRITICAL (HOLD/LASER)"};
            var laser=new Note{Lane=6,Time=6,End=6,Hit=6,Tick=true,Grade="ERROR (MISS)"};
            var chart=new Chart("HUD",new List<Note>{early,critical,perfect,miss,hold,laser},true){AutoTiming="game"};
            var f=new Frame{Review=true,HideReplayLabels=true,Notes=chart.Notes,ReplayChart=chart,
                TimingWord=TimingRange.Near,TimingMs=TimingRange.All};
            var end=f.ChainAt(6).Value;
            Check(end.ExScore==13 && end.ExDifference==-11 && end.MaxChain==3 && end.Chain==0 && end.Score==5833333,
                "normal score, weighted EX, current theoretical difference and peak chain agree");
            Check(f.ChainAt(.95).Value.ExScore==2 && f.ChainAt(3).Value.ExDifference==-4 && f.ChainAt(.94).Value.ExDifference==0,
                "rewinding restores the right-hand scoreboard including long and laser ticks");
            bool word,ms;
            Check(f.TimingAt(.94,out word,out ms)==null && f.TimingAt(.96,out word,out ms)==early && word && ms &&
                f.TimingAt(1.46,out word,out ms)==null,"a hidden grade can still show timing at the actual hit instant");
            Check(f.TimingAt(2.04,out word,out ms)==critical && !word && ms && f.TimingAt(3,out word,out ms)==perfect && !word && ms &&
                f.TimingAt(4.15,out word,out ms)==null && f.TimingAt(5,out word,out ms)==null,"timing ranges are independent and require a measured chip offset");
            f.TimingMs=TimingRange.Off;f.TimingWord=TimingRange.Critical;
            Check(f.TimingAt(2.04,out word,out ms)==critical && word && !ms && Frame.Decode(f.Encode()).HideReplayLabels,
                "EARLY/LATE can be shown alone and a transported straight replay retains hidden grade text");
        }
        static void CheckPreviewChain(string dir){
            var chart=new Chart("ticks",new List<Note>{
                new Note{Lane=0,Time=0,End=1},new Note{Lane=4,Time=.25,End=.25},
                new Note{Lane=6,Segment=true,Time=0,End=.25,X=0,EndX=.4f},
                new Note{Lane=6,Segment=true,Time=.25,End=.25,X=.4f,EndX=1},
                new Note{Lane=6,Segment=true,Time=.25,End=1,X=1,EndX=.6f}},false){
                Tempo=new TempoMap(new TempoPoint{Bpm=120})};
            var chain=chart.PreviewChain;
            Check(chain.At(0)==2 && chain.At(.125)==4 && chain.At(.25)==7 && chain.Total==15 &&
                chain.At(.125)==4,"hold, continuous laser, shared seam, slam, seek");
            var curve=new Chart("slam into curve",new List<Note>{
                new Note{Lane=6,Segment=true,Time=0,End=.10,X=0,EndX=.25f},new Note{Lane=6,Segment=true,Time=.10,End=.10,X=.25f,EndX=1},
                new Note{Lane=6,Segment=true,Time=.10,End=.125,X=1,EndX=.9f},new Note{Lane=6,Segment=true,Time=.125,End=.25,X=.9f,EndX=.8f}
            },false){Tempo=chart.Tempo};
            Check(curve.PreviewChain.At(.125)==3,"curve node resumes ticks inside prior slam window");
            var shortLaser=new Chart("laser between subdivisions",new List<Note>{
                new Note{Lane=7,Segment=true,Time=.03,End=.07,X=.4f,EndX=.6f}},false){Tempo=chart.Tempo};
            Check(shortLaser.PreviewChain.Total==1 && shortLaser.PreviewChain.At(.03)==1,"short laser between grid points still contributes a chain");
            var splitHold=new Chart("FX effect change",new List<Note>{
                new Note{Lane=4,Time=0,End=1},new Note{Lane=4,Time=1,End=2}},false){Tempo=chart.Tempo};
            Check(splitHold.PreviewChain.At(.875)==8 && splitHold.PreviewChain.Total==14,"adjacent effect changes keep one physical hold");
            string custom=Path.Combine(dir,"custom-ticks.vox");
            File.WriteAllText(custom,"#FORMAT VERSION\n13\n#BPM INFO\n001,01,00 120 4\n#TRACK3\n001,01,00 48 0 6\n#TRACK1\n001,01,00 0 1 0 0 1 0 0 0 0 6\n001,02,00 1 2 0 0 1 0 0 0 0 6\n#END\n");
            var explicitTicks=Readers.Load(custom);
            Check(explicitTicks.PreviewChain.Total==14 && explicitTicks.PreviewChain.At(.0625)==4 &&
                PreviewChain.CatalogChain(explicitTicks,28)==14 && !PreviewChain.CatalogChain(explicitTicks,0).HasValue,"VOX explicit hold and laser tick intervals");
            using(var stream=new MemoryStream()){
                Readers.WriteRecord(explicitTicks.CopyForInput(),stream);stream.Position=0;var restored=Readers.ReadCsv(stream,"grid",true);
                Check(restored.Measures.SequenceEqual(explicitTicks.Measures) && restored.PreviewChain.Total==14,"sustained tick grid survives private take storage");
            }
            var oddBar=new Chart("short bar",new List<Note>{new Note{Lane=6,Segment=true,Time=.0625,End=.3,X=.2f,EndX=.8f}},false){
                Tempo=chart.Tempo,Measures=new[]{0,.0625}};
            Check(oddBar.PreviewChain.At(.0625)==1 && oddBar.PreviewChain.At(.186)==1 && oddBar.PreviewChain.Total==2,"odd meter resets grid origin");
            var variable=new Chart("BPM",new List<Note>{new Note{Lane=1,Time=0,End=.75}},false){
                Tempo=new TempoMap(new TempoPoint{Bpm=120},new TempoPoint{Time=.25,Bpm=300})};
            var transition=new Chart("BPM marker",new List<Note>{new Note{Lane=6,Segment=true,Time=0,End=.13,X=0,EndX=.8f}},false){
                Tempo=new TempoMap(new TempoPoint{Bpm=120},new TempoPoint{Time=.06,Bpm=150}),CatalogChain=2};
            Check(transition.PreviewChain.At(.06)==1,"prefer default grid when its total matches");
            // Extend the segment through the first subdivision after the off-grid tempo marker.
            var splitTempo=new Chart("BPM marker",new List<Note>{new Note{Lane=6,Segment=true,Time=0,End=.17,X=0,EndX=.8f}},false){Tempo=transition.Tempo,CatalogChain=3};
            Check(splitTempo.PreviewChain.At(.06)==2 && splitTempo.PreviewChain.Total==3,"catalogued tempo restart selects matching tick timeline");
            Check(variable.PreviewChain.At(.25)==3 && variable.PreviewChain.At(.34)==3 &&
                variable.PreviewChain.At(.35)==4,"tick spacing changes at high BPM");
        }
        static void CheckControllerMapping(string dir){
            CheckSplitRecorder(dir);
            string file=Path.Combine(dir,"controller.xml");
            string[] lanes=Chart.Lanes.Take(6).ToArray();
            const string device=@"\\?\HID#test";
            string buttons=string.Concat(lanes.Select((lane,i)=>string.Format("<button name='{0}' devid='{1}' vkey='{2}' analogtype='0'/>",lane,device,i+1)));
            File.WriteAllText(file,"<games><game name='Sound Voltex'><buttons>"+buttons+
                "<button name='BT-A' devid='keyboard' vkey='68'/></buttons><analogs>"+
                "<analog name='VOL-L' devid='"+device+"' index='1' invert='true'/>"+
                "<analog name='VOL-R' devid='"+device+"' index='0'/></analogs></game></games>");
            var binding=ControllerBindings.Load(file).Single();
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
        static void CheckSplitRecorder(string dir){
            string a=@"\\?\HID#button",b=@"\\?\HID#knobs",root=Path.Combine(dir,"gameB"),cfg=Path.Combine(root,"lazy","spicetools.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(cfg));
            string xml="<games><game name='Sound Voltex'><buttons>"+string.Concat(Chart.Lanes.Take(6).Select((n,i)=>
                "<button name='"+n+"' devid='"+a+"' vkey='"+i+"'/>"))+"</buttons><analogs><analog name='VOL-L' devid='"+b+"' index='0'/><analog name='VOL-R' devid='"+b+"' index='1'/></analogs></game></games>";
            File.WriteAllText(cfg,xml);
            var ds=ControllerBindings.Load(cfg);Check(ds.Length==2,"two physical devices");
            int key=Array.FindIndex(ds,d=>d.Device==a),knob=1-key;
            var mix=new ControllerMixer(ds);
            mix.Report(key,0,null,null,true);mix.Report(knob,0,.2f,.8f,true);mix.Report(key,5,null,null,false);
            mix.Report(knob,0,.3f,.7f,false);mix.Report(key,0,null,null,false);
            var samples=mix.Drain();
            Check(samples.Length==5 && samples[3].Mask==5 && samples[3].Knobs.Left.Direction==1 &&
                samples[3].Knobs.Right.Direction==-1 && !samples[3].Baseline && samples[4].Mask==0 &&
                samples[4].Knobs.Left.Position==.3f,"split BT hold + simultaneous opposite lasers + release");
            mix.Report(knob,0,null,null,true,false);mix.Report(key,2,null,null,false);
            samples=mix.Drain();Check(samples.Last().Mask==2 && !samples.Last().Knobs.Left.Known,"remaining device after unplug");
            mix.Report(key,0,null,null,true,false);mix.Report(key,1,null,null,true);
            samples=mix.Drain();Check(samples[0].Mask==-1 && samples[1].Baseline && samples[1].Mask==1,"reconnect starts with baseline");
            var take=new AutoTake(0);foreach(var item in new[]{new Sample{Stamp=1,Mask=0},new Sample{Stamp=2,Mask=-1},
                new Sample{Stamp=3,Mask=2},new Sample{Stamp=4,Mask=0}})take.Receive(item);
            Check(take.Samples.Last().Stamp==4 && take.Samples[2].Baseline,"capture resumes after transport reconnect");
            var old=Environment.GetEnvironmentVariable("VOLTEX_REPLAY_DIR");
            Environment.SetEnvironmentVariable("VOLTEX_REPLAY_DIR",dir);
            try{
                string external=Path.Combine(dir,"custom.xml");File.WriteAllText(external,xml);
                File.WriteAllText(Path.Combine(dir,"bindings-path.txt"),external);
                Check(ControllerBindings.FindFile(root)==cfg,"other installation cannot override game B");
                string map=ControllerBindings.BindingMap(root);Directory.CreateDirectory(Path.GetDirectoryName(map));File.WriteAllText(map,external);
                Check(ControllerBindings.FindFile(root)==external,"game B explicit external mapping");
                Check(ControllerBindings.LauncherConfig(new StringReader("[x] I:launcher: arguments:\n  -cfgpath \"my bind.xml\"\n[next]"),root)==Path.Combine(root,"my bind.xml"),"launcher custom config takes precedence");
                string parentHome=Path.Combine(dir,"lazy-pack"),contentsRoot=Path.Combine(parentHome,"contents");
                Directory.CreateDirectory(contentsRoot);
                Check(GameRecorder.ResolveLogPath(parentHome,contentsRoot)==Path.Combine(parentHome,"log.txt"),"missing log defaults to spice home directory");
                string parentLog=Path.Combine(parentHome,"log.txt"),contentsLog=Path.Combine(contentsRoot,"log.txt");
                File.WriteAllText(parentLog,"[2026/12/14 23:39:53] I:launcher: SpiceTools\n");
                Check(GameRecorder.ResolveLogPath(parentHome,contentsRoot)==parentLog,"finds log.txt in spice parent directory");
                File.WriteAllText(contentsLog,"stale\n");
                File.SetLastWriteTimeUtc(contentsLog,DateTime.UtcNow.AddMinutes(-5));
                File.SetLastWriteTimeUtc(parentLog,DateTime.UtcNow);
                Check(GameRecorder.ResolveLogPath(parentHome,contentsRoot)==parentLog,"prefers newer log.txt in spice parent directory over stale contents log");
                Check(GameRecorder.ResolveLogPath(contentsRoot,contentsRoot)==parentLog,"finds newer log.txt in parent directory even when spice64.exe is inside contents");
                long stamp,nowStamp=1000*Stopwatch.Frequency;string reason;
                var now=new DateTime(2026,12,15,2,0,0,DateTimeKind.Local);
                Check(LogEventTime.FromWall(now.AddSeconds(3),now,nowStamp,out stamp,out reason) && stamp==nowStamp && reason==null,"3s leading log timestamp is accepted and clamped to receive time");
                Check(LogEventTime.FromWall(now.AddSeconds(15),now,nowStamp,out stamp,out reason) && stamp==nowStamp,"15s leading boundary is accepted");
                Check(!LogEventTime.FromWall(now.AddSeconds(16),now,nowStamp,out stamp,out reason) && reason.Contains("超前"),"lead past 15s is rejected with diagnostic reason");
                Check(LogEventTime.FromWall(now.AddSeconds(-5),now,nowStamp,out stamp,out reason) && stamp==nowStamp-5*Stopwatch.Frequency,"normal 5s lag keeps backdated stamp");
                Check(!LogEventTime.FromWall(now.AddSeconds(-90),now,nowStamp,out stamp,out reason) && reason.Contains("陈旧"),"90s stale event is rejected");
                var afterMidnight=new DateTime(2026,12,15,0,0,4,DateTimeKind.Local);
                Check(LogEventTime.FromTimeOfDay(new TimeSpan(23,59,59),afterMidnight,nowStamp,out stamp,out reason) && stamp==nowStamp-5*Stopwatch.Frequency,"grade log wraps across midnight (lag)");
                var beforeMidnight=new DateTime(2026,12,14,23,59,59,DateTimeKind.Local);
                Check(LogEventTime.FromTimeOfDay(new TimeSpan(0,0,2),beforeMidnight,nowStamp,out stamp,out reason) && stamp==nowStamp,"grade log wraps across midnight (lead)");
                string skewLog=Path.Combine(dir,"skew-scene.log");
                File.WriteAllText(skewLog,"["+DateTime.Now.AddSeconds(3).ToString("yyyy/MM/dd HH:mm:ss")+"] I:Attach: in ALTERNATIVE_GAME_SCENE\n"+
                    "["+DateTime.Now.AddSeconds(-120).ToString("yyyy/MM/dd HH:mm:ss")+"] I:Attach: in RESULT_SCENE\n");
                int started=0,ended=0;
                new SceneLog(skewLog,false).Read((s,t)=>{if(s)started++;else ended++;});
                Check(started==1 && ended==0,"SceneLog accepts 3s leading start and rejects 120s stale result");
                Check(File.Exists(CaptureDiagnostics.FilePath) && File.ReadAllText(CaptureDiagnostics.FilePath).Contains("陈旧"),"rejected scene line is recorded to capture-diagnostics.txt");
                StudioLog.Write("Test","diag-line-1");
                StudioLog.Write("Test","diag-line-2");
                var tailLines=StudioLog.ReadTail(StudioLog.FilePath,1);
                Check(tailLines.Length==1 && tailLines[0].Contains("diag-line-2"),"StudioLog writes and tails latest entry");
                string report=StudioLog.BuildReport(10,5);
                Check(report.Contains("VOLTEX STUDIO 诊断报告") && report.Contains("diag-line-2") && !report.Contains("apipass"),"diagnostic report includes logs without secrets");
            }finally{Environment.SetEnvironmentVariable("VOLTEX_REPLAY_DIR",old);}
        }
        static void Peer(string password,bool unavailableHid=false){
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
            string fixture=Path.GetTempFileName();int port=((IPEndPoint)listener.LocalEndpoint).Port;
            try{
                string devices=unavailableHid?"<buttons>"+string.Concat(Chart.Lanes.Take(6).Select((n,i)=>
                    "<button name='"+n+"' devid='"+@"\\?\HID#missing-test-device"+"' vkey='"+i+"'/>"))+"</buttons>":"";
                File.WriteAllText(fixture,"<games><game name='Sound Voltex'>"+devices+"<options><option name='api' value='"+port+"'/><option name='apipass' value='"+password+"'/></options></game></games>");
                using(var self=Process.GetCurrentProcess())
                using(IInputReader reader=password.Length==0?(IInputReader)new SpiceReader(port,password):new RecordingInputs(self,fixture)){
                reader.Start();var events=new List<Sample>();var timeout=Stopwatch.StartNew();
                while(!server.Join(20) && timeout.ElapsedMilliseconds<7000)events.AddRange(reader.Drain());
                Check(!server.IsAlive,"reconnect timeout");Thread.Sleep(60);
                events.AddRange(reader.Drain());var samples=events.ToArray();Check(fail==null && samples.Count(s=>s.Mask==3)>=2 && samples.Any(s=>s.Knobs.Left.Position==.23f && s.Knobs.Right.Position==.54f) &&
                    samples.Count(s=>s.Baseline && s.Mask==0)==2 && samples.Any(s=>s.Mask==-1),
                    "polling / reconnect: "+reader.Status+" samples "+string.Join(",",samples.Select(s=>s.Mask))+" server "+(fail==null?"OK":fail.GetType().Name+" "+fail.Message));
            }}finally{File.Delete(fixture);listener.Stop();}
        }
    }
}
