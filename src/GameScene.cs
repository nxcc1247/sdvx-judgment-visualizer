using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;

namespace VoltexScope {
    internal sealed class HudInfo {
        public string Title="",Artist="",Kind="",Level="",Bpm="",Jacket;
    }

    // Draws the play screen in the game's 1080x1920 portrait coordinates from the locally installed game's textures.
    // Track geometry was measured from a direct capture at CAM_RotX 0 and CAM_Radi -0.25: lane width grows linearly
    // with y, L(y)=0.2365*(y-598.4). The chart's camera moves that lane; see LaneCamera and SetLens.
    internal sealed partial class GameScene : IDisposable {
        internal const float W=1080,H=1920;
        internal static readonly Size ScreenSize=new Size((int)W,(int)H);
        internal const float CritY=1355,FarY=662; // the far end at the reference camera, also used to place the side track
        const float Horizon=598.4f,Margin=GameLaser.Width;
        static readonly float LaneAtCrit=.2365f*(CritY-Horizon),A=(CritY-Horizon)/(FarY-Horizon)-1;
        // Roll turns the lane about the screen centre. A spin turns it about SpinCentreY on the centre line, where the far
        // end of the lane rests: in direct captures the far end stays near there while the lane comes round
        // (サイハテ MXM bar 45).
        const float CentreY=960,SpinCentreY=660;
        // Lens of the frame being drawn: horizon line, lane width at the judgement line, depth factor, the lane's roll and
        // spin, and the lean of the judgement line and controller, which roll with the lane but do not spin.
        float horizon=Horizon,laneAtCrit=LaneAtCrit,depth=A,near=-.06f,rollCos=1,rollSin=0,spinCos=1,spinSin=0,leanCos=1,leanSin=0;
        const string Notes="ver06/game_notes:",Lane="ver06/game_lane:",Effect="ver06/game_effect:",Hud="ver07/game_hud:",
            Line="ver07/game_nemsys:",Level="ver07/psd_level:",Stage="game_bg/gmbg_0103_space:";
        readonly GameSkin skin;
        readonly Dictionary<string,GlTexture> textures=new Dictionary<string,GlTexture>();
        readonly Dictionary<string,GlTexture> labels=new Dictionary<string,GlTexture>();
        readonly float trackAnisotropy=GL.TrackAnisotropy();
        float pixelScale=1;
        internal string Controller="game_nemsys/nemsys_0047";
        readonly bool hasScoreFont,hasTimingFont;
        internal GameScene(GameSkin skin){
            this.skin=skin;hasScoreFont=skin.HasFamily("Atilla Wide");hasTimingFont=skin.HasFamily("Continuum Medium");
        }

        struct P {public float X,Y,Wc;}
        // Lane position u (lane widths from the centre) and depth v (0 at the judgement line, 1 at the far end) on screen.
        // Roll turns the picture about the screen centre; it is applied before the homogeneous divide, so textures stay
        // perspective correct.
        P Floor(float u,float v){
            float w=1+depth*v,r=1/w,x=u*laneAtCrit*r,y=horizon+(CritY-horizon)*r-CentreY;
            float sx=x*rollCos-y*rollSin,sy=CentreY+x*rollSin+y*rollCos-SpinCentreY;
            return new P{X=W/2+sx*spinCos-sy*spinSin,Y=SpinCentreY+sx*spinSin+sy*spinCos,Wc=w};
        }
        // The lane seen from the camera's pitch (radians) and distance; see LaneCamera for how the chart sets them. The
        // horizon rises with tan(pitch), the lane's width at the judgement line scales with 1/distance and its depth
        // factor with cos(pitch)/distance, from the measured lane at the rest camera.
        void SetLens(double pitch,double radius,float roll,float spin,float lean){
            horizon=(float)(CritY-(CritY-Horizon)*LaneCamera.HorizonRise(pitch));
            laneAtCrit=LaneAtCrit*(float)LaneCamera.WidthScale(radius);
            depth=(float)(A*LaneCamera.DepthScale(pitch,radius));
            near=-Math.Min(.06f,.65f/depth); // keep the near edge in front of the camera when it moves in close
            rollCos=(float)Math.Cos(roll*Math.PI/180);rollSin=(float)Math.Sin(roll*Math.PI/180);
            spinCos=(float)Math.Cos(spin*Math.PI/180);spinSin=(float)Math.Sin(spin*Math.PI/180);
            leanCos=(float)Math.Cos((roll+lean)*Math.PI/180);leanSin=(float)Math.Sin((roll+lean)*Math.PI/180);
        }
        static void V(P p,float s,float t){GL.glTexCoord2f(s,t);GL.glVertex4f(p.X*p.Wc,p.Y*p.Wc,0,p.Wc);}
        static float LaneU(int lane){return lane<4?lane-1.5f:lane==4?-1:1;}
        // A wide laser spans twice the usual range, past the lane edges.
        static float KnobU(float x,bool wide){return GameLaser.LaneX(x,wide);}
        static void Alpha(){GL.glBlendFunc(GL.SRC_ALPHA,GL.ONE_MINUS_SRC_ALPHA);}
        static void Add(){GL.glBlendFunc(GL.SRC_ALPHA,GL.ONE);}

        GlTexture Tex(string id,bool repeat=false){
            GlTexture t;
            if(textures.TryGetValue(id,out t))return t;
            var bmp=skin.Image(id);
            if(bmp==null && id.StartsWith(Hud,StringComparison.Ordinal))
                bmp=skin.Image("ver06/game_hud:"+id.Substring(Hud.Length));
            float filtering=id.StartsWith(Notes,StringComparison.Ordinal) || id.StartsWith(Lane,StringComparison.Ordinal)?trackAnisotropy:1;
            if(bmp!=null && id==Effect+"ef_error"){
                using(var pale=ReplayErrorImage(bmp))t=new GlTexture{Id=GL.Upload(pale,false),W=bmp.Width,H=bmp.Height};
            }else t=bmp==null?null:new GlTexture{Id=GL.Upload(bmp,repeat,filtering),W=bmp.Width,H=bmp.Height};
            textures[id]=t;return t;
        }
        // Mix the original artwork with warm ivory, preserving its alpha mask and edges.
        internal static Bitmap ReplayErrorImage(Bitmap source){
            var result=new Bitmap(source.Width,source.Height);
            using(var g=Graphics.FromImage(result))
            using(var attributes=new ImageAttributes()){
                var color=new ColorMatrix{Matrix00=.55f,Matrix11=.55f,Matrix22=.55f,Matrix33=.82f,
                    Matrix40=.45f,Matrix41=.42f,Matrix42=.38f};
                attributes.SetColorMatrix(color);
                g.CompositingMode=CompositingMode.SourceCopy;
                g.DrawImage(source,new Rectangle(0,0,result.Width,result.Height),0,0,source.Width,source.Height,GraphicsUnit.Pixel,attributes);
            }
            return result;
        }
        GlTexture ErrorTexture(){
            return Tex(Effect+"ef_error")??Label("ERROR",UiSkin.Latin,26,Color.FromArgb(209,255,214,181));
        }
        GlTexture File(string path){
            GlTexture t;
            if(path==null)return null;
            if(textures.TryGetValue(path,out t))return t;
            try{using(var bmp=new Bitmap(path))t=new GlTexture{Id=GL.Upload(bmp,false),W=bmp.Width,H=bmp.Height};}
            catch(ArgumentException){t=null;}catch(System.IO.IOException){t=null;}
            textures[path]=t;return t;
        }
        static void Bind(GlTexture t){if(t==null){GL.glDisable(GL.TEXTURE_2D);return;}GL.glEnable(GL.TEXTURE_2D);GL.glBindTexture(GL.TEXTURE_2D,t.Id);}
        void FloorQuad(GlTexture t,float u0,float u1,float v0,float v1){
            Bind(t);GL.glBegin(GL.QUADS);V(Floor(u0,v0),0,1);V(Floor(u1,v0),1,1);V(Floor(u1,v1),1,0);V(Floor(u0,v1),0,0);GL.glEnd();
        }
        // A floor point with its texture coordinates. Polygons are clipped on the floor, where texture coordinates
        // still vary linearly, before they are projected.
        struct Corner {
            public float U,V,S,T;
            public Corner(float u,float v,float s,float t){U=u;V=v;S=s;T=t;}
        }
        readonly List<Corner> clipIn=new List<Corner>(),clipOut=new List<Corner>();
        // Keeps the part of the polygon in clipIn where side*(v-limit) >= 0.
        void ClipDepth(float limit,float side){
            clipOut.Clear();
            for(int i=0;i<clipIn.Count;i++){
                var a=clipIn[i];var b=clipIn[(i+1)%clipIn.Count];
                float da=side*(a.V-limit),db=side*(b.V-limit);
                if(da>=0)clipOut.Add(a);
                if((da>=0)!=(db>=0)){float k=da/(da-db);clipOut.Add(new Corner(a.U+(b.U-a.U)*k,a.V+(b.V-a.V)*k,a.S+(b.S-a.S)*k,a.T+(b.T-a.T)*k));}
            }
            clipIn.Clear();clipIn.AddRange(clipOut);
        }
        // Lasers are drawn every frame in many short segments, so the corners go straight into the clip buffer.
        void FloorPolygon(GlTexture t,float from,float to,Corner a,Corner b,Corner c){
            clipIn.Clear();clipIn.Add(a);clipIn.Add(b);clipIn.Add(c);DrawClipped(t,from,to);
        }
        void FloorPolygon(GlTexture t,float from,float to,Corner a,Corner b,Corner c,Corner d){
            clipIn.Clear();clipIn.Add(a);clipIn.Add(b);clipIn.Add(c);clipIn.Add(d);DrawClipped(t,from,to);
        }
        void DrawClipped(GlTexture t,float from,float to){
            ClipDepth(from,1);ClipDepth(to,-1);
            if(clipIn.Count<3)return;
            Bind(t);GL.glBegin(GL.POLYGON);foreach(var c in clipIn)V(Floor(c.U,c.V),c.S,c.T);GL.glEnd();
        }
        static void Rect(GlTexture t,float x,float y,float w,float h,float alpha=1,float bottom=1,float top=0){
            if(t==null)return;
            Bind(t);GL.glColor4f(1,1,1,alpha);
            GL.glBegin(GL.QUADS);GL.glTexCoord2f(0,top);GL.glVertex2f(x,y+h*top);GL.glTexCoord2f(1,top);GL.glVertex2f(x+w,y+h*top);
            GL.glTexCoord2f(1,bottom);GL.glVertex2f(x+w,y+h*bottom);GL.glTexCoord2f(0,bottom);GL.glVertex2f(x,y+h*bottom);GL.glEnd();GL.glColor4f(1,1,1,1);
        }
        static void Sprite(GlTexture t,float cx,float cy,float w,float h,float alpha=1){Rect(t,cx-w/2,cy-h/2,w,h,alpha);}
        const float NoteTimingHeight=38,HitTimingHeight=45;
        // In the 42 px atlases the solid ERROR letters occupy 27 rows; EARLY and LATE occupy 12.
        static SizeF ErrorSize(GlTexture texture,float timingHeight){
            if(texture==null)return SizeF.Empty;
            float height=timingHeight*12/27;
            return new SizeF(height*texture.W/texture.H,height);
        }
        static void Fill(float x,float y,float w,float h,float r,float g,float b,float a){
            GL.glDisable(GL.TEXTURE_2D);GL.glColor4f(r,g,b,a);
            GL.glBegin(GL.QUADS);GL.glVertex2f(x,y);GL.glVertex2f(x+w,y);GL.glVertex2f(x+w,y+h);GL.glVertex2f(x,y+h);GL.glEnd();GL.glColor4f(1,1,1,1);
        }

        // Text is rasterised once per size with GDI+ at the current pixel density, then drawn as a texture.
        GlTexture Label(string text,string family,float px,Color color,bool glow=false,Color? top=null){
            string key=text+"|"+family+"|"+px+"|"+color.ToArgb()+"|"+glow+"|"+(top.HasValue?top.Value.ToArgb():0)+"|"+pixelScale;
            GlTexture t;
            if(labels.TryGetValue(key,out t))return t;
            float s=pixelScale;var fam=skin.Family(family);
            var style=new[]{FontStyle.Regular,FontStyle.Bold,FontStyle.Italic}.First(fam.IsStyleAvailable);
            using(var path=new GraphicsPath()){
                path.AddString(text,fam,(int)style,px*s,new PointF(6*s,4*s),StringFormat.GenericTypographic);
                var b=path.GetBounds();
                using(var bmp=new Bitmap(Math.Max(1,(int)Math.Ceiling(b.Right+6*s)),Math.Max(1,(int)Math.Ceiling(b.Bottom+6*s))))
                using(var g=Graphics.FromImage(bmp)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    if(glow)for(int i=7;i>=2;i-=2)using(var pen=new Pen(Color.FromArgb(40,color),i*s){LineJoin=LineJoin.Round})g.DrawPath(pen,path);
                    using(var brush=new LinearGradientBrush(new RectangleF(0,b.Top-1,1,Math.Max(2,b.Height+2)),top??color,color,90f))g.FillPath(brush,path);
                    t=new GlTexture{Id=GL.Upload(bmp,false),W=bmp.Width/s,H=bmp.Height/s,GlyphTop=b.Top/s,GlyphBottom=b.Bottom/s};
                }
            }
            labels[key]=t;return t;
        }
        // align: 0 left edge at x, 1 centred on x, 2 right edge at x; the glyphs' vertical centre sits on cy
        float Text(string text,string family,float px,Color color,float x,float cy,int align=0,bool glow=false,Color? top=null){
            var t=Label(text,family,px,color,glow,top);float inner=t.W-12;
            float left=align==0?x:align==1?x-inner/2:x-inner;
            Rect(t,left-6,cy-(t.GlyphTop+t.GlyphBottom)/2,t.W,t.H);
            return inner;
        }

        // Reuse digit textures: sustained notes can change all three counters several times per beat.
        void Counter(int number,float px,Color color,float x,float cy,bool centered=false,bool glow=false,Color? top=null,string format="D4"){
            string digits=number.ToString(format,System.Globalization.CultureInfo.InvariantCulture);
            float advance=Label("0","Atilla Wide",px,color,glow,top).W-12;
            float left=x-digits.Length*advance*(centered?.5f:1);
            foreach(char digit in digits){
                var glyph=Label(digit.ToString(),"Atilla Wide",px,color,glow,top);
                Rect(glyph,left+(advance-glyph.W)/2,cy-(glyph.GlyphTop+glyph.GlyphBottom)/2,glyph.W,glyph.H);
                left+=advance;
            }
        }

        internal void Draw(Frame f,Chart chart,HudInfo info,float scale){
            scale=Math.Max(1,scale);
            if(Math.Abs(scale-pixelScale)>.01f){foreach(var l in labels.Values){int id=l.Id;GL.glDeleteTextures(1,ref id);}labels.Clear();pixelScale=scale;}
            double now=f.ScreenTime,origin=f.Units(now,Frame.GameLaneUnits);
            Func<double,float> vOf=t=>1-f.ScrollDepth(t,origin,Frame.GameLaneUnits);
            Func<double,float> laserV=t=>LaserReach*vOf(t)+LaserLead;
            var source=chart??f.ReplayChart;
            if(source==null)SetLens(LaneCamera.RestPitch,LaneCamera.RestRadius,0,0,0);
            else{
                var camera=source.Camera;
                double cameraTime=Math.Max(0,now);float lean,spin=camera.SpinAt(cameraTime,out lean);
                SetLens(camera.PitchAngleAt(cameraTime),camera.RadiusAt(cameraTime),camera.RollAt(cameraTime),spin,lean);
            }
            DrawStage(source,now);
            // The stage can take the lane surface out of view while notes, lasers and inputs keep playing.
            float surface=state.LaneVisibility(now);
            if(surface>0){
                DrawTrack(surface);
                if(source!=null && !state.HideBars)DrawBarLines(source.Measures,f,now,vOf,surface);
            }
            var pressed=f.ButtonMaskAt(now);
            if(f.Review && source!=null)pressed&=source.PreviewMaskAt(now);
            Add();
            for(int lane=0;lane<6;lane++){
                string beam;double at;if(!LatestBeam(f,lane,now,out beam,out at))continue;
                float u=LaneU(lane),half=lane<4?.5f:1f;
                GL.glColor4f(1,1,1,BeamAlpha*(1-(float)((now-at)/BeamFade)));FloorQuad(Tex(beam),u-half,u+half,0,.35f);
            }
            GL.glColor4f(1,1,1,1);Alpha();
            DrawNotes(f,now,vOf,pressed);
            DrawLasers(f,now,f.TimeAt(origin-Frame.GameLaneUnits*LaserLead/LaserReach,Frame.GameLaneUnits),laserV);
            // EX3 cuts cross the lane in 666, behind the review labels and controller.
            if(movies!=null)movies.DrawCut(backgrounds,now);
            if(f.Review && !f.HideReplayLabels)DrawReview(f,vOf);
            DrawLine(now);
            DrawDeck(f,now);
            DrawCursors(f,now,laserV);
            if(!f.Review || !f.HideReplayLabels)DrawJudgements(f,now,pressed);
            DrawHud(f,info,now,f.ChainAt(now));
            if(f.Review)DrawTiming(f,now);
        }
        void DrawStars(double now){
            Fill(0,0,W,H,.01f,.015f,.04f,1);
            var stars=Tex(Stage+"bg_star_02",true);
            if(stars!=null){Add();Bind(stars);GL.glColor4f(.8f,.85f,1,1);
                GL.glBegin(GL.QUADS);GL.glTexCoord2f(0,0);GL.glVertex2f(0,0);GL.glTexCoord2f(2.2f,0);GL.glVertex2f(W,0);
                GL.glTexCoord2f(2.2f,4);GL.glVertex2f(W,H);GL.glTexCoord2f(0,4);GL.glVertex2f(0,H);GL.glEnd();GL.glColor4f(1,1,1,1);
                var rnd=new Random(5);
                for(int i=0;i<18;i++){
                    float drift=(float)((now*6+i*37)%40)-20;
                    Sprite(Tex(Stage+"particle_glow_0"+(1+rnd.Next(5))),(float)rnd.NextDouble()*W,260+(float)rnd.NextDouble()*1000+drift,50+rnd.Next(70),50+rnd.Next(70),.5f);
                }
                Alpha();}
        }
        // A line along the lane, half lane widths either side of u, anti-aliased by hand. Polygons are not: a line one or two
        // pixels wide jumps between one and two pixel columns, and below a pixel it falls between pixel centres and is
        // not drawn at all (the centre divider, which runs straight up the screen, vanished over the far half of the lane).
        // Each side fades out over one pixel around the true edge through a two-texel ramp, so the line covers exactly
        // its width; below a pixel it keeps a one-pixel core and the colour's alpha carries the part of a pixel it covers.
        void LaneLine(float u,float half,float r,float g,float b,float a){
            const int Pieces=24;
            Bind(Ramp());GL.glBegin(GL.QUADS);
            foreach(int side in new[]{-1,1})
                for(int i=0;i<Pieces;i++){
                    float v0=near+(1-near)*i/Pieces,v1=near+(1-near)*(i+1)/Pieces;
                    LineSide(u,half,v0,r,g,b,a,0);LineSide(u,half,v0,r,g,b,a,side);
                    LineSide(u,half,v1,r,g,b,a,side);LineSide(u,half,v1,r,g,b,a,0);
                }
            GL.glEnd();GL.glColor4f(1,1,1,1);
        }
        // The line's centre (side 0) or the outer end of its fade on one side. The ramp's texel centres sit at s 0.25
        // (clear) and 0.75 (opaque), and s falls by 0.5 per screen pixel from the centre outwards.
        void LineSide(float u,float half,float v,float r,float g,float b,float a,int side){
            float pixelsPerUnit=laneAtCrit*pixelScale/(1+depth*v),width=2*half*pixelsPerUnit,core=Math.Max(1,width);
            GL.glColor4f(r,g,b,a*Math.Min(1,width));
            float offset=side==0?0:(core/2+.5f)/pixelsPerUnit;
            V(Floor(u+side*offset,v),side==0?.75f+.5f*(core/2-.5f):.25f,.5f);
        }
        GlTexture ramp;
        GlTexture Ramp(){
            if(ramp!=null)return ramp;
            using(var bmp=new Bitmap(2,1)){
                bmp.SetPixel(0,0,Color.FromArgb(0,255,255,255));bmp.SetPixel(1,0,Color.White);
                ramp=new GlTexture{Id=GL.Upload(bmp,false),W=2,H=1};
            }
            GL.glTexParameteri(GL.TEXTURE_2D,GL.TEXTURE_MIN_FILTER,GL.LINEAR); // no mipmaps: the ramp is always about a texel per pixel
            textures["lane line ramp"]=ramp;
            return ramp;
        }
        void DrawTrack(float surface){
            float edge=2+Margin;
            uint color=state.ClearColor;
            GL.glColor4f(0,0,0,.82f*surface);FloorQuad(null,-edge,edge,near,1);
            if(color!=0){
                GL.glColor4f((color>>16&255)/255f,(color>>8&255)/255f,(color&255)/255f,(color>>24)/255f*surface);
                FloorQuad(null,-edge,edge,near,1);
            }
            GL.glColor4f(.02f,.09f,.16f,.55f*surface);FloorQuad(null,-edge,-2,near,1);
            GL.glColor4f(.16f,.02f,.10f,.55f*surface);FloorQuad(null,2,edge,near,1);
            for(int i=-1;i<=1;i++){float c=i==0?.42f:.36f;LaneLine(i,.011f,c,c,c,.9f*surface);}
            LaneLine(-2,.012f,.15f,.55f,.85f,surface);
            LaneLine(2,.012f,.85f,.25f,.6f,surface);
            Add();LaneLine(-edge+.0025f,.0325f,.2f,.75f,1,surface);
            LaneLine(edge-.0025f,.0325f,1,.3f,.8f,surface);Alpha();
            GL.glDisable(GL.TEXTURE_2D);
            var a=Floor(-edge-.1f,.55f);var b=Floor(edge+.1f,.55f);var c2=Floor(edge+.1f,1.01f);var d=Floor(-edge-.1f,1.01f);
            GL.glBegin(GL.QUADS);GL.glColor4f(.01f,.015f,.04f,0);GL.glVertex2f(a.X,a.Y);GL.glVertex2f(b.X,b.Y);
            GL.glColor4f(.01f,.015f,.04f,.95f*surface);GL.glVertex2f(c2.X,c2.Y);GL.glVertex2f(d.X,d.Y);GL.glEnd();GL.glColor4f(1,1,1,1);
        }
        // Bar lines as in direct captures: a soft grey-white line across the whole track, knob lanes included, at the start
        // of each measure. Across it the captures show a core about 2 px thick that peaks near the brightness of the lane
        // dividers (135-160 over a black lane), inside a glow fading out over about 5 px on either side; the same light in one
        // crisp pure-white line stood out far more than in the game. The size does not change with distance. It travels with
        // the notes from the far end on and goes out at the judgement line. Below 1 px on screen the core widens and dims so
        // it does not flicker.
        const float BarCore=.55f,BarGlow=.35f,BarGlowWidth=5;
        void DrawBarLines(double[] measures,Frame f,double now,Func<double,float> vOf,float surface){
            int i=Array.BinarySearch(measures,now);i=i<0?~i:i+1;
            float edge=2+Margin,half=Math.Max(1,.6f/pixelScale),alpha=BarCore/half*surface;
            for(double end=now+f.AheadFor(Frame.GameLaneUnits);i<measures.Length && measures[i]<=end;i++){
                float v=vOf(measures[i]);
                if(v<=0 || v>1)continue;
                var line=new Frame2(Floor(-edge,v),Floor(edge,v));
                line.Fade(0,line.Length,-half-BarGlowWidth,-half,0,BarGlow*surface);
                line.Fade(0,line.Length,half,half+BarGlowWidth,BarGlow*surface,0);
                line.Quad(null,0,line.Length,-half,half,alpha);
            }
        }
        // Chips (BT and FX alike) in direct captures (LANE-SPEED 7.00, CAM_Radi -0.25): the whole texture spans
        // ChipDepth + ChipGrowth * depth along the lane, centred on the note's time, so a chip is about 0.014 of the
        // lane long at the judgement line and 0.027 at depth 0.45; the bar line of the same time runs through its middle.
        const float ChipDepth=.0136f,ChipGrowth=.029f;
        // A BT chip due together with an FX chip on its side (A and B under FX-L, C and D under FX-R) is drawn with
        // notes_BT_onFX, which is narrower, so the orange FX chip still shows around it, as in direct captures (サイハテ EXH
        // 97.3-98.0 s). Over an FX hold the plain chip stays.
        internal static bool OverFxChip(Note chip,IEnumerable<Note> notes){
            if(chip.Lane>3 || chip.End>chip.Time)return false;
            int under=chip.Lane<2?4:5;
            return notes.Any(n=>n.Lane==under && !n.Segment && !n.Tick && n.End<=n.Time && Math.Abs(n.Time-chip.Time)<.001);
        }
        void DrawNotes(Frame f,double now,Func<double,float> vOf,int pressed){
            var fxChips=f.Notes.Where(n=>(n.Lane==4 || n.Lane==5) && n.Time>=now).ToList();
            foreach(var fx in new[]{true,false}){
                foreach(var n in f.Notes.Where(n=>!n.Segment && !n.Tick && n.Lane<6 && (n.Lane>=4)==fx).OrderByDescending(n=>n.Time)){
                    float u=LaneU(n.Lane),half=fx?1f:.5f,v0=Math.Max(near,vOf(n.Time)),v1=Math.Min(1f,vOf(n.End));
                    if(v1<near || v0>1)continue;
                    if(n.End>n.Time){
                        if(n.End<=now)continue;
                        bool holding=n.Time<now && (pressed&(1<<n.Lane))!=0;
                        var body=Tex(Notes+(fx?(holding?"notes_FX_long_onlp":"notes_FX_long_lp"):(holding?"notes_BT_long_onlp":"notes_BT_long_lp")));
                        float bw=fx?.98f:.46f;GL.glColor4f(1,1,1,fx?.7f:.9f);FloorQuad(body,u-bw,u+bw,Math.Max(0,v0),v1);GL.glColor4f(1,1,1,1);
                    // v 0 is the judgement line. A chip is gone the moment it reaches the line, with nothing drawn past it,
                    // in demos and replays alike; a missed chip is marked by the replay's own miss markers.
                    }else if(n.Time>=now){
                        float cv=vOf(n.Time);
                        if(cv<near || cv>1)continue;
                        float reach=(ChipDepth+ChipGrowth*cv)/2;
                        string chip=fx?"notes_FX_chip":OverFxChip(n,fxChips)?"notes_BT_onFX":"notes_BT_chip";
                        FloorQuad(Tex(Notes+chip),u-half*.97f,u+half*.97f,Math.Max(0,cv-reach),cv+reach);
                    }
                }
            }
        }
        // Slam bands and tails (see GameLaser) pass under the judgement line, which cuts them off.
        const float SlamDepth=GameLaser.SlamDepth,SlamTail=GameLaser.SlamTail;
        // In direct captures lasers lie further along the lane than notes and bar lines of the same time: laser starts
        // against bar lines and laser ends against hold ends, 0.05-0.38 from the judgement line, fit
        // laser depth = LaserReach * note depth + LaserLead. Lasers, their marks and cursors use that depth. The part of a
        // laser on the judgement line is therefore the part due a moment before now (about 2 ms at the usual speeds).
        const float LaserReach=1.07f,LaserLead=.003f;
        // The L/R start mark lies on the floor at the start of every laser, the slam's start for a laser that starts with
        // a slam: the line across its top (row 9 of 112) is on the start, and the texture runs from MarkFar beyond it to
        // MarkNear towards the player. It is MarkWidth lasers wide and centred MarkSpread times the laser's distance from
        // the middle, so it leans out a little at the sides. The captures show that line much dimmer than the texture
        // has it, so the top MarkLineRows draw at MarkLineAlpha.
        const float MarkFar=.009f,MarkNear=.105f,MarkWidth=1.7f,MarkSpread=1.053f,MarkLineRows=20f/112,MarkLineAlpha=.5f;
        // atLine: the time whose part of a laser lies on the judgement line.
        void DrawLasers(Frame f,double now,double atLine,Func<double,float> vOf){
            Add();
            foreach(int lane in new[]{6,7}){
                var segments=f.Lasers.Where(s=>s.Lane==lane).OrderBy(s=>s.Time).ThenBy(s=>s.End).ToList();
                // A laser is a run of segments, each starting where the previous one ends.
                for(int first=0,last;first<segments.Count;first=last+1){
                    last=first;
                    while(last+1<segments.Count && segments[last+1].Time==segments[last].End &&
                        KnobU(segments[last].EndX,segments[last].Wide)==KnobU(segments[last+1].X,segments[last+1].Wide))last++;
                    DrawLaser(f,now,atLine,vOf,segments,first,last);
                }
            }
            Alpha();
        }
        // The laser being followed is lit as a whole, including the tail after a final slam. In direct captures a lit
        // laser keeps the colours of the _lp texture, about a tenth brighter, with a thin halo of its edge colour: across
        // the cyan one the centre reads about 0,125,165 and the edges 45,230,252, across the pink one 170,0,88 and
        // 254,106,200. The light yellow edge lines of the game's _on textures do not appear there. So a lit laser is the
        // _lp texture over a copy GlowWidth times as wide at GlowAlpha.
        const float GlowWidth=1.3f,GlowAlpha=.1f;
        float laserWidth=Margin;
        void DrawLaser(Frame f,double now,double atLine,Func<double,float> vOf,List<Note> segments,int first,int last){
            var end=segments[last];bool endsOnSlam=end.Time==end.End;
            bool lit=segments[first].Time<=now && (now<=end.End || endsOnSlam && vOf(end.Time)+SlamTail>0);
            var body=Tex(GameLaser.Texture(end.Lane,false));var band=Tex(GameLaser.Texture(end.Lane,true));
            StartMark(segments[first],vOf(segments[first].Time));
            if(lit){laserWidth=Margin*GlowWidth;GL.glColor4f(1,1,1,GlowAlpha);LaserPath(f,atLine,vOf,segments,first,last,body,band);laserWidth=Margin;}
            GL.glColor4f(1,1,1,1);LaserPath(f,atLine,vOf,segments,first,last,body,band);
        }
        void LaserPath(Frame f,double atLine,Func<double,float> vOf,List<Note> segments,int first,int last,GlTexture body,GlTexture band){
            float half=laserWidth/2,covered=float.MinValue;
            for(int i=first;i<=last;i++){
                var s=segments[i];float v=vOf(s.Time);
                if(v>1)break;
                if(s.End==s.Time){
                    if(v+SlamTail<=0)continue;
                    float x1=KnobU(s.EndX,s.Wide);
                    covered=v+SlamDepth;
                    float exit=SlamExit(f,segments,i,last,vOf,ref covered);
                    SlamBand(band,body,KnobU(s.X,s.Wide),x1,exit,v,covered);
                    if(i==last)Ribbon(body,x1,covered,x1,v+SlamTail,Math.Max(0,covered));
                    continue;
                }
                if(s.End<atLine)continue;
                double start=Math.Max(atLine,s.Time);
                float x=KnobU(PreviewHighway.PositionAt(f.Tempo,s,start,s.X),s.Wide),depth=vOf(start),from=Math.Max(0,covered);
                // Split at timing changes so the ribbon and the cursor use the same position
                // at the line even across a BPM change or a visual scroll stop.
                IEnumerable<double> ends=new[]{s.End};
                if(s.X!=s.EndX && f.Tempo!=null && (f.Scroll!=null || f.FixedLane>0)){
                    var changes=f.Tempo.ChangesBetween(start,s.End);
                    if(f.Scroll!=null)changes=changes.Union(f.Scroll.ChangesBetween(start,s.End)).OrderBy(t=>t);
                    ends=changes.Concat(ends);
                }
                foreach(double t in ends){
                    float nextDepth=vOf(t),nextX=KnobU(PreviewHighway.PositionAt(f.Tempo,s,t,s.EndX),s.Wide);
                    if(nextDepth>depth)Ribbon(body,x,depth,nextX,nextDepth,from);
                    else if(nextX!=x){
                        // During a scroll stop the entire moving portion projects onto one row.
                        float l=Math.Min(x,nextX)-half,r=Math.Max(x,nextX)+half,d=depth+.012f;
                        FloorPolygon(band,from,1,Across(l,depth,depth,d),Across(r,depth,depth,d),Across(r,d,depth,d),Across(l,d,depth,d));
                    }
                    if(nextDepth>=1)break;
                    x=nextX;depth=nextDepth;
                }
            }
        }
        // The far lip cuts the outgoing path later than the slam timestamp. Sample the
        // same beat and scroll maps as the ribbon, including any knots inside the band.
        static float SlamExit(Frame f,List<Note> segments,int index,int last,Func<double,float> vOf,ref float farDepth){
            var slam=segments[index];
            float x=KnobU(slam.EndX,slam.Wide);
            for(int i=index+1;i<=last;i++){
                var next=segments[i];
                if(next.Time==next.End){
                    float depth=vOf(next.Time);
                    if(depth>vOf(slam.Time))farDepth=Math.Min(farDepth,depth);
                    break;
                }
                x=KnobU(next.EndX,next.Wide);
                if(vOf(next.End)<=farDepth)continue;
                if(next.X!=next.EndX){
                    double units=f.Units(slam.Time,Frame.GameLaneUnits)+SlamDepth/LaserReach*Frame.GameLaneUnits;
                    double t=f.TimeAt(units,Frame.GameLaneUnits);
                    x=KnobU(PreviewHighway.PositionAt(f.Tempo,next,t,next.EndX),next.Wide);
                }
                break;
            }
            return x;
        }
        void StartMark(Note start,float v){
            float near=v-MarkNear,far=v+MarkFar;
            if(far<=0 || near>=1)return;
            var mark=Tex(Notes+(start.Lane==6?"notes_AD_00_stL":"notes_AD_01_stR"));
            if(mark==null)return;
            float c=KnobU(start.X,start.Wide)*MarkSpread,half=Margin*MarkWidth/2,split=far-(far-near)*MarkLineRows;
            GL.glColor4f(1,1,1,MarkLineAlpha);
            FloorPolygon(mark,0,1,new Corner(c-half,split,0,MarkLineRows),new Corner(c+half,split,1,MarkLineRows),new Corner(c+half,far,1,0),new Corner(c-half,far,0,0));
            GL.glColor4f(1,1,1,1);
            FloorPolygon(mark,0,1,new Corner(c-half,near,0,1),new Corner(c+half,near,1,1),new Corner(c+half,split,1,MarkLineRows),new Corner(c-half,split,0,MarkLineRows));
        }
        // A laser running along the lane from x0 at depth v0 to x1 at v1; nothing nearer than depth from is drawn.
        void Ribbon(GlTexture body,float x0,float v0,float x1,float v1,float from){
            float half=laserWidth/2;
            FloorPolygon(body,from,1,Along(x0-half,v0,x0),Along(x0+half,v0,x0),Along(x1+half,v1,x1),Along(x1-half,v1,x1));
        }
        // Texture coordinates for the laser's cross profile: across a laser centred at centre, or across the depth of a
        // band from b0 to b1.
        Corner Along(float u,float v,float centre){return new Corner(u,v,(u-centre)/laserWidth+.5f,.5f);}
        static Corner Across(float u,float v,float b0,float b1){return new Corner(u,v,.5f,(v-b0)/(b1-b0));}
        // Two body triangles share their diagonals with the horizontal texture. At the far lip
        // the outgoing triangle has exactly the cross section of the continuing ribbon.
        void SlamBand(GlTexture band,GlTexture body,float start,float target,float exit,float nearDepth,float farDepth){
            float offset=target>=start?laserWidth/2:-laserWidth/2;
            // A tight reversal may already have crossed the start by the far lip. Keep the
            // two mitres touching there so the additive faces never fold over one another.
            float farStart=offset>0?Math.Min(start,exit):Math.Max(start,exit);
            FloorPolygon(body,0,1,Along(start-offset,nearDepth,start),Along(start+offset,nearDepth,start),Along(farStart-offset,farDepth,farStart));
            FloorPolygon(band,0,1,Across(start+offset,nearDepth,nearDepth,farDepth),Across(target+offset,nearDepth,nearDepth,farDepth),
                Across(exit-offset,farDepth,nearDepth,farDepth),Across(farStart-offset,farDepth,nearDepth,farDepth));
            FloorPolygon(body,0,1,Along(target+offset,nearDepth,target),Along(exit+offset,farDepth,exit),Along(exit-offset,farDepth,exit));
        }
        // Chart-relative judgements stay on the main track in every side-track layout.
        static bool ShowReplayLabel(Note n,string grade){return grade!="" && (grade!="MISS" || n.Chip);}
        void DrawReview(Frame f,Func<double,float> vOf){
            var used=new List<RectangleF>();
            Func<float,float> scaleAt=v=>Math.Max(.8f,(float)Math.Pow(1/(1+depth*Math.Max(0,v)),.45));
            foreach(var n in f.Notes.Where(n=>n.Lane<6 && !n.Segment)){
                bool error=f.MissedHeads.Contains(n);string grade=error?"MISS":n.Hit.HasValue?n.Feedback(f.Strict):"";
                if(!ShowReplayLabel(n,grade))continue;
                float u=LaneU(n.Lane),half=n.Lane<4?.5f:1f,v=vOf(n.Time);
                if(v<Math.Max(near,-.04f) || v>.95f)continue;
                var p=Floor(u+half,v);float sc=scaleAt(v);
                string timing=grade=="NEAR"?n.NearTimingText():"";
                if(grade=="NEAR" && timing.Length==0)continue;
                float timingPx=(float)Math.Round(21*sc);
                var errorTexture=grade=="MISS"?ErrorTexture():null;
                var errorSize=ErrorSize(errorTexture,NoteTimingHeight*sc);
                float labelWidth=grade=="MISS"?errorSize.Width+12*sc:grade=="NEAR"?Label(timing,UiSkin.Latin,timingPx,Palette.Blue).W:150*sc;
                p.X=Math.Min(p.X,W-labelWidth);
                var box=new RectangleF(p.X,p.Y-22*sc,labelWidth,40*sc);
                if(used.Any(box.IntersectsWith))continue;used.Add(box);
                if(grade=="CRITICAL"){Text(grade,UiSkin.Latin,(float)Math.Round(23*sc),Color.PaleGoldenrod,p.X+5*sc,p.Y-4*sc);continue;}
                if(grade=="MISS"){
                    Fill(p.X+4*sc,p.Y-4*sc-errorSize.Height/2-2*sc,errorSize.Width+4*sc,errorSize.Height+4*sc,0,0,0,.28f);
                    Rect(errorTexture,p.X+6*sc,p.Y-4*sc-errorSize.Height/2,errorSize.Width,errorSize.Height);
                    continue;
                }
                Fill(p.X,p.Y-19*sc,labelWidth,30*sc,0,0,0,.62f);
                Text(timing,UiSkin.Latin,timingPx,Palette.Blue,p.X+6,p.Y-4*sc);
            }
        }
        // The judgement line rolls with the lane; the controller below it is part of the cabinet and stays level.
        // The judgement line keeps one length on screen, end to end above the controller's knob towers, whatever the camera
        // does to the lane: in every level frame of the direct captures its white core runs from x 41 to 1037 at CritY,
        // while the lane width changes with CAM_Radi. It turns with the lane's roll about the screen centre, and so does
        // the controller under it (in tilted frames the buttons and towers lean by the line's angle).
        // The line's ends sit in the sockets of two mechanical holders at the screen edges (hantei_line_kikai). The texture
        // is drawn at its own pixel size, centred, with its socket row on the line: the holders' inner faces then land
        // within a few pixels of those in the captures (x 46–63 and 1018–1030 a few rows above and below the line).
        // The line itself is a glass tube between the holder's two rails (texture rows 112–117 and 131–136): a red-orange
        // glow fills it, the slogan strip (hantei_line01) runs inside at its own size, repeated and moving right about
        // 60 px a second, the walls shine white, and the ends brighten where they enter the sockets.
        const float LineLeft=41,LineRight=1037,HolderRow=126,TubeCentre=124-HolderRow,TubeWall=9.5f,SloganSpeed=60;
        P Screen(float x,float y){
            float dx=x-W/2,dy=y-CentreY;
            return new P{X=W/2+dx*leanCos-dy*leanSin,Y=CentreY+dx*leanSin+dy*leanCos,Wc=1};
        }
        void DrawLine(double now){
            var line=new Frame2(Screen(LineLeft,CritY),Screen(LineRight,CritY));
            float c=TubeCentre,length=line.Length;
            var holder=Tex(Line+"hantei_line_kikai");
            if(holder!=null){float hx=W/2-holder.W/2f-LineLeft;Alpha();line.Quad(holder,hx,hx+holder.W,-HolderRow,holder.H-HolderRow,1);}
            Add();
            var glow=Tex(Line+"hantei_line02");
            line.Quad(glow,0,length,c-20,c+20,.4f);line.Quad(glow,0,length,c-11.5f,c+11.5f,.95f);
            line.Quad(null,0,length,c-TubeWall+1,c+TubeWall-1,.22f,1,.6f,.3f);
            var slogan=Tex(Line+"hantei_line01",true);
            if(slogan!=null){
                float u0=(float)(-now*SloganSpeed/slogan.W%1);
                line.Quad(slogan,0,length,c-slogan.H/2f,c+slogan.H/2f,.95f,1,1,1,u0,u0+length/slogan.W);
            }
            line.Quad(null,0,length,c-TubeWall-1.5f,c-TubeWall+.5f,.55f);line.Quad(null,0,length,c+TubeWall-.5f,c+TubeWall+1.5f,.55f);
            for(int k=1;k<=4;k++){float reach=k*9;
                line.Quad(null,0,reach,c-TubeWall+1,c+TubeWall-1,.16f);line.Quad(null,length-reach,length,c-TubeWall+1,c+TubeWall-1,.16f);}
            Alpha();
        }
        // The controller is drawn at its own pixel size, centred, its top edge just under the line: the captures' BT faces
        // span x 216–860 and start at y 1552 where the texture's span 353–995 and start at 194, and the knob towers' tops
        // sit about 28 px under the line, leaving the line's ends and holders clear above the speakers.
        // Its lights follow the player as on the cabinet. A held button carries the ∇ controller's glow for its shape
        // (io_eff_but_v_01 for the outer BT, _02 for the inner BT, _03 for FX, mirrored on the right), added over the face;
        // in the captures a hit face turns from green to a pale cyan. While a laser runs, rings spread from the bottom of
        // that side's knob tower (io_eff_wa_l/R, 14 frames, one loop about every 0.2 s in the captures).
        // Positions are in the VIVID MODEL texture's pixels: BT and FX face centres, then the knob towers' glass.
        static readonly float[] ButtonX={408,584,764,940,439,910};
        const float PadDrop=3,ButtonY=225,FxY=317.5f,TowerLeft=254,TowerRight=1093,TowerY=100,RippleFrames=14,RippleRate=60;
        void DrawDeck(Frame f,double now){
            var pad=state.Deck==0?Tex(Controller):Tex("game_nemsys/nemsys_"+state.Deck.ToString("0000"))??Tex(Controller);
            if(pad==null)return;
            float x0=W/2-pad.W/2f,y0=CritY+PadDrop;
            Alpha();DeckQuad(pad,x0,y0,false,1);
            Add();
            int pressed=f.ButtonMaskAt(now);
            for(int lane=0;lane<6;lane++){
                if((pressed&1<<lane)==0)continue;
                var glow=Tex(Line+(lane>=4?"io_eff_but_v_03":lane==0||lane==3?"io_eff_but_v_01":"io_eff_but_v_02"));
                if(glow!=null)DeckQuad(glow,x0+ButtonX[lane]-glow.W/2f,y0+(lane<4?ButtonY:FxY)-glow.H/2f,lane==2||lane==3||lane==5,.9f);
            }
            Note left,right;Chart.ActiveLasers(f.Lasers,now,out left,out right);
            int frame=(int)(((long)Math.Floor(now*RippleRate)%(long)RippleFrames+(long)RippleFrames)%(long)RippleFrames);
            if(left!=null)Ripple("io_eff_wa_l_",frame,x0+TowerLeft,y0+TowerY);
            if(right!=null)Ripple("io_eff_wa_R_",frame,x0+TowerRight,y0+TowerY);
            Alpha();
        }
        void Ripple(string name,int frame,float cx,float cy){
            var ring=Tex(Line+name+frame.ToString("00"));
            if(ring!=null)DeckQuad(ring,cx-ring.W/2f,cy-ring.H/2f,false,1);
        }
        // A texture at its own size with its top left corner at (x, y) in the unrolled screen, turned with the lane.
        void DeckQuad(GlTexture t,float x,float y,bool mirror,float alpha){
            float s0=mirror?1:0,s1=1-s0;
            Bind(t);GL.glColor4f(1,1,1,alpha);GL.glBegin(GL.QUADS);
            V(Screen(x,y),s0,0);V(Screen(x+t.W,y),s1,0);V(Screen(x+t.W,y+t.H),s1,1);V(Screen(x,y+t.H),s0,1);GL.glEnd();
            GL.glColor4f(1,1,1,1);
        }
        // Screen axes anchored at a point: x runs along a projected direction, y is the perpendicular pointing down
        // when x points right. Parts drawn in this frame turn with the lane's roll.
        struct Frame2 {
            public float Ox,Oy,Ax,Ay,Nx,Ny,Length;
            public Frame2(P from,P to){
                Ox=from.X;Oy=from.Y;float dx=to.X-from.X,dy=to.Y-from.Y;Length=(float)Math.Sqrt(dx*dx+dy*dy);
                Ax=dx/Length;Ay=dy/Length;Nx=-Ay;Ny=Ax;
            }
            void Corner(float x,float y,float s,float t){GL.glTexCoord2f(s,t);GL.glVertex2f(Ox+Ax*x+Nx*y,Oy+Ay*x+Ny*y);}
            // Texture over x0..x1 along the axis and y0..y1 across it; x1<x0 mirrors the texture. u0..u1 repeat a texture
            // loaded for repeating.
            public void Quad(GlTexture t,float x0,float x1,float y0,float y1,float alpha,float r=1,float g=1,float b=1,float u0=0,float u1=1){
                Bind(t);GL.glColor4f(r,g,b,alpha);GL.glBegin(GL.QUADS);
                Corner(x0,y0,u0,0);Corner(x1,y0,u1,0);Corner(x1,y1,u1,1);Corner(x0,y1,u0,1);GL.glEnd();GL.glColor4f(1,1,1,1);
            }
            // Untextured white over x0..x1 along the axis whose alpha runs from a0 at y0 to a1 at y1 across it.
            public void Fade(float x0,float x1,float y0,float y1,float a0,float a1){
                Bind(null);GL.glBegin(GL.QUADS);
                GL.glColor4f(1,1,1,a0);Corner(x0,y0,0,0);Corner(x1,y0,0,0);
                GL.glColor4f(1,1,1,a1);Corner(x1,y1,0,0);Corner(x0,y1,0,0);GL.glEnd();GL.glColor4f(1,1,1,1);
            }
        }
        // The laser cursor as the game assembles it: a silver triangle (the left half mirrored) lit from inside with the
        // laser colour, the SDVX badge and its stand (also mirrored) across the judgement line, and a cone of light opening
        // towards the player. While a laser is in progress sparks play over it. Sizes were measured in direct captures;
        // they do not change when the camera zooms. The upright of the cursor leans halfway towards the vanishing point.
        // As soon as the next laser enters the far end of the lane its cursor waits at the start position.
        void DrawCursors(Frame f,double now,Func<double,float> vOf){
            Note left,right;Chart.ActiveLasers(f.Lasers,now,out left,out right);
            foreach(var side in new[]{0,1}){
                var n=side==0?left:right;float fade=1,x;
                if(n!=null)x=PreviewHighway.PositionAt(f.Tempo,n,now,n.EndX);
                else{
                    int lane=6+side;
                    n=f.Lasers.Where(s=>s.Lane==lane && s.Time>now && vOf(s.Time)<=1).OrderBy(s=>s.Time).FirstOrDefault();
                    if(n==null)continue;
                    x=n.X;fade=Math.Min(1,(1-vOf(n.Time))/.1f);
                }
                float u=KnobU(Math.Max(0,Math.Min(1,x)),n.Wide);
                var at=Floor(u,0);var along=new Frame2(at,Floor(u+.25f,0));
                var far=Floor(u,.02f);float fx=far.X-at.X,fy=far.Y-at.Y,fl=(float)Math.Sqrt(fx*fx+fy*fy);
                // y in this frame grows downwards, so "up" is -N; blend it with the direction to the vanishing point
                float ux=-along.Nx+fx/fl,uy=-along.Ny+fy/fl,ul=(float)Math.Sqrt(ux*ux+uy*uy);
                var c=along;c.Nx=-ux/ul;c.Ny=-uy/ul;
                string colour=side==0?"b":"r";
                Add();
                c.Quad(Tex(Effect+"ef_cursor_s"+colour),-178,178,-20,136,.85f*fade);
                c.Quad(Tex(Effect+"cursor_color_"+(side==0?"blue":"red")),-68,68,-56,10,fade);
                if(n.Time<=now && n.End>now)c.Quad(Tex(Effect+"ef_cursor_"+colour+"_"+((int)(now*60)%30).ToString("00")),-64,64,-48,67,.9f);
                Alpha();
                // the halves overlap on their 8-texel upright so the ridge stays a single edge
                var frame=Tex(Effect+"cursor_yaji");c.Quad(frame,-36.5f,2.5f,-44,4,fade);c.Quad(frame,36.5f,-2.5f,-44,4,fade);
                c.Quad(Tex(Effect+"cursor_sdvx"),-34,34,-4,20,fade);
                var stand=Tex(Effect+"cursor_dai");c.Quad(stand,-40,0,19,31,fade);c.Quad(stand,40,0,19,31,fade);
            }
        }
        // The grade a hit shows on the lane. A demo plays every note perfectly, which the game shows as S-CRITICAL while
        // S-CRITICAL is displayed; a replay shows each note's own grade. Empty for a note that has not been judged.
        static string HitGrade(Frame f,Note n){
            if(f.MissedHeads.Contains(n))return "MISS";
            if(!f.Review)return f.Strict?"S-CRITICAL":"CRITICAL";
            if(!n.Hit.HasValue)return "";
            string grade=n.DisplayGrade(f.Strict);
            return grade.StartsWith("ERROR",StringComparison.Ordinal)?"MISS":grade;
        }
        // Each hit lights its lane from the judgement line up with the beam of its grade (game_lane): beam_scri is the
        // rainbow of S-CRITICAL, beam_gre the yellow of CRITICAL, beam_goo the magenta of NEAR and beam_mis the blue of a
        // pressed ERROR. In direct captures the lanes of an S-CRITICAL hit take a faint cyan-blue tint that is gone about
        // a quarter second later, so a beam fades out over BeamFade from the hit. A note never pressed lights nothing.
        const double BeamFade=.25;const float BeamAlpha=.45f;
        bool LatestBeam(Frame f,int lane,double now,out string beam,out double at){
            string grade="";at=now-BeamFade;
            foreach(var n in f.Notes){
                if(n.Lane!=lane || n.Segment || !(n.Chip || n.Tick) || f.MissedHeads.Contains(n))continue;
                double hit=n.Hit??n.Time;if(hit>now || hit<=at)continue;
                string g=HitGrade(f,n);if(g!=""){grade=g;at=hit;}
            }
            beam=Lane+(grade=="S-CRITICAL"?"beam_scri":grade=="CRITICAL"?"beam_gre":grade=="NEAR"?"beam_goo":"beam_mis");
            return grade!="";
        }
        // Hit effects as in direct captures: every judged chip and hold tick bursts at the judgement line with its grade
        // baked into the sprite. S-CRITICAL is ef_critical_S, a rainbow word over a pink hexagon (362x302), CRITICAL the
        // yellow-green ef_critical (362x272); both bursts sit 11 px below their texture's centre, so they share one
        // centre at one scale. A held hold also sparkles at the line with ef_long, a 30-frame loop.
        const float HitScale=250f/362;
        void DrawJudgements(Frame f,double now,int pressed){
            // One effect per lane, the latest; neighbouring lanes burst side by side as in the captures.
            Add();var used=new HashSet<int>();
            foreach(var n in f.Notes.Where(n=>n.Lane<6 && !n.Segment && !n.Tick && n.End>n.Time && n.Time<now && now<n.End && (pressed&1<<n.Lane)!=0)){
                var p=Floor(LaneU(n.Lane),0);float width=(n.Lane<4?362:580)*HitScale;
                Sprite(Tex(Effect+"ef_long_"+((int)(now*60)%30).ToString("00")),p.X,p.Y,width,width*152/362);
            }
            foreach(var n in f.Notes.Where(n=>n.Lane<6 && (n.Chip || n.Tick) && n.Time<=now && n.Time>now-.6).OrderByDescending(n=>n.Hit??n.Time)){
                double at=n.Hit??n.Time;if(at>now || at<now-.55)continue;
                string grade=HitGrade(f,n);
                if(grade=="" || grade=="MISS" && !n.Chip)continue; // a broken hold is marked by the replay's own markers
                if(!used.Add(n.Lane))continue;
                var p=Floor(LaneU(n.Lane),0);
                int frame=Math.Min(34,(int)((now-at)*60));
                if(grade=="MISS"){
                    var texture=ErrorTexture();var size=ErrorSize(texture,HitTimingHeight);
                    Alpha();Sprite(texture,p.X,p.Y-128,size.Width,size.Height,1-frame/40f);Add();continue;
                }
                if(grade=="NEAR"){
                    // The top fifth of each NEAR sprite contains the baked-in word, above the hit particles.
                    Rect(Tex(Effect+"ef_near_"+frame.ToString("00")),p.X-125,p.Y-114,250,188,1,1,.2f);
                }else if(grade=="S-CRITICAL")Sprite(Tex(Effect+"ef_critical_S_"+frame.ToString("00")),p.X,p.Y-20,362*HitScale,302*HitScale);
                else Sprite(Tex(Effect+"ef_critical_"+frame.ToString("00")),p.X,p.Y-20,362*HitScale,272*HitScale);
            }
            Alpha();
        }
        // The option illustration aligns its four positions to the judgement line and CHAIN caption.
        // These are fixed HUD coordinates in the same 1080x1920 space, independent of lane tilt.
        static readonly float[] timingRows={1280,1054,828,600};
        void DrawTiming(Frame f,double now){
            bool word,ms;var hit=f.TimingAt(now,out word,out ms);
            if(hit==null)return;
            float y=timingRows[(int)f.TimingPlace];
            if(hit.DisplayGrade(true)=="NEAR"){
                string timing=hit.NearTimingText(word,ms);
                if(hasTimingFont && timing.Length>0)Text(timing,UiSkin.Latin,25,Palette.Blue,W/2,y,1);
                return;
            }
            double offset=hit.Offset.Value;
            bool early=offset<0 || offset==0 && hit.Grade.Contains("EARLY");
            var stamp=word?Tex(Hud+(early?"font_early":"font_late")):null;
            ms=ms && hasTimingFont;
            if(stamp!=null)Sprite(stamp,W/2,y-(ms?13:0),stamp.W,stamp.H);
            if(ms){
                var ink=offset==0?Color.White:early?Color.FromArgb(255,96,150):Color.FromArgb(80,205,255);
                Text(offset.ToString("+0.0;-0.0;0.0",System.Globalization.CultureInfo.InvariantCulture)+"ms","Continuum Medium",23,ink,W/2,y+(stamp!=null?13:0),1);
            }
        }
        void DrawHud(Frame f,HudInfo info,double now,ChainTally? tally){
            Color white=Color.White,soft=Color.FromArgb(210,220,230);
            if(tally.HasValue && f.ShowChain){
                Sprite(Tex(Hud+"font_chain"),W/2,1098,102,22);
                Counter(tally.Value.Chain,64,Color.FromArgb(240,190,60),W/2,1150,true,true,Color.FromArgb(255,250,200));
            }
            float shift=state.HudOffset(now);
            if(shift<=-560)return;
            var scoreTally=f.ScoreTallyAt(now);
            GL.glPushMatrix();GL.glTranslatef(0,shift,0);
            try{DrawHudPanels(f,info,now,scoreTally,scoreTally.HasValue,white,soft);}
            finally{GL.glPopMatrix();}
        }
        void DrawHudPanels(Frame f,HudInfo info,double now,ChainTally? tally,bool showChain,Color white,Color soft){
            Rect(Tex(Hud+"gamehud_top"),-1,-60,1082,322);
            Rect(Tex(Hud+"gamehud_top_logo"),-1,8,1082,202);
            Rect(Tex(Hud+"waku_trackname"),178,254,746,46);
            // the bar's inner area is frame rows 10-42; text is centred there and shrinks to stay inside
            const float barLeft=222,barRight=868,barMid=280;
            float size=20;
            Func<float,float> width=px=>Label(info.Title,"DFPMaruGothic-SB",px,white).W+Label(info.Artist,"DFPMaruGothic-Md",px*.9f,soft).W+6;
            while(size>13 && width(size)>barRight-barLeft)size-=1;
            float used=Text(info.Title,"DFPMaruGothic-SB",size,white,barLeft,barMid);
            if(info.Artist.Length>0){
                Fill(barLeft+used+12,barMid-size*.55f,3,size*1.1f,.85f,.95f,.4f,1);
                Text(info.Artist,"DFPMaruGothic-Md",size*.9f,soft,barLeft+used+26,barMid);
            }
            var jacket=File(info.Jacket);
            Fill(46,252,132,132,.08f,.1f,.14f,1);
            if(jacket!=null)Rect(jacket,50,256,124,124);
            Rect(Tex(Hud+"hud_speed_base"),-8,410,302,142);
            double bpm=f.Tempo==null?0:f.Tempo.BpmAt(now);
            Text(bpm.ToString("0"),"Atilla Wide",24,white,262,482,2,false,Color.FromArgb(200,255,170));
            Text((f.HiSpeed*bpm/100).ToString("0.00"),"Atilla Wide",24,white,206,530,2,false,Color.FromArgb(200,255,170));
            var plate=Tex(Level+"level_small_"+info.Kind.ToLowerInvariant());
            if(plate!=null){
                Rect(plate,20,388,178,46);
                // EXH-style captions sit on rows 21-29 of the 52 px plate; the level shares that centre line
                Text(info.Level,"Atilla Wide",17,white,164,388+25f*178/202,2);
            }
            bool recorded=f.Review && tally.HasValue;
            bool exMain=recorded && f.ExScoreMain;
            var scorePlate=recorded?Tex(Hud+(exMain?"hud_score_ex_base_bpl":"hud_score_ex_base")):null;
            bool nativeEx=scorePlate!=null && hasScoreFont;
            Rect(nativeEx?scorePlate:Tex(Hud+"hud_score_base"),690,388,392,142,1,showChain?1:.79f);
            if(showChain)Counter(tally.Value.MaxChain,18,white,890,515);
            if(!recorded){
                Text("—",UiSkin.Latin,44,soft,1016,448,2);
                return;
            }
            var stats=tally.Value;
            if(nativeEx && exMain){
                Counter(stats.ExScore,40,white,950,448,false,false,null,"D5");
                var max=Tex(Hud+"waku_maxminus_hud");
                if(max!=null){
                    Rect(max,959,421,116,48);
                    Counter(stats.ExDifference,17,white,1067,455,false,false,null,"D");
                }
            }else{
                Counter(stats.Score,44,white,1068,448,false,false,null,"D8");
                if(nativeEx)Counter(stats.ExScore,18,white,1018,482,false,false,null,"D5");
            }
        }
        public void Dispose(){
            ReleaseStage();
            foreach(var t in textures.Values.Concat(labels.Values))if(t!=null){int id=t.Id;GL.glDeleteTextures(1,ref id);}
            textures.Clear();labels.Clear();
        }
    }
}
