using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;

namespace VoltexScope {
    // These are the background IDs in the music database, not filenames or indices into a directory listing.
    internal static class StageCatalog {
        internal static string Pack(int n){
            switch(n){
                case 0:return "0101_bridge";
                case 1:return "0102_dome";
                case 2:return "0103_space";
                case 3:return "0104_pop";
                case 4:return "0105_moon";
                case 5:return "0106_domered";
                case 6:return "0107_moon2";
                case 7:return "0108_moon3";
                case 8:case 34:return "0109_kac01";
                case 9:return "0110_blaster";
                case 10:return "0111_maxma";
                case 11:return "0112_iseki";
                case 12:case 13:case 14:case 15:case 16:return "0301_star";
                case 18:case 19:return "0302_kac02";
                case 27:return "tenkaichi";
                case 29:case 30:case 31:return "0301_star";
                case 36:return "exgate_everlast";
                case 38:return "2015_summer";
                case 39:return "303boss";
                case 40:return "tenkaichi02";
                case 41:case 42:case 43:case 44:case 45:return "kac5th_small";
                case 46:return "superstarmitsuru";
                case 47:return "grace_challenge";
                case 48:case 49:return "grace_vs_rasis";
                case 50:return "jomanda";
                case 51:return "0401_sea";
                case 53:return "kac6th_nianoa_s";
                case 54:return "kac6th_reigure_s";
                case 57:return "0402_sky";
                case 58:return "0403_tunnel";
                case 59:return "0403_city";
                case 60:return "0404_beam";
                case 61:return "0405_sakura";
                case 63:return "0408_pop2";
                case 65:return "0406_twilight";
                case 66:return "omega_hiyuki";
                case 67:return "kac7th_rasis_s";
                case 68:return "aprilfool2018";
                case 69:case 70:case 71:return "0406_twilight";
                case 73:return "kac8th_kanade_s";
                case 74:return "kac8th_lefrigh_s";
                case 72:case 75:case 76:return "0501_stage";
                case 77:return "kac8th_lefrigh_s";
                case 78:return "kac8th_kanade_s";
                case 79:return "diver_basic01";
                case 80:return "omega_inoten";
                case 81:return "diver_03_noisya";
                case 82:return "diver_basic02";
                case 83:return "kac9th_kureha";
                case 84:return "diver_02_rishna";
                case 86:return "diver_basic03";
                case 88:return "diver_basic04";
                case 87:return "diver_03_noisya";
                case 89:return "aprilfool2021";
                case 90:return "diver_04_pilica";
                case 91:case 94:return "planet";
                case 92:return "diver_xhrono";
                case 93:return "diver_mixx";
                case 95:return "diver_04_pilica";
                case 97:return "diver_05_haruka";
                case 96:return "undertale";
                case 98:return "yambr_redbull";
                case 99:return "bpl_grace";
                case 100:case 101:return "bpl_nomal";
                case 102:return "diver_06_shion";
                case 103:return "diver_07_nana";
                case 104:case 107:return "bpls3_nomal";
                case 105:return "diver_akasha";
                case 106:return "bpls3_final";
                case 108:return "bpls3_dream";
                case 109:return "diver_soul";
                case 110:case 114:return "exgate";
                case 111:return "planet_yusha";
                case 112:return "beach_night";
                case 113:return "exgate_kannagi";
                case 115:return "diver_09_rasisdeth";
                case 116:return "bpls5_final";
                case 117:return "bpls5_nomal";
                case 118:return "exgate_alive";
                case 119:return "vn2026_ehon";
                case 120:return "vn26_final";
                case 121:return "vn2026_medley";
                case 122:return "vn2026";
                default:return null;
            }
        }
    }

    // Decode on a worker using a private IFS cache. Textures and buffers only live for the current stage.
    internal sealed class StageImages : IDisposable {
        readonly GameSkin source;
        readonly Dictionary<string,GlTexture> textures=new Dictionary<string,GlTexture>();
        readonly Queue<string> requests=new Queue<string>();
        readonly Queue<KeyValuePair<string,Bitmap>> ready=new Queue<KeyValuePair<string,Bitmap>>();
        bool running,closed;
        readonly string[] shared;
        internal StageImages(GameSkin skin,string pack){
            source=skin.StageSkin();
            // Some animation-only archives refer to an atlas shared by stages from the same release.
            if(pack=="kac9th_kureha")shared=new[]{"diver_tex"};
            else if(pack.StartsWith("diver_",StringComparison.Ordinal))
                shared=new[]{"diver_tex_blue","diver_tex_white","diver_tex_purple","diver_tex","0501_stage"};
            else if(pack=="vn2026_ehon" || pack=="vn2026_medley")shared=new[]{"vn26_final","vn2026"};
            else if(pack=="planet_yusha")shared=new[]{"planet"};
            else if(pack.StartsWith("exgate",StringComparison.Ordinal))shared=new[]{"exgate","diver_tex_blue"};
            else if(pack=="bpls5_final")shared=new[]{"bpls5_nomal","bpl_nomal"};
            else if(pack=="bpl_grace" || pack=="yambr_redbull")shared=new[]{"bpl_nomal","0501_stage"};
            else shared=new string[0];
        }
        internal bool Pending {get{lock(requests)return running || ready.Count!=0;}}
        internal GlTexture Get(string key){
            GlTexture result;
            if(textures.TryGetValue(key,out result))return result;
            textures.Add(key,null);
            lock(requests){
                requests.Enqueue(key);
                if(!running){running=true;Task.Run((Action)Decode);}
            }
            return null;
        }
        void Decode(){
            while(true){
                string id;
                lock(requests){
                    if(closed || requests.Count==0){running=false;if(closed)source.Dispose();return;}
                    id=requests.Dequeue();
                }
                Bitmap image=null;
                try{
                    string path=id[0]=='~'?id.Substring(1):id;
                    image=source.Image(path,false);
                    if(image==null){
                        int split=path.IndexOf(':');
                        if(split>0)foreach(string sibling in shared){
                            image=source.Image("game_bg/gmbg_"+sibling+path.Substring(split),false);
                            if(image!=null)break;
                        }
                    }
                }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
                if(image!=null)lock(requests){
                    if(closed)image.Dispose();else ready.Enqueue(new KeyValuePair<string,Bitmap>(id,image));
                }
            }
        }
        internal void Upload(){
            for(int i=0;i<4;i++){
                KeyValuePair<string,Bitmap> pair;
                lock(requests){if(ready.Count==0)break;pair=ready.Dequeue();}
                using(var bmp=pair.Value){
                    textures[pair.Key]=new GlTexture{Id=GL.Upload(bmp,false,1,pair.Key[0]=='~'),W=bmp.Width,H=bmp.Height};
                    if(bmp.Width*bmp.Height>512*512)break;
                }
            }
        }
        public void Dispose(){
            lock(requests){
                closed=true;requests.Clear();while(ready.Count>0)ready.Dequeue().Value.Dispose();
                if(!running)source.Dispose();
            }
            foreach(var t in textures.Values)if(t!=null)GL.glDeleteTextures(1,ref t.Id);
            textures.Clear();
        }
    }

    internal sealed partial class GameScene {
        internal static int StageMode=2;
        internal bool StagePending {get{return movies!=null && movies.Pending || backgrounds!=null && backgrounds.Pending || cast!=null && cast.Pending;}}
        internal int ActorsDrawn {get;private set;}
        internal string StageError {get{return cast==null?null:cast.Failure;}}
        StagePlayback movies;
        internal int MovieObjects {get{return movies==null?0:movies.Objects;}}
        internal StageChannel[] MovieChannels {get{return movies==null?null:movies.Channels;}}
        internal int CutObjects {get{return movies==null?0:movies.CutObjects;}}
        internal string MovieError {get{return movies==null?null:movies.Error;}}
        StageTimeline timeline;
        StageState state=new StageState();
        StageCue[] cues;
        int selectedMode=-1,selectedBackground=-1,selectedSong=-1;
        LiveCast cast;
        StageImages backgrounds;
        string pack;
        void ReleaseStage(){
            if(movies!=null){movies.Dispose();movies=null;}
            if(cast!=null){cast.Dispose();cast=null;}
            if(backgrounds!=null){backgrounds.Dispose();backgrounds=null;}
            timeline=null;pack=null;cues=null;state=new StageState();
        }
        void DrawStage(Chart chart,double now){
            ActorsDrawn=0;
            if(chart==null || StageMode==0){
                if(timeline!=null)ReleaseStage();
                DrawStars(now);return;
            }
            if(cues!=chart.Stage || selectedSong!=chart.SongId || selectedBackground!=chart.Background || StageMode!=selectedMode){
                ReleaseStage();cues=chart.Stage;selectedSong=chart.SongId;selectedMode=StageMode;selectedBackground=chart.Background;
                timeline=new StageTimeline(chart,skin.Bindings);pack=StageCatalog.Pack(timeline.Background);
                if(cues.Any(c=>c.Kind=="EXMC_LABEL") && (pack==null || !pack.StartsWith("exgate",StringComparison.Ordinal))){
                    string gate=skin.Bindings.Value.GatePack(cues);
                    if(gate!=null && System.IO.File.Exists(System.IO.Path.Combine(skin.GraphicsRoot,"game_bg","gmbg_"+gate+".ifs")))pack=gate;
                }
                if(pack!=null && System.IO.File.Exists(System.IO.Path.Combine(skin.GraphicsRoot,"game_bg","gmbg_"+pack+".ifs"))){
                    backgrounds=new StageImages(skin,pack);
                    movies=new StagePlayback(skin,pack,timeline.Background,cues);
                }
                if(backgrounds!=null && (timeline.Background==66 || timeline.Background==67 || timeline.Background==73)){
                    bool kanade=timeline.Background==73;
                    for(int i=1;i<=(kanade?3:4);i++)Art((kanade?"eye_0":"c_rasis7th_kao0")+i);
                }
                if(backgrounds!=null && timeline.Background==120)Art("bg_vn26_nightsky");
                if(backgrounds!=null && timeline.Background==116){
                    Art("bpls5_stage_evil");Art("bpls5_sky_d");Art("bpls5_sea_red");Art("bpls5_stagelight_red");
                }
                if(backgrounds!=null && timeline.Background==0)
                    for(int i=0;i<16;i++)Art("bg_nor_"+i.ToString("00"));
                if(StageMode==2 && timeline.Models.Length>0)cast=new LiveCast(skin.GraphicsRoot,timeline.Models);
            }
            state=timeline.At(now);
            double beat=chart.Tempo==null?now*2:chart.Tempo.BeatAt(now);
            float pulse=(float)Math.Exp(-5*Frac(beat));
            if(movies!=null)movies.Prepare(backgrounds);
            // An authored blackout or a temporarily transparent layer is still part of this song.
            // Never switch to a guessed backdrop on an individual frame or while textures are loading.
            bool fallback=movies!=null && !movies.Pending && !movies.HasTimeline && timeline.Background!=83;
            if(movies==null || fallback)DrawStars(now);
            else Fill(0,0,W,H,.006f,.01f,.025f,1);
            if(backgrounds!=null){
                backgrounds.Upload();
                if(fallback)DrawBackdrop(now,beat,pulse);
                else movies.Draw(backgrounds,now,false);
            }
            if(cast!=null){cast.Prepare();ActorsDrawn=cast.Draw(state.Cast,now);}
            if(backgrounds!=null){
                movies.Draw(backgrounds,now,true);
                if(fallback)Highlights(now,beat,pulse);
                DrawWings(beat);
                // Measured behind the rails in direct captures. Dim only the stage, never the playable notes.
                float dim=timeline.Background==120?.56f:timeline.Background==106?.45f:timeline.Background==116?.43f:
                    timeline.Background==108?.47f:timeline.Background==103?.39f:timeline.Background==93?.07f:.27f;
                if(timeline.Background==83){
                    // In 666 the gold stage clears before the first slash. The bar-off cue
                    // and model entrance bound this pause even on a cropped practice chart.
                    float black=state.HideBars?LiveModel.Fade(now-state.BarSwitch,.22):1-LiveModel.Fade(now-state.BarSwitch,.12);
                    dim=.14f+.86f*(state.Cast[0].Model==null?black:0);
                }
                Fill(0,0,W,H,.006f,.01f,.036f,dim);
            }
            Alpha();
        }
        static int Blink(double now,int frames){
            double t=Frac(now/4.35)*4.35;
            return 1+(int)Math.Round((frames-1)*Math.Max(0,1-Math.Abs(t-2.32)/.098));
        }
        static float Frac(double value){return (float)(value-Math.Floor(value));}
        static float Sin(double value){return (float)Math.Sin(value);}
        GlTexture Art(string name,string other=null){return backgrounds.Get("game_bg/gmbg_"+(other??pack)+":"+name);}
        // IFS leaves a one-texel border around cut-outs. Keep it off the visible edges of adjoining layers.
        static void Plate(GlTexture t,float cx,float cy,float width,float height,float alpha=1,float angle=0){
            if(t==null || alpha<=0)return;
            Bind(t);float dx=width*.5f,dy=height*.5f,c=(float)Math.Cos(angle),s=Sin(angle);
            float u=1.5f/t.W,v=1.5f/t.H;
            GL.glColor4f(1,1,1,alpha);GL.glBegin(GL.QUADS);
            GL.glTexCoord2f(u,v);GL.glVertex2f(cx-dx*c+dy*s,cy-dx*s-dy*c);
            GL.glTexCoord2f(1-u,v);GL.glVertex2f(cx+dx*c+dy*s,cy+dx*s-dy*c);
            GL.glTexCoord2f(1-u,1-v);GL.glVertex2f(cx+dx*c-dy*s,cy+dx*s+dy*c);
            GL.glTexCoord2f(u,1-v);GL.glVertex2f(cx-dx*c-dy*s,cy-dx*s+dy*c);
            GL.glEnd();GL.glColor4f(1,1,1,1);
        }
        static void Full(GlTexture t,float alpha=1){Plate(t,W/2,H/2,W,H,alpha);}
        // Feather the horizons into the underlying sky instead of stretching an opaque asset to the screen edge.
        static void HorizonLayer(GlTexture t,float cy,float height,float fade,float alpha=1){
            if(t==null)return;
            Bind(t);GL.glBegin(8); // GL_QUAD_STRIP
            for(int i=0;i<4;i++){
                float v=i==0?0:i==1?fade:i==2?1-fade:1,y=cy+(v-.5f)*height;
                GL.glColor4f(1,1,1,i==0 || i==3?0:alpha);
                GL.glTexCoord2f(.004f,.004f+.992f*v);GL.glVertex2f(0,y);
                GL.glTexCoord2f(.996f,.004f+.992f*v);GL.glVertex2f(W,y);
            }
            GL.glEnd();GL.glColor4f(1,1,1,1);
        }
        // The two halves of game_tex scroll on the lane plane, just outside the laser rails.
        void DrawWings(double beat){
            string name;
            switch(pack){
                case "0102_dome":name="dome";break;
                case "0103_space":name="space";break;
                case "0104_pop":name="pop";break;
                case "0105_moon":name="moon";break;
                case "0106_domered":name="domered";break;
                case "0107_moon2":name="moon2";break;
                case "0108_moon3":name="moon3";break;
                case "0109_kac01":name="kac01";break;
                case "0110_blaster":name="blaster";break;
                case "0111_maxma":name="maxma";break;
                case "0112_iseki":name="iseki";break;
                case "0301_star":name="star";break;
                case "0402_sky":name="sky";break;
                case "0403_tunnel":name="tunnel8";break;
                case "0404_beam":name="beam8";break;
                case "0408_pop2":name="pop2";break;
                case "exg_1":case "exg_2":name="exg1";break;
                default:return;
            }
            var tex=Tex("game_tex/tex_"+name+"_no",true);if(tex==null)return;
            Add();Bind(tex);
            float offset=1-Frac(beat*.5);
            GL.glBegin(GL.QUADS);
            for(int side=-1;side<=1;side+=2){
                float edge=side*(2+Margin),outside=side*5.63f;
                float u0=.5f,u1=side<0?0:1;
                for(int j=0;j<3;j++){
                    float v0=j==0?near:j==1?.03f:.78f,v1=j==0?.03f:j==1?.78f:1;
                    GL.glColor4f(1,1,1,j==0?0:.66f);
                    V(Floor(edge,v0),u0,offset-3*v0);V(Floor(outside,v0),u1,offset-3*v0);
                    GL.glColor4f(1,1,1,j==2?0:.66f);
                    V(Floor(outside,v1),u1,offset-3*v1);V(Floor(edge,v1),u0,offset-3*v1);
                }
            }
            GL.glEnd();GL.glColor4f(1,1,1,1);Alpha();
        }
        void DrawBackdrop(double now,double beat,float pulse){
            int bg=timeline.Background;
            float dx=rollSin*110,dy=Sin(now*.6)*10,turn=(float)(beat*.032);
            if(bg==0){
                int frame=(int)(Frac(beat*.5)*16);
                Full(Art("bg_nor_"+frame.ToString("00")));return;
            }
            if(bg==120 || bg==122){
                Sky(now,beat,pulse,dx);
                return;
            }
            if(bg==38){
                HorizonLayer(Art("sum_bg"),540,920,.18f);
                HorizonLayer(Art("sum_chihei"),862+dy,540,.2f);return;
            }
            if(bg==39){
                Full(Art("boss_bg"));Add();
                Plate(Art("tex_greace_wakka"),540,675,757,757,.82f,turn);Alpha();
                Plate(Art("tex_grace_on"),540+dx,598+dy,1080,600);return;
            }
            if(bg==41 || bg==42 || bg==43 || bg==44 || bg==45 || bg==48 || bg==49){
                for(int i=-1;i<=1;i+=2)Plate(Art("bg_01_i_eab"),540+270*i,772,-i*540,1346);
                Add();Plate(Art("boss_haguruma10_i_eab"),540+dx,625,782,782,.83f,turn);
                Plate(Art("0102_ef01a_i_eab"),540,625,770,770,.3f+pulse*.15f);Alpha();
                Plate(Art("big_boss1_1a_i_eab"),540,576+dy,270,575);return;
            }
            if(bg==47){
                Plate(Art("g_challenge_grace2d"),540,702,900,900);
                Add();Plate(Art("g_challenge_light4"),540,695,1080,940,pulse*.53f);Alpha();return;
            }
            if(bg==50){Full(Art("3bg"));Plate(Art("yoshitaka_temae"),540,641+dy,528,580);return;}
            if(bg==53 || bg==54 || bg==66 || bg==67 || bg==68 || bg==73 || bg==74){
                if(bg==53 || bg==68){
                    HorizonLayer(Art("bg_sea_i_eab"),612,1036,.25f);
                    HorizonLayer(Art("bg_sea02_i_eab"),930,863,.26f);
                }
                if(bg==54)HorizonLayer(Art("bg_01c_i_eab"),650,1220,.15f);
                if(bg==73 || bg==74)Full(Art("bg_cyberspace01_i_eab","kac8th_kanade_s"));
                Add();Plate(Art("kac_hikari"),540,688,1080,866,.48f+pulse*.22f);Alpha();
                if(bg==53 || bg==54){
                    Plate(Art(bg==53?"c_nia":"c_rei"),295+dx,657+dy,431,613);
                    Plate(Art(bg==53?"c_noa":"c_gre"),785+dx,657-dy,431,613);
                }else if(bg==66 || bg==67){
                    Plate(Art("c_rasis7th_wa02"),540,652,829,829,.92f,turn);
                    var face=Art("c_rasis7th_kao0"+Blink(now,4));var body=Art("c_rasis7th");
                    if(face!=null && body!=null){
                        Plate(body,540,620+dy,563,726);
                        Plate(face,588,378+dy,76,90);
                    }
                }else if(bg==74){
                    Plate(Art("8th_right_01_i_eab"),786,622+dy,644,650);
                    Plate(Art("8th_left_01_i_eab"),240,642-dy,682,577);
                }else if(bg==68)Plate(Art("c_maxma_i_eab"),540,684+dy,850,850);
                else{
                    var face=Art("eye_0"+Blink(now,3));var body=Art("c_kanade");
                    if(face!=null && body!=null){
                        Plate(body,540,684+dy,850,850);
                        Plate(face,557,529+dy,144,127);
                    }
                }
                return;
            }
            if(bg==89){
                Full(Art(bg==89?"gmbg_star":"bg_hex_i_feb"),.65f);
                Plate(Art(bg==102?"tower_nomal":"gmbg_tower"),540,766,1080,bg==102?602:1070);
                Add();Plate(Art("gmbg_tower_light"),540,766,1080,1070,.35f+.43f*pulse);Alpha();
                Plate(Art("gmbg_emblem"),540,538+dy,420,317);return;
            }
            if(bg==109){
                Plate(Art("guruguru"),540,658,1680,1680,.8f,turn);
                Plate(Art(state.Phase%2==0?"chara_hexasoul_red":"chara_hexasoul_green"),540,740,1080,1080);
                Add();Plate(Art("eff_soulflash"),540,655,930,930,pulse*.29f);Alpha();return;
            }
            if(bg==116 || bg==117){
                bool red=bg==116 && state.Cast[0].Motion=="In2";
                Plate(Art(bg==117?"bpls5_bg_nightsky":red?"bpls5_sky_d":"bpls5_sky_a"),540,550,1080,1100);
                Plate(Art(red?"bpls5_sea_red":"bpls5_sea"),540,1060,1080,388);
                Plate(Art(red?"bpls5_stage_evil":"bpls5_stage"),540+dx,842+dy,1200,1000);
                Add();Plate(Art(red?"bpls5_stagelight_red":"bpls5_stagelight_white"),540+dx,622+dy,1200,444,.45f+pulse*.4f);Alpha();
                return;
            }
            if(bg==105){
                bool intense=state.Cast[0].Motion=="In2";
                Plate(Art(intense?"bg_space_blue":"bg_sky_blue"),540,414,1080,722);
                Full(Art(intense?"bg_boothshinden_on":"bg_boothshinden"));
                Add();Plate(Art("ef_magic_a_i_eab"),540,658,870,870,.72f,turn);
                Plate(Art("ef_magic_b_i_eab"),540,658,817,817,.42f+pulse*.38f,-turn);Alpha();return;
            }
            if(bg==99 || bg==100 || bg==101 || bg==104 || bg==106 || bg==107 || bg==108){
                bool arena=bg>=104;
                string basis=arena?"bg_arena_bpl3_final":"bg_nemsys_arena_sky";
                Full(Art(basis,bg==108?"bpls3_nomal":pack));
                Add();Plate(Art(arena?"ef_arena_fans":"bg_nemsys_sairiumu"),540,950,1080,320,.6f+.32f*pulse);
                if(bg==108)Full(Art("ex_uchuu_red"),.6f);
                Alpha();return;
            }
            if(bg==91 || bg==94){
                Plate(Art("planetbg_star_i_eab","planet"),540,664,1480,1480,.86f,turn*.15f);
                Plate(Art("blackhall_i_eab","planet"),540,630,660,660,.87f,-turn);
                Plate(Art("planet_center_i_eab","planet"),540,630,460,460,.9f,turn);
                Plate(Art("planet_saturn_a_i_eab","planet"),150+dx,542+dy,350,212);
                Plate(Art("planet_earth_a_i_eab","planet"),910+dx,826-dy,248,248);
                return;
            }
            if(bg==110 || bg==113 || bg==114 || bg==118){
                Add();Plate(Art("bg_coa_red_i_eab"),540,705,1260,1260,.65f);
                Plate(Art("bg_exgate_magic_circle_tsumami","exgate"),540,670,920,920,.55f,turn);
                Plate(Art("bg_exgate_magic_circle_digital","exgate"),540,670,810,810,.6f,-turn);
                Alpha();
                if(bg==118){
                    HorizonLayer(Art("bg_alive_born_mt_i_feb"),764,525,.14f);
                    Plate(Art("alive_satan_body_c_i_feb"),540,656+dy,940,636);
                }
                if(bg==113){
                    Plate(Art("kannagi_cloud"),540,860+dy,1100,452);
                    Plate(Art("kannagi_sethu_b_i_eab"),540,814+dy,1300,1130);
                }
                for(int i=-1;i<=1;i+=2)Plate(Art("exgate_gparts_b_i_eeb","exgate"),540+470*i,720,-i*340,790);
                return;
            }
            if(bg==112){
                Plate(Art("bgsky"),540,540,1080,1080);Plate(Art("moon"),640+dx,453,242,242);
                Plate(Art("chihei"),540,1000+dy,1080,918);return;
            }
            if(bg==72 || bg==75 || bg==76 || bg==92 || bg==98){
                Full(Art("bg_nemsys_arena_dark","bpl_nomal"),.75f);
                Plate(Art("screen_1a_1_i_eab"),540,645,1058,730,.55f);
                Plate(Art("stage_b_1_i_eab","0501_stage"),540,950,1080,316);
                Add();Plate(Art("ap_light_laser05a_i_eab","0501_stage"),204,666,225,1140,.75f,-.32f+Sin(beat*.5)*.23f);
                Plate(Art("ap_light_laser05b_i_eab","0501_stage"),876,666,225,1140,.75f,.32f-Sin(beat*.5)*.23f);Alpha();return;
            }
            if(bg>=77){
                string variant=bg==82 || bg==93?"purple":bg==86 || bg==88?"white":"blue";
                string set="diver_tex_"+variant;
                Full(Art(variant=="purple"?"bg_starpur":variant=="blue"?"bg_star":"bg_star_yell",set));
                Add();Plate(Art("hanikamu_b",set),540,821,1080,700,.55f);
                Plate(Art("loop_ball_"+variant+"_"+((int)(Frac(beat/4)*15)).ToString("000"),set),540,646,488,488,.65f,turn);
                Plate(Art("ef_en_"+variant,set),540,646,604,604,.38f+pulse*.25f,-turn);Alpha();
                switch(bg){
                    case 78:case 80:case 84:Plate(Art("02_c_rishna01"),540,671+dy,804,804);break;
                    case 81:case 87:Plate(Art("03_c_noisya01"),540,678+dy,1104,828);break;
                    case 90:case 95:Plate(Art("pilica_bg_i_eeb"),540,672+dy,1200,800);break;
                    case 97:Plate(Art("haruka_a_i_eeb"),540,675+dy,662,812);break;
                    case 102:HorizonLayer(Art("bg_utyuu"),670,1200,.12f);Plate(Art("chara_shion_i_eeb"),540,606+dy,848,586);break;
                    case 103:HorizonLayer(Art("bg_angelfall"),710,1170,.12f);Plate(Art("chara_nana_c_i_eeb"),540,695+dy,920,900);break;
                    case 115:Plate(Art("rasisd_body1_i_eeb"),540,735+dy,790,966);break;
                }
                return;
            }
            Full(Art(bg==61?"bg_no":"bg"),bg==4?.45f:.85f);
            if(bg==2)Full(Art("bg_star_02"),.35f);
            if(bg==4 || bg==6 || bg==7 || bg==65 || bg==71 || bg==69 || bg==70){
                HorizonLayer(Art("bg_moon"),665,510,.24f);
                Plate(Art("moon"),540+dx,548+dy,332,332);
                Add();Plate(Art("moon_shine"),540+dx,548+dy,520,520,.64f+pulse*.27f);Alpha();
            }
            if(bg==51 || bg==57 || bg==65 || bg>=69 && bg<=71 || pack=="0301_star"){
                var sky=Art(pack=="0301_star"?"3bg":"3bg0");
                for(int i=-1;i<=1;i+=2)Plate(sky,540+i*270,960,-i*541,1920);
                if(bg==51 || bg==57){
                    Add();Plate(Art(bg==51?"4gs_komawa_i_eab":"rainwa01_i_eab"),540+dx,686,790,790,.67f,turn);Alpha();
                }else if(pack=="0301_star")Plate(Art("core"),540+dx,686+dy,620,1100,.9f);
                else Plate(Art("moon"),540+dx,498+dy,288,288);
            }
            if(bg==59){Plate(Art("city"),540,622+dy,1080,300);Plate(Art("grid"),540,1079,1080,692,.8f);}
            if(bg==61){
                HorizonLayer(Art("bg_pink2"),900,820,.3f,.9f);
                HorizonLayer(Art("bg_sakura2"),565,690,.28f,.82f);
                Add();Plate(Art("sakura_hikari"),540,605,592,940,.72f);Alpha();
            }
            if(bg==63){Plate(Art("dot2"),540,658,1080,657,.74f);Plate(Art("iro2"),540,1060,1080,460,.7f);}
            if(bg==1 || bg==5 || bg==58 || bg==60){
                Add();
                for(int j=0;j<6;j++){
                    float p=Frac(beat*.1+j/6.0),w=120+1540*p*p;
                    var ring=bg==60?Art("bg_0"+(1+j)+"_i_eab"):Art("0102_ef01",bg==58?"0102_dome":pack);
                    Plate(ring,540+dx,654,w,w,Sin(p*Math.PI)*(bg==60?.52f:.22f),turn*(j%2==0?1:-1));
                }
                Alpha();
            }
            if(bg>=8 && bg<=50 && pack!="0301_star"){
                Plate(Art("kac_chihei"),540,787,1080,677);Add();
                Plate(Art("kac_hikari"),540,654,800,1256,.65f+pulse*.24f);
                Plate(Art("0102_ef01"),540,654,655,655,.7f,turn);Alpha();
            }
        }
        void Sky(double now,double beat,float pulse,float dx){
            var phase=state.Phase;
            float drift=Sin(now*.42)*25;
            if(pack=="vn26_final"){
                Full(Art("bg_vz26_realsky"));
                if(phase>=5 || state.Cast[1].Motion=="In3"){
                    Plate(Art("bg_vn26_nightsky"),540,798,1080,1490);
                    Plate(Art("vz26_moon_i_eab"),758+dx,443,172,194);
                }else{
                    Plate(Art("bg_vz26_sky1"),540,514,1080,700);
                    Plate(Art("bg_vz26_sun_i_eab"),692+dx,434,195,205,1,(float)beat*.02f);
                    Plate(Art("bg_vz26_cloud1_i_eab"),200+drift,483,405,184);
                    Plate(Art("bg_vz26_cloud2_i_eab"),810-drift,535,408,209);
                }
                Plate(Art("bg_vz26_mountain"),540,660,1080,276);
                Plate(Art("bg_vz26_catsle_i_eab"),537+dx*.4f,544,555,421);
                Plate(Art("bg_vz26_hill_i_eab"),540,849,1120,492);
                Plate(Art("bg_vz26_ground"),540,1214,1080,510);
                for(int i=-1;i<=1;i+=2){
                    Plate(Art(i<0?"vz26_tree_f_i_eab":"vz26_tree_b_i_eab"),540+i*460+dx,646,407,481,1,.025f*Sin(beat*.3+i));
                    Plate(Art("bg_vz26_flowerbush1_i_eab"),540+i*360+dx,891,-i*580,247);
                    Plate(Art("bg_vz26_bush1_i_eab"),540+i*340+dx,1048,-i*760,225);
                }
                if(phase<2){
                    Plate(Art("bg_vz26_book"),540,1002,1080,291);
                    Plate(Art("bg_vz26_maku"),540,206,1080,446);
                }
            }else{
                Full(Art("bg_vz26_kyotai"));Plate(Art("bg_vz26_ground"),540,974,1080,770);
                Add();Plate(Art("bg_vz26_coa_i_eab"),540,680,1172,1172,.63f+pulse*.16f);Alpha();
            }
        }
        void Highlights(double now,double beat,float pulse){
            int bg=timeline.Background;
            if(bg==93 && state.Phase!=0){
                Add();Full(Art("hibi_g_i_feb_00"),.26f);
                Plate(Art("5_ne_eff_03a_i_feb"),540,647,850,850,.28f,(float)(-beat*.09));Alpha();
            }
            bool petals=bg==61 || bg==113,magic=bg==120 || bg==119 || bg==121;
            float focus=rollSin*95;
            if(!petals && !magic)Add();
            for(int i=0;i<32;i++){
                float p=Frac(beat*.029+i*.61803399),side=i%2==0?1:-1;
                float x=540+focus+side*(110+Frac(i*.347)*418)+Sin(i+now*.64)*44;
                float y=petals || magic?230+1100*p:1310-1090*p;
                float w=(15+Frac(i*.731)*45)*(.75f+.45f*pulse),a=Sin(p*Math.PI);
                if(petals)Plate(Art(bg==61?"sakura_0"+(i%3+1):"kannagi_hanabira_i_eab"),x,y,w,w*.8f,a,(float)now+i);
                else if(magic)Plate(Art("vz26_star"+(i%4+1)+"_i_eab"),x,y,w*.66f,w*.82f,a*.86f,(float)now*.51f+i);
                else if(bg==3)Plate(Art(i%2==0?"star02":"circle_b"),x,y,w,w,a*.6f,(float)now*.6f+i);
                else if(bg==96)Plate(Art(i%2==0?"heart":"particle_star"),x,y,w,w,a*.8f,(float)now*.35f+i);
                else Plate(Tex(Stage+"particle_glow_0"+(1+i%5)),x,y,w*1.5f,w*1.5f,a*.72f);
            }
            Alpha();
            double elapsed=now-state.Change;
            if(elapsed>=0 && elapsed<.32)Fill(0,0,W,H,.7f,.86f,1,.20f*(1-(float)elapsed/.32f));
        }
    }
}
