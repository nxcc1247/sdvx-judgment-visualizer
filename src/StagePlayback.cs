using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace VoltexScope {
    // An EXMC address selects an instance, not necessarily a separate AFP file. Within
    // an EXGATE export the set of in/inN labels identifies the instance across charts.
    internal sealed class StageChannel {
        internal readonly string Address;
        internal readonly StageCue[] Points;
        internal readonly HashSet<string> Labels;
        internal string Target,Path,Pair,Export;
        internal bool Root {get{return Path=="";}}
        internal StageChannel(string address,IEnumerable<StageCue> cues){
            Address=address;
            Points=cues.OrderBy(c=>c.Time).ToArray();
            Labels=new HashSet<string>(Points.Select(c=>c.Channel),StringComparer.OrdinalIgnoreCase);
        }
        internal static StageChannel[] Read(IEnumerable<StageCue> events){
            var points=new List<StageCue>();
            foreach(var item in events){
                if(item.Kind!="EXMC_LABEL" || string.IsNullOrEmpty(item.Value) || string.IsNullOrEmpty(item.Channel))continue;
                int n;uint address;
                if(item.Value.Length!=9 || item.Value[0]!='x' ||
                   !uint.TryParse(item.Value.Substring(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out address) ||
                   item.Channel[0]!='i' || !int.TryParse(item.Channel.Substring(1),NumberStyles.None,CultureInfo.InvariantCulture,out n))continue;
                var cue=item;
                cue.Channel=n==0?"in":"in"+n.ToString(CultureInfo.InvariantCulture);
                points.Add(cue);
            }
            return points.GroupBy(c=>c.Value,StringComparer.OrdinalIgnoreCase).Select(g=>new StageChannel(g.Key,g)).ToArray();
        }
        internal bool HasEntry {get{return Labels.Any(s=>s!="in");}}
        // A target and a channel must both be unique in this pass. Two channels with
        // identical signatures must not be resolved by the order of the VOX lines.
        internal static void Bind<T>(StageChannel[] channels,Dictionary<T,HashSet<string>> targets,
            Func<T,string> name,Action<T,StageChannel> connect,bool exact){
            var choices=new Dictionary<T,List<StageChannel>>();
            foreach(var channel in channels){
                if(channel.Target!=null || !channel.HasEntry)continue;
                var matches=targets.Where(t=>exact?channel.Labels.SetEquals(t.Value):channel.Labels.IsSubsetOf(t.Value))
                    .Select(t=>t.Key).Take(2).ToArray();
                if(matches.Length!=1)continue;
                List<StageChannel> candidates;
                if(!choices.TryGetValue(matches[0],out candidates))choices.Add(matches[0],candidates=new List<StageChannel>());
                candidates.Add(channel);
            }
            foreach(var pair in choices){
                if(pair.Value.Count!=1)continue;
                var channel=pair.Value[0];
                channel.Target=name(pair.Key);connect(pair.Key,channel);
                targets.Remove(pair.Key);
            }
        }
        internal bool At(double time,out StageCue point){
            int a=0,b=Points.Length;
            while(a<b){int mid=(a+b)/2;if(Points[mid].Time<=time)a=mid+1;else b=mid;}
            point=a==0?default(StageCue):Points[a-1];
            return a>0;
        }
    }

    // The VOX labels address independent layers. Each layer has its own clock; another layer's
    // cue never resets it. Build the per-song sequence once, then select it from any seek position.
    internal sealed class StagePlayback : IDisposable {
        struct Cue {internal double Time,Origin;internal string Label;}
        sealed class Layer {
            internal StageMovie Movie;
            internal Cue[] Cues;
            internal bool Foreground;
            internal string Name;
            internal float Y=960,Scale=1,Opacity=1;
            internal int Draw(StageImages images,double now){
                int a=0,b=Cues.Length;
                while(a<b){int mid=(a+b)>>1;if(Cues[mid].Time<=now)a=mid+1;else b=mid;}
                if(a==0)return 0;
                var cue=Cues[a-1];if(cue.Label==null)return 0;
                double elapsed=now-cue.Time;
                int age=(int)(elapsed*Movie.Rate);
                if(Name=="mixxion" || Name=="cutin" || Name=="cutline"){
                    int end=Movie.Label(cue.Label+"_end");
                    if(end>0 && Movie.Label(cue.Label)+age>=end)return 0;
                }
                int lifetime=(int)Math.Floor((now-cue.Origin)*Movie.Rate+1e-7);
                return Movie.Draw(images,Movie.Segment(cue.Label,elapsed),Opacity,lifetime,now,540,Y,Scale);
            }
        }
        readonly string root,pack;
        readonly Lazy<StageBindings> bindings;
        readonly int id;
        readonly StageCue[] events;
        readonly List<Layer> layers=new List<Layer>();
        readonly Task loader;
        volatile bool closed;
        bool initialized;
        internal bool Pending {get{return !initialized;}}
        internal bool HasTimeline {get{return initialized && layers.Count>0;}}
        internal string Error {get;private set;}
        internal int Objects {get;private set;}
        internal int CutObjects {get;private set;}
        internal StageChannel[] Channels {get;private set;}
        internal StagePlayback(GameSkin skin,string pack,int background,StageCue[] cues){
            root=skin.GraphicsRoot;bindings=skin.Bindings;this.pack=pack;id=background;
            events=cues.Where(e=>e.Kind=="EXMC_LABEL" || e.Kind=="EXBG" || e.Kind=="EXBGTEX").ToArray();
            loader=Task.Run((Action)Load);
        }
        void Load(){
            try{
                var archive=IfsArchive.Open(Path.Combine(root,"game_bg","gmbg_"+pack+".ifs"));
                Compose(archive);
            }catch(Exception ex){Error=ex.Message;}
        }
        void Add(IfsArchive archive,string name,string channel="",string initial="in",bool front=false,int shift=0,Layer registered=null){
            if(closed || !archive.HasStageFile(name))return;
            try{
                var movie=registered==null?new StageMovie(archive,pack,name):registered.Movie;
                if(!movie.Textures.Any())return;
                var points=new List<Cue>();
                if(initial!=null){
                    if(!movie.Has(initial))initial=movie.Has("normal_loop")?"normal_loop":movie.Has("loop_normal")?"loop_normal":"";
                    points.Add(new Cue{Time=0,Label=initial});
                }
                foreach(var e in events){
                    string label=null;
                    if(channel=="Weather"){
                        if(e.Kind!="EXMC_LABEL" || !e.Value.StartsWith("x0001",StringComparison.Ordinal))continue;
                        // These three independent rain clips have separate end cues on channels 1, 2 and 3.
                        switch(name){
                            case "on_raindrop":
                                if(e.Value=="x00010000" && e.Channel=="i1")label="in";
                                if(e.Value=="x00010001" && e.Channel=="i2")label="in3";break;
                            case "on_raindrop_hi":
                                if(e.Value=="x00010000" && e.Channel=="i2")label="in";
                                if(e.Value=="x00010002" && e.Channel=="i3")label="in4";break;
                            case "on_raindrop_redhi":
                                if(e.Value=="x00010000" && e.Channel=="i4")label="in";
                                if(e.Value=="x00010003" && e.Channel=="i7")label="in8";break;
                            case "sky_flash_white":
                                if(e.Value!="x00010000")continue;
                                if(e.Channel=="i1")label="in";
                                if(e.Channel=="i2")label="in2";
                                if(e.Channel=="i4")label="off";break;
                            case "x_sky_flash_red":
                                if(e.Value!="x00010000")continue;
                                if(e.Channel=="i4")label="loop";
                                if(e.Channel=="i7")label="off";break;
                        }
                        if(label==null)continue;
                    }else if(channel=="Era"){
                        if(e.Kind!="EXBG" || !e.Value.StartsWith("IN",StringComparison.Ordinal) && e.Value!="OUT")continue;
                        int phase;
                        if(e.Value=="OUT" || !int.TryParse(e.Value.Substring(2),out phase) || phase>5 || name!="bg_all_0"+(6-phase))label="off";
                        else label=movie.Has("normal_loop")?"normal_loop":"normal";
                    }else if(channel.StartsWith("x",StringComparison.Ordinal)){
                        if(e.Kind!="EXMC_LABEL" || e.Value!=channel)continue;
                        int n;
                        if(!int.TryParse(e.Channel.TrimStart('i'),NumberStyles.None,CultureInfo.InvariantCulture,out n))continue;
                        // Numbering is local to each movie. BPL5 reserves 8 for the opening, then 0 maps to in1.
                        n+=shift;
                        if(id==116 && n==9)n=0;
                        if(id==108 && n==0)n=1;
                        label=n<0?"non":n==0?"in":"in"+n;
                    }else if(channel.Length>0 && e.Kind=="EXBG"){
                        string cmd=e.Value;
                        if(channel=="Main"){
                            if(cmd.Contains("_"))continue;
                        }else{
                            if(!cmd.StartsWith(channel+"_",StringComparison.Ordinal))continue;
                            cmd=cmd.Substring(channel.Length+1);
                        }
                        label=cmd.ToLowerInvariant();
                    }else continue;
                    if(label=="blue_in" || label=="red_in")label=label.Split('_')[0];
                    if(label=="bluescreen")label="in_bluescleen";
                    if(label=="reboot")label="in_reboot";
                    if(label=="monitor_in")label="in";
                    if(label=="monitor_grace_in" && name=="bg_monitor")label="off";
                    if(label=="intro")label="in_chara";
                    if(label=="attack_out")label="out";
                    if(channel=="Main" && label=="in" && !movie.Has("in") && movie.Has("in1"))label="in1";
                    if(id==108 && label=="in4")label="out";
                    if(label=="off" || label=="non")label=null;
                    else if(!movie.Has(label))continue;
                    points.Add(new Cue{Time=e.Time,Label=label});
                }
                if(registered!=null && Channels.Any(c=>c.Export==name && c.Root))points.AddRange(registered.Cues);
                if(points.Count==0)return;
                var ordered=points.OrderBy(c=>c.Time).ToArray();
                for(int j=0;j<ordered.Length;j++){
                    // A label changes the current scene. The emitter at depth zero can span multiple scenes.
                    ordered[j].Origin=j>0 && ordered[j-1].Label!=null?ordered[j-1].Origin:ordered[j].Time;
                }
                var layer=new Layer{Name=name,Movie=movie,Cues=ordered,Foreground=front};
                if(id==120)layer.Y=888;
                if(id==106)layer.Y=1010;
                if(name=="bg_monitor"){layer.Y=444;layer.Scale=.65f;}
                if(name=="mixxion")layer.Opacity=.76f;
                if(name=="sky_flash_white" || name=="x_sky_flash_red"){layer.Y=550;layer.Opacity=.79f;}
                if(name.StartsWith("on_raindrop",StringComparison.Ordinal))layer.Opacity=.79f;
                if(name=="bg_hanten")layer.Opacity=.65f;
                layers.Add(layer);
            }catch(Exception ex){Error=name+": "+ex.Message;}
        }
        // Upper 16 bits index consecutive movies. The lower word addresses an
        // instance in that movie. Prove the entire mapping before binding anything.
        bool ComposeRegistered(IfsArchive archive){
            var tracks=events.Where(e=>e.Kind=="EXMC_LABEL").GroupBy(e=>e.Value,StringComparer.OrdinalIgnoreCase).ToArray();
            if(tracks.Length==0 || tracks.Length>128)return false;
            var groups=new SortedDictionary<int,List<IGrouping<string,StageCue>>>();
            foreach(var track in tracks){
                uint address;
                if(string.IsNullOrEmpty(track.Key) || track.Key.Length!=9 || track.Key[0]!='x' ||
                    !uint.TryParse(track.Key.Substring(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out address))return false;
                int group=(int)(address>>16);
                if(!groups.ContainsKey(group))groups.Add(group,new List<IGrouping<string,StageCue>>());
                groups[group].Add(track);
            }
            var exports=bindings.Value.Movies;
            var movies=new Dictionary<string,StageMovie>();
            var used=new List<StageChannel>();
            var matched=new List<Layer>();
            int first=groups.Keys.First(),last=groups.Keys.Last();
            if(last-first+1!=groups.Count)return false;
            string selected=null;
            for(int start=0;start+groups.Count<=exports.Count;start++){
                if(closed)return false;
                var sequence=exports.GetRange(start,groups.Count);
                if(sequence.Any(e=>!archive.HasStageFile(e.Movie)))continue;
                // One build can register the same movie set for several game modes.
                string signature=string.Join("|",sequence.Select(e=>e.Movie+":"+string.Join(";",e.Rows.Select(r=>
                    r.Path+"+"+r.Pair+"="+string.Join(",",r.Labels)))));
                if(signature==selected)continue;
                var candidates=new List<Layer>();
                var routes=new List<StageChannel>();
                foreach(var group in groups){
                    var export=sequence[group.Key-first];
                    StageMovie movie;
                    if(!movies.TryGetValue(export.Movie,out movie)){
                        movie=new StageMovie(archive,pack,export.Movie);
                        movies.Add(export.Movie,movie);
                    }
                    if(!movie.Match(export))break;
                    var inputs=RegisteredInputs(export,group.Value);
                    if(inputs==null)break;
                    var main=inputs.FirstOrDefault(c=>c.Root);
                    var steps=main==null?new[]{new Cue{Label=movie.Has("non")?"non":movie.Has("in")?"in":""}}:
                        main.Points.Select(p=>new Cue{Time=p.Time,Label=p.Channel,Origin=main.Points[0].Time}).ToArray();
                    bool front=export.Movie=="bg_on" || export.Movie=="bg_clea_all";
                    candidates.Add(new Layer{Name=export.Movie,Movie=movie,Cues=steps,Foreground=front,Y=id==120?888:960});
                    routes.AddRange(inputs);
                }
                if(candidates.Count!=groups.Count)continue;
                if(selected!=null)return false;
                selected=signature;matched=candidates;used=routes;
            }
            if(selected==null)return false;
            foreach(var channel in used)movies[channel.Export].BindPath(channel);
            Channels=used.ToArray();
            // EXBG still drives the outer scene on mixed charts. Route the extra
            // commands inside that layer, keeping a single copy of each movie.
            if(matched.Count==1 && events.Any(e=>e.Kind=="EXBG")){
                var item=matched[0];
                switch(item.Name){
                    case "ar_main":
                        Add(archive,"bg_all");Add(archive,"background","Main",null);
                        Add(archive,item.Name,"EX2",null,false,0,item);return true;
                    case "bg_nana_out":
                        Add(archive,"bg_all");Add(archive,item.Name,"EX2",null,false,0,item);
                        Add(archive,"bg_top");Add(archive,"bg_on_raindrop","Main",null,true);return true;
                    case "bg_back_omm":
                        Add(archive,item.Name,"BASE","in",false,0,item);
                        Add(archive,"bg_bpls3_on_omm","Main","in",true);return true;
                    case "bg_rasisdeth":
                        Add(archive,"bg_all");Add(archive,item.Name,"Main",null,false,0,item);
                        Add(archive,"bg_top");return true;
                    case "bg_vallisneria":
                        layers.Add(item);Add(archive,"bg_vn_vallis","Main",null);return true;
                }
            }
            // Backdrops sit behind the first registered layer. Foreground effects
            // are composited separately after Live2D.
            layers.AddRange(matched.Where(l=>!l.Foreground).Reverse());
            layers.AddRange(matched.Where(l=>l.Foreground));
            return true;
        }
        static List<StageChannel> RegisteredInputs(StageBindings.Export export,IEnumerable<IGrouping<string,StageCue>> tracks){
            var channels=new List<StageChannel>();
            foreach(var track in tracks){
                int index=int.Parse(track.Key.Substring(5),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
                if(index>=export.Rows.Count)return null;
                var row=export.Rows[index];
                var points=new List<StageCue>();
                foreach(var cue in track){
                    int slot;
                    if(!StageBindings.Slot(cue.Channel,out slot) ||
                        slot>=row.Labels.Length || row.Labels[slot]==null)return null;
                    var point=cue;point.Channel=row.Labels[slot];points.Add(point);
                }
                channels.Add(new StageChannel(track.Key,points){Export=export.Movie,Path=row.Path,Pair=row.Pair});
            }
            return channels;
        }
        void Compose(IfsArchive a){
            if(ComposeRegistered(a))return;
            if(pack=="exgate" || pack.StartsWith("exgate_",StringComparison.Ordinal)){
                // These masters already place the door, window, effects and any embedded
                // characters with their authored transforms. Only detached actors need a layer.
                string master=pack=="exgate"?"bg_all":"bg_"+pack.Substring("exgate_".Length);
                var movie=new StageMovie(a,pack,master);
                Channels=StageChannel.Read(events);
                movie.BindInstances(Channels);
                layers.Add(new Layer{Name=master,Movie=movie,Cues=new[]{new Cue{Label="in"}}});
                if(Channels.Any(c=>c.HasEntry && c.Target==null)){
                    var detached=new Dictionary<StageMovie,HashSet<string>>();
                    foreach(string name in a.StageNames().Where(s=>s.StartsWith(master+"_",StringComparison.Ordinal)).Distinct().Take(16)){
                        if(closed)return;
                        var extra=new StageMovie(a,pack,name);
                        var labels=extra.EntryLabels;
                        if(Channels.Any(c=>c.Target==null && c.Labels.SetEquals(labels)))detached.Add(extra,labels);
                    }
                    StageChannel.Bind(Channels,detached,m=>m.Name,(extra,match)=>{
                        layers.Insert(0,new Layer{Name=extra.Name,Movie=extra,Cues=match.Points.Select(c=>
                            new Cue{Time=c.Time,Label=c.Channel,Origin=match.Points[0].Time}).ToArray()});
                    },true);
                }
                return;
            }
            switch(id){
                case 119:Add(a,"bg_all");return;
                case 121:Add(a,"bg_vnmxm","EX2");return;
                case 111:Add(a,"bg_planet20","Main","in1");return;
                case 120:
                    Add(a,"bg_main","x00030000",null,false,-1);
                    Add(a,"bg_center","x00020000",null,false,-1);
                    Add(a,"bg_on","x00040000",null,true,-1);
                    return;
                case 116:
                    Add(a,"bg_under","x00030000",null,false,1);
                    Add(a,"bg_main","x00020000","in",false,1);
                    Add(a,"sky_flash_white","Weather",null);
                    Add(a,"x_sky_flash_red","Weather",null);
                    Add(a,"bg_on","x00010000",null,true,1);
                    Add(a,"on_raindrop","Weather",null,true);
                    Add(a,"on_raindrop_hi","Weather",null,true);
                    Add(a,"on_raindrop_redhi","Weather",null,true);
                    return;
                case 106:
                    Add(a,"bg_back","BASE");
                    Add(a,"bg_bpls3_on","Main","in",true);
                    return;
                case 105:
                    Add(a,"bg_all");Add(a,"bg_top","BASE");Add(a,"bg_blind","EX2",null);
                    Add(a,"bg_hanten","Main",null,true);Add(a,"bg_on","Main",null,true);
                    Add(a,"bg_blind_ue","EX3",null,true);return;
                case 99:
                    Add(a,"bg_all");Add(a,"bg_monitor","BPL2",null);Add(a,"bg_grace_un","Main",null);
                    Add(a,"bg_grace_on","EX2",null,true);return;
                case 83:
                    // 666 has a dedicated two-part slash, independent of the caution tint and actor.
                    Add(a,"bg_all");Add(a,"bg_top","Main");
                    Add(a,"bg_kureha_eff","EX2",null,true);
                    Add(a,"cutline","EX3",null,true);
                    return;
                case 93:
                    Add(a,"bg_all");Add(a,"bg_top","Main");
                    Add(a,"bg_mixxion_eff","EX2",null,true);
                    Add(a,"cutin","EX3",null,true);
                    Add(a,"mixxion","Main",null,true);
                    return;
                case 92:
                    Add(a,"bg_all");Add(a,"bg_top","Main");Add(a,"bg_1and2","EX2",null);
                    for(int era=1;era<=5;era++)Add(a,"bg_all_0"+era,"Era",null);
                    return;
                case 98:
                    Add(a,"bg_all","Main");Add(a,"bg_ue","Main","in",true);return;
                case 108:
                    Add(a,"bg_all","x00000000","in1");return;
                case 109:
                    Add(a,"bg_all");Add(a,"chara","SOUL",null);Add(a,"bg_mask","SOUL",null,true);Add(a,"eff_flash","EX2",null,true);return;
                case 103:
                    Add(a,"bg_all");Add(a,"bg_top");Add(a,"bg_nana","EX2",null);
                    Add(a,"bg_on_raindrop","Main",null,true);return;
                case 117:
                    Add(a,"bg_all");Add(a,"bg_bpls5");return;
                case 104:case 107:
                    Add(a,"bg_all");Add(a,"bg_bpls3");return;
                case 100:case 101:
                    Add(a,"bg_all");Add(a,"bg_bpl");return;
                case 122:
                    Add(a,"bg_all");Add(a,"bg_center");return;
                default:
                    Add(a,"bg_all");
                    Add(a,"bg_top","Main");
                    switch(id){
                        case 41:case 42:case 43:case 44:case 45:case 47:case 48:case 49:case 53:case 54:case 77:
                            Add(a,"bg_grace","Main",null);
                            if(id==77)Add(a,"bg_red_blue","8THKAC",null,true);
                            break;
                        case 66:Add(a,"bg_hiyuki","Main",null);break;
                        case 67:Add(a,"bg_rasis","Main",null);break;
                        case 73:Add(a,"bg_tama","Main",null);break;
                        case 74:Add(a,"bg_maxma","Main",null);break;
                        case 78:Add(a,"bg_kanade","Main",null);break;
                        case 80:Add(a,"bg_inoten","Main",null);break;
                        case 81:Add(a,"bg_chara","Main",null);break;
                        case 84:Add(a,"bg_rishna","Main",null);break;
                        case 87:Add(a,"bg_noisya","Main",null);break;
                        case 90:case 95:Add(a,"bg_pilica","Main",null);Add(a,"bg_effect","EX2",null,true);break;
                        case 97:Add(a,"bg_haruka_main","HARUKA",null);Add(a,"bg_haruka_1","HARUKA",null);
                            Add(a,"bg_effect_on","HARUKA",null,true);break;
                        case 102:Add(a,"background","Main",null);break;
                        case 115:Add(a,"bg_rasisdeth","Main",null);Add(a,"bg_effect","EX2",null,true);break;
                    }
                    break;
            }
        }
        internal void Prepare(StageImages images){
            if(initialized || !loader.IsCompleted)return;
            initialized=true;
            // Small sets can be warmed without retaining a whole sequence of full-screen images.
            var ids=layers.SelectMany(layer=>layer.Movie.Textures).Distinct().Take(85).ToArray();
            if(ids.Length<85)foreach(var key in ids)images.Get(key);
        }
        internal void Draw(StageImages images,double now,bool front){
            if(!initialized)return;
            if(!front){Objects=0;CutObjects=0;}
            foreach(var layer in layers)if(layer.Foreground==front && layer.Name!="cutline")Objects+=layer.Draw(images,now);
        }
        internal void DrawCut(StageImages images,double now){
            if(!initialized || id!=83)return;
            foreach(var layer in layers)if(layer.Name=="cutline")CutObjects+=layer.Draw(images,now);
            Objects+=CutObjects;
        }
        public void Dispose(){closed=true;}
    }
}
