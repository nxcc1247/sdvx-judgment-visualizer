using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace VoltexScope {
    internal struct ActorPose {
        internal string Model,Motion,Loop;
        // The previous cue on this very slot is part of the seekable pose, never taken from the last rendered frame.
        internal string PreviousMotion,PreviousLoop;
        internal double Start,PreviousStart;
        internal bool Enabled;
        internal float X,Y,Width,Alpha;
    }
    internal sealed class StageState {
        internal ActorPose[] Cast=new ActorPose[6];
        internal bool HideBars;
        internal double BarSwitch=-100;
        internal float LaneAlpha=1;
        internal uint ClearColor;
        internal int Phase;
        internal LaneCamera.Ramp Hud,Lane;
        internal int Deck;
        static float At(LaneCamera.Ramp move,double t){
            if(t>=move.End || move.Start>=move.End)return move.To;
            return move.From+(move.To-move.From)*(float)Math.Max(0,(t-move.Start)/(move.End-move.Start));
        }
        internal float HudOffset(double t){return At(Hud,t);}
        internal float LaneVisibility(double t){return LaneAlpha*Math.Max(0,1-Math.Abs(At(Lane,t))/1024f);}
        internal double Change=-100;
        internal StageState Copy(){
            var next=(StageState)MemberwiseClone();next.Cast=(ActorPose[])Cast.Clone();return next;
        }
    }
    // Entries are selected by chart time, not by render delta. Equal-time commands keep their VOX order.
    internal sealed class StageTimeline {
        readonly StageState[] states;
        readonly double[] times;
        internal readonly string[] Models;
        internal readonly int Background;
        internal StageTimeline(Chart chart,Lazy<StageBindings> bindings=null){
            Background=chart.Background;
            var entries=new List<StageState>{new StageState()};var stamps=new List<double>{double.NegativeInfinity};
            foreach(var cue in chart.Stage){
                if(stamps.Last()!=cue.Time){entries.Add(entries.Last().Copy());stamps.Add(cue.Time);}
                var state=entries.Last();
                if(cue.Kind=="LIVE2D")Apply(state,cue,bindings);
                else if(cue.Kind=="BAROFF"){state.HideBars=cue.Value=="ON";state.BarSwitch=cue.Time;}
                else if(cue.Kind=="LANECOL" || cue.Kind=="LANECLEARCOL"){
                    uint argb;
                    if(uint.TryParse(cue.Value.TrimStart('x'),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out argb)){
                        if(cue.Kind=="LANECOL")state.LaneAlpha=(argb>>24)/255f;else state.ClearColor=argb;
                    }
                }else if(cue.Kind=="HudY")state.Hud=cue.Move;
                else if(cue.Kind=="LaneY")state.Lane=cue.Move;
                else if(cue.Kind=="NEMSYS"){
                    int deck=Index(cue.Value);
                    if(deck>=0 && deck<60)state.Deck=deck;
                }
                else if(cue.Kind=="FRAME")state.Change=cue.Time;
                else if(cue.Kind=="EXMC_LABEL" || cue.Kind=="EXBG" || cue.Kind=="EXBGTEX"){
                    int phase=cue.Kind=="EXMC_LABEL"?Index(cue.Channel):Index(cue.Value);
                    if(phase<0)phase=cue.Value.Contains("OUT") || cue.Value.EndsWith("OFF")?0:state.Phase+1;
                    if(phase!=state.Phase){state.Change=cue.Time;state.Phase=phase;}
                }
            }
            states=entries.ToArray();times=stamps.ToArray();
            Models=states.SelectMany(s=>s.Cast).Where(a=>a.Model!=null).Select(a=>a.Model).Distinct().ToArray();
            // A matching performance cue is stronger evidence than a generic backdrop on a
            // legacy take. The song titled 666 has ID 1580, not library entry 666.
            if(chart.SongId==1580 && Models.Contains(Kureha))Background=83;
            if(Background<0)foreach(string key in Models){
                if(key.StartsWith("pilica_"))Background=120;
                else if(key.StartsWith("konoha_"))Background=116;
                else if(key.StartsWith("mion_"))Background=92;
                else if(key.StartsWith("grace_mixxion"))Background=93;
                else if(key.StartsWith("grace_sudden"))Background=99;
                else if(key.StartsWith("rasis_redbull"))Background=98;
                else if(key.StartsWith("ortlinde_"))Background=105;
                else if(key.Contains("hexathlon"))Background=106;
                else if(key.StartsWith("kureha_"))Background=83;
            }
        }
        internal StageState At(double time){
            int index=Array.BinarySearch(times,time);
            return states[Math.Max(0,index>=0?index:~index-1)];
        }
        static int Index(string value){
            int n;return int.TryParse(value.TrimStart('i'),NumberStyles.None,CultureInfo.InvariantCulture,out n) && n<1024?n:-1;
        }
        const string Pilica="pilica_saihate/pilica_saihate_game",Usagi="usagi_saihate/usagi_saihate_game",
            Grace="grace_mixxion_game/grace_mixxion_game",Sudden="grace_sudden_game/grace_sudden_game",
            Red="rasis_redbull5g/rasis_redbull5g",Akasha="ortlinde_akasha_game/ortlinde_akasha_game",
            Konoha="konoha_kiskil/konoha_kiskil_game",KonohaFx="konoha_kiskil_effect/konoha_kiskil_effect_game",
            Mion="mion_10thkac/mion_10thkac_0101",Rasis="rasis_10thkac/rasis_10thkac_0101",
            Kureha="kureha_9thkac/kureha_9thkac_0101",Hex="rasis_hexathlon_bpl/rasis_hexathlon_game",
            Twins="left_right_hexathlon_bpl/left_right_hexathlon_game",HexFx="effect_hexathlon_bpl/effect_hexathlon_game";
        static void Apply(StageState s,StageCue cue,Lazy<StageBindings> bindings){
            int i=Index(cue.Channel);
            if(i<0 || i>=s.Cast.Length)return;
            string key=cue.Value.StartsWith("LIVE2D_",StringComparison.Ordinal)?cue.Value.Substring(7):cue.Value;
            if(bindings!=null && key.StartsWith("i",StringComparison.Ordinal))key=bindings.Value.Resolve(key);
            if(key=="OFF" || key=="i0"){
                if(s.Cast[i].Model==KonohaFx)s.Cast[1]=new ActorPose();
                s.Cast[i]=new ActorPose();return;
            }
            if(key=="ON" || key=="i1"){s.Cast[i].Enabled=true;return;}
            if(key.StartsWith("V2026_") && key.Contains("_OUT")){
                s.Cast[i]=new ActorPose();return;
            }
            Action<string,string,string> play=(model,motion,loop)=>{
                var previous=s.Cast[i];
                // Only fill a missing continuation on an explicitly named action.
                // LiveModel.Sequence also requires the idle clip in this exact model.
                if(loop==null && bindings!=null && key.EndsWith("_"+motion,StringComparison.OrdinalIgnoreCase))
                    loop=bindings.Value.Follow(motion);
                s.Cast[i]=new ActorPose{Enabled=previous.Enabled,Model=model,Motion=motion,Loop=loop,Start=cue.Time,
                    X=540,Y=814,Width=1080,Alpha=1};
                if(previous.Model==model && previous.Enabled && previous.Start<cue.Time){
                    s.Cast[i].PreviousMotion=previous.Motion;s.Cast[i].PreviousLoop=previous.Loop;
                    s.Cast[i].PreviousStart=previous.Start;
                }
                // Match overlapping canvases as a unit. Keep the face above the far end of the lane.
                if(model==Pilica || model==Usagi){s.Cast[i].Y=450;s.Cast[i].Width=970;}
                if(model==Grace){s.Cast[i].Y=648;s.Cast[i].Width=816;}
                if(model==KonohaFx || model==Konoha){s.Cast[i].Y=708;s.Cast[i].Width=1330;}
                if(model==Kureha){s.Cast[i].Y=800;s.Cast[i].Width=736;}
                if(model==Sudden){s.Cast[i].Y=850;s.Cast[i].Width=918;}
                if(model==Mion || model==Rasis){s.Cast[i].Y=702;s.Cast[i].Width=1080;}
                if(model==Hex || model==Twins || model==HexFx){
                    // Both exported twin motions are authored on the right side of the same canvas.
                    s.Cast[i].Y=785;s.Cast[i].Width=model==Twins && i==2?-1020:1020;
                }
                if(model==Akasha){s.Cast[i].Y=805;s.Cast[i].Width=1220;}
            };
            switch(key){
                case "KUREHA_IN":case "i9":play(Kureha,"In","Idle");break;
                case "KUREHA_KEN":case "i10":play(Kureha,"Ken","Idle2");break;
                case "KUREHA_LAST":case "i11":play(Kureha,"Last","Idle3");break;
                case "OUT":case "i5":play(Kureha,"Out",null);break;
                case "V2026_PILICA_IN":play(Pilica,"In","Idle");break;
                case "V2026_PILICA_IN2":play(Pilica,"In2","Idle2");break;
                case "V2026_PILICA_LAST":play(Pilica,"In3",null);break;
                case "V2026_USAGI_IN":play(Usagi,"In2",null);break;
                case "V2026_USAGI_LAST_FRONT":play(Usagi,"In3a",null);break;
                case "V2026_USAGI_LAST_BACK":play(Usagi,"In3b",null);break;
                case "GRACE_IN":play(Grace,"In","Idle");break;
                case "GRACE_GUN1":play(Grace,"Gun1","Idle2");break;
                case "GRACE_FLY":play(Grace,"Fly","Idle3");break;
                case "GRACE_GUN2":play(Grace,"Gun2",null);break;
                case "GRACE_FINAL":play(Grace,"Final",null);break;
                case "MION_IN":play(Mion,"In","Idle");break;
                case "MION_IN2":play(Mion,"Meet_in","Meet_idle");break;
                case "MION_OUT":play(Mion,"Out1",null);break;
                case "MION_OUT2":play(Mion,"Meet_out",null);break;
                case "RASIS_I_IN":play(Rasis,"In","Idle");break;
                case "RASIS_I_OUT":play(Rasis,"Out",null);break;
                case "REDBULL5G_IN":play(Red,"In","Idle");break;
                case "REDBULL5G_DRINK":play(Red,"Drink","Idle2");break;
                case "REDBULL5G_FLY":play(Red,"Fly","Idle3");break;
                case "REDBULL5G_OUT":play(Red,"Out",null);break;
                case "BPL2_IN":play(Sudden,"In","Idle1");break;
                case "BPL2_1ST":play(Sudden,"EG1_in","EG1");break;
                case "BPL2_1STEND":play(Sudden,"EG1_out","Idle2");break;
                case "BPL2_2ND":play(Sudden,"EG2_in","EG2");break;
                case "BPL2_2NDEND":play(Sudden,"EG2_out","Idle3");break;
                case "BPL2_FULL":play(Sudden,"EG3_in","EG3");break;
                case "BPL2_EX":play(Sudden,"EG4_in",null);break;
                case "BPL2_OUT":play(Sudden,"EG4_out",null);break;
                case "i40":case "AKASHA_IN":play(Akasha,"In1","Idle");break;
                case "i41":case "AKASHA_INVERTION":play(Akasha,"In2","Idle2");break;
                case "i42":case "AKASHA_LAST":play(Akasha,"Last",null);break;
                case "BPL5_EFFECT_IN":case "BPL5_EFFECT_IN2":case "BPL5_EFFECT_IN3":
                    string suffix=key.Substring("BPL5_EFFECT_IN".Length);
                    play(KonohaFx,"In"+suffix,null);
                    s.Cast[1].Enabled=s.Cast[i].Enabled;i=1;
                    play(Konoha,"In"+suffix,suffix=="3"?null:"Idle"+suffix);break;
                default:
                    if(key.StartsWith("MION_CHANGE")){
                        string n=key.Substring(11);play(Mion,"Change"+n,"Idle"+n);
                    }else if(key.StartsWith("BPL3_"))Hexathlon(key,play);
                    break;
            }
        }
        static void Hexathlon(string key,Action<string,string,string> play){
            var parts=key.Split('_');if(parts.Length!=3)return;
            var actor=parts[1];var action=parts[2];
            if(actor=="EFFECT"){play(HexFx,action,null);return;}
            string model=actor=="RASIS"?Hex:Twins,side=actor=="RIGHT"?"a":actor=="LEFT"?"b":"";
            if(action=="IN1"){play(model,"In1"+side,"Idle1"+side);return;}
            if(action=="LAST"){play(model,"Last1"+side,null);return;}
            if(!action.StartsWith("CHANGE"))return;
            int n=Index(action.Substring(6));
            if(n<1 || n>6)return;
            string change="Change"+n+(n==4 && side=="b"?"":side);
            string idle="Idle"+(n+1)+side;
            if(n==1 && side=="a")idle="Idle2";
            if(n==1 && side!="a" || n==3 && side=="a" || n==4 && side=="b")idle=null;
            if(n==3 && side=="b")idle="Idle4";
            play(model,change,idle);
        }
    }
}
