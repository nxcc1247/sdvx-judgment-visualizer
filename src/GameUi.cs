using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace VoltexScope {
    // Game-styled painting shared by the song select page and dialogs.
    // Textures come from the local game install; without it the same shapes are drawn in flat colours.
    internal static class UiSkin {
        internal static GameSkin Skin;
        internal static readonly Color Lime=Color.FromArgb(196,244,90),Cyan=Color.FromArgb(80,215,255),Muted=Color.FromArgb(150,168,176),
            Ink=Color.FromArgb(70,45,0),Field=Color.FromArgb(10,26,34),Row=Color.FromArgb(14,20,26),RowEdge=Color.FromArgb(60,90,100),
            Caution=Color.FromArgb(255,150,60),Danger=Color.FromArgb(255,96,84);
        internal const string Cjk="Microsoft YaHei UI",Title="DFPMaruGothic-SB",Subtitle="DFPMaruGothic-Md",Digits="Atilla Wide",Latin="Continuum Medium";
        internal static Bitmap Image(string id){return Skin==null?null:Skin.Image(id);}
        internal static FontFamily Family(string name){
            return Skin!=null?Skin.Family(name):new FontFamily(Cjk);
        }
        // brighten lifts the image's own colours (hover), so the highlight always has exactly the image's outline.
        internal static bool Draw(Graphics g,string id,RectangleF r,float alpha=1,float brighten=0){
            var img=Image(id);
            if(img==null)return false;
            if(alpha>=1 && brighten<=0){g.DrawImage(img,r);return true;}
            using(var ia=new ImageAttributes()){
                float gain=1+brighten,lift=brighten*.12f;
                ia.SetColorMatrix(new ColorMatrix{Matrix00=gain,Matrix11=gain,Matrix22=gain,Matrix33=alpha,Matrix40=lift,Matrix41=lift,Matrix42=lift});
                g.DrawImage(img,new[]{r.Location,new PointF(r.Right,r.Top),new PointF(r.Left,r.Bottom)},new RectangleF(0,0,img.Width,img.Height),GraphicsUnit.Pixel,ia);
            }
            return true;
        }
        // Fills the glyph outlines so that their vertical centre sits on cy; text wider than maxWidth shrinks down to 60 %.
        // align: 0 left, 1 centre, 2 right. Returns the drawn width.
        internal static float Text(Graphics g,string s,string family,float px,Color c,float x,float cy,int align=0,
            bool glow=false,FontStyle style=FontStyle.Regular,float maxWidth=0){
            if(string.IsNullOrEmpty(s) || px<=0)return 0;
            var fam=Family(family);
            if(!fam.IsStyleAvailable(style))style=new[]{FontStyle.Regular,FontStyle.Bold,FontStyle.Italic}.FirstOrDefault(fam.IsStyleAvailable);
            using(var path=TextPath(s,fam,family==Latin,style,px)){
                var b=path.GetBounds();
                if(maxWidth>0 && b.Width>maxWidth){
                    float k=Math.Max(.6f,maxWidth/b.Width);
                    using(var m=new Matrix()){m.Scale(k,k);path.Transform(m);}
                    b=path.GetBounds();
                }
                float dx=align==0?x-b.Left:align==1?x-b.Left-b.Width/2:x-b.Right,dy=cy-(b.Top+b.Bottom)/2;
                using(var m=new Matrix()){m.Translate(dx,dy);path.Transform(m);}
                var state=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
                if(glow)for(int i=8;i>=2;i-=2)using(var p=new Pen(Color.FromArgb(34,c),i){LineJoin=LineJoin.Round})g.DrawPath(p,path);
                if(maxWidth>0){var clip=g.Clip;g.SetClip(new RectangleF(align==0?x:align==1?x-maxWidth/2:x-maxWidth,cy-px,maxWidth,px*2),CombineMode.Intersect);
                    using(var br=new SolidBrush(c))g.FillPath(br,path);g.Clip=clip;}
                else using(var br=new SolidBrush(c))g.FillPath(br,path);
                g.SmoothingMode=state;
                return Math.Min(b.Width,maxWidth>0?maxWidth:b.Width);
            }
        }
        // Continuum gives "1" a full-width advance, so "1204" reads as "I 204". Digits are laid out in cells with each
        // glyph centred, as on the game's own counters; "1" gets a narrower cell so runs of ones stay legible.
        static GraphicsPath TextPath(string s,FontFamily fam,bool cellDigits,FontStyle style,float px){
            var path=new GraphicsPath();
            if(!cellDigits || !s.Any(char.IsDigit)){path.AddString(s,fam,(int)style,px,PointF.Empty,StringFormat.GenericTypographic);return path;}
            float cell;
            using(var zero=new GraphicsPath()){zero.AddString("0",fam,(int)style,px,PointF.Empty,StringFormat.GenericTypographic);cell=zero.GetBounds().Width;}
            float x=0,track=px*.08f;
            foreach(char ch in s){
                using(var glyph=new GraphicsPath()){
                    glyph.AddString(ch.ToString(),fam,(int)style,px,PointF.Empty,StringFormat.GenericTypographic);
                    var b=glyph.GetBounds();
                    if(char.IsWhiteSpace(ch) || b.Width<=0){x+=px*.28f;continue;}
                    float w=ch=='1'?cell*.62f:char.IsDigit(ch)?cell:b.Width;
                    using(var m=new Matrix()){m.Translate(x+(w-b.Width)/2-b.Left,0);glyph.Transform(m);}
                    path.AddPath(glyph,false);x+=w+track;
                }
            }
            return path;
        }
        internal static PointF[] SlantPoints(RectangleF r,float cut){
            return new[]{new PointF(r.Left+cut,r.Top),new PointF(r.Right,r.Top),new PointF(r.Right-cut,r.Bottom),new PointF(r.Left,r.Bottom)};
        }
        internal static void Slant(Graphics g,RectangleF r,float cut,Color fill,Color edge,float width,bool glow=false){
            var pts=SlantPoints(r,cut);var state=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var b=new SolidBrush(fill))g.FillPolygon(b,pts);
            if(glow)for(int k=6;k>=2;k-=2)using(var p=new Pen(Color.FromArgb(40,edge),k*width))g.DrawPolygon(p,pts);
            using(var p=new Pen(edge,width))g.DrawPolygon(p,pts);
            g.SmoothingMode=state;
        }
        // Level digits from the game's number textures: 42 px digits and a 14 px decimal point on one baseline.
        internal static void Level(Graphics g,string level,float cx,float cy,float height,float alpha){
            if(string.IsNullOrEmpty(level))return;
            Func<char,string> id=ch=>"ver07/psd_level:"+(ch=='.'?"num_ten":"h_diff_num_"+ch);
            if(level.Any(ch=>!char.IsDigit(ch) && ch!='.') || level.Any(ch=>Image(id(ch))==null)){
                Text(g,level,Digits,height*.8f,Color.FromArgb((int)(255*alpha),Color.White),cx,cy,1);return;
            }
            float k=height/42f,gap=height*.18f;
            float total=level.Sum(ch=>Image(id(ch)).Width*k)-(level.Length-1)*gap,x=cx-total/2,top=cy-height/2;
            foreach(char ch in level){
                var img=Image(id(ch));float w=img.Width*k,h=img.Height*k;
                Draw(g,id(ch),new RectangleF(x,top+height-h-(ch=='.'?height*.05f:0),w,h),alpha);x+=w-gap;
            }
        }
        // Small difficulty plate with the level, as on the song list. The plate's caption sits on rows 21-29 of its 52 px
        // texture; the level shares that centre line.
        internal static void KindPlate(Graphics g,string kind,decimal level,RectangleF plate){
            if(string.IsNullOrEmpty(kind))return;
            if(!Draw(g,"ver07/psd_level:level_small_"+kind.ToLowerInvariant(),plate))
                Text(g,kind,Latin,plate.Height*.42f,Color.White,plate.X+plate.Height*.26f,plate.Y+plate.Height/2);
            if(level>0)Text(g,level.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture),Digits,plate.Height*.342f,Color.White,
                plate.X+(164f-14)/178*plate.Width,plate.Y+25f/52*plate.Height,2);
        }
        internal static void Jacket(Graphics g,Image image,RectangleF r){
            if(image!=null){g.DrawImage(image,r);return;}
            using(var b=new LinearGradientBrush(r,Color.FromArgb(40,52,66),Color.FromArgb(22,28,38),45f))g.FillRectangle(b,r);
        }
        // Draws part of a texture (source rectangle in texture pixels) with an overall opacity.
        internal static bool DrawPart(Graphics g,string id,RectangleF r,RectangleF source,float alpha){
            var img=Image(id);
            if(img==null)return false;
            using(var ia=new ImageAttributes()){
                ia.SetColorMatrix(new ColorMatrix{Matrix33=alpha});
                g.DrawImage(img,new[]{r.Location,new PointF(r.Right,r.Top),new PointF(r.Left,r.Bottom)},source,GraphicsUnit.Pixel,ia);
            }
            return true;
        }
    }

    // A page's background and fixed artwork rendered once into a bitmap. Transparent child controls repaint by copying
    // their part of it instead of running the page's whole painting again; the page marks it dirty when its content changes.
    internal sealed class PageLayer : IDisposable {
        Bitmap image;bool dirty=true;
        internal void Dirty(){dirty=true;}
        // Copies the clip area of the layer onto e, rendering the layer first when the size or content changed.
        internal void Paint(PaintEventArgs e,Size size,Action<Graphics> render){
            if(size.Width<1 || size.Height<1)return;
            if(image==null || image.Size!=size){
                if(image!=null)image.Dispose();
                image=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);dirty=true;
            }
            if(dirty){using(var g=Graphics.FromImage(image))render(g);dirty=false;}
            var r=Rectangle.Intersect(e.ClipRectangle,new Rectangle(Point.Empty,size));
            if(r.IsEmpty)return;
            var gr=e.Graphics;var mode=gr.CompositingMode;var interpolation=gr.InterpolationMode;var offset=gr.PixelOffsetMode;
            gr.CompositingMode=CompositingMode.SourceCopy;gr.InterpolationMode=InterpolationMode.NearestNeighbor;gr.PixelOffsetMode=PixelOffsetMode.Half;
            gr.DrawImage(image,r,r.X,r.Y,r.Width,r.Height,GraphicsUnit.Pixel);
            gr.CompositingMode=mode;gr.InterpolationMode=interpolation;gr.PixelOffsetMode=offset;
        }
        public void Dispose(){if(image!=null){image.Dispose();image=null;}}
    }

    // The ∇ menu backdrop from ver07/cmn_bg: a teal-to-magenta gradient, a hexagon band across the top, a perspective
    // grid floor and a faint hologram ring, with a vertical shade that keeps text readable. Without the game's textures
    // the same gradient is drawn in flat colours.
    internal static class Backdrop {
        const string Pack="ver07/cmn_bg:";
        internal static readonly Color Top=Color.FromArgb(0,33,49),Bottom=Color.FromArgb(104,86,137);
        // Atlas textures carry a few pixels of padding whose colours bleed from their neighbours; stretched across a
        // page those would show as hard lines, so every source rectangle stays inside it.
        static RectangleF Inner(Image image,int inset){return new RectangleF(inset,inset,image.Width-2*inset,image.Height-2*inset);}
        // area: the page; k: pixels per design unit; header: bottom of the header band in pixels; ring: centre of the hologram ring.
        internal static void Paint(Graphics g,Rectangle area,float k,float header,PointF ring){
            var state=g.Save();
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.PixelOffsetMode=PixelOffsetMode.HighQuality;g.SmoothingMode=SmoothingMode.AntiAlias;
            var gradient=UiSkin.Image(Pack+"bg_blue");
            if(gradient==null || !UiSkin.DrawPart(g,Pack+"bg_blue",area,Inner(gradient,6),1))
                using(var b=new LinearGradientBrush(area,Top,Bottom,90f))g.FillRectangle(b,area);
            var hex=UiSkin.Image(Pack+"bg_hexa_top_blue_b");
            if(hex!=null){
                // mirrored tiling, so neighbouring tiles meet without a seam
                var source=Rectangle.Round(Inner(hex,3));float s=.9f*k;
                using(var ia=new ImageAttributes()){
                    ia.SetColorMatrix(new ColorMatrix{Matrix33=.7f});
                    using(var brush=new TextureBrush(hex,source,ia){WrapMode=WrapMode.TileFlipX}){
                        brush.TranslateTransform(area.Left,area.Top);brush.ScaleTransform(s,s);
                        g.FillRectangle(brush,area.Left,area.Top,area.Width,source.Height*s);
                    }
                }
            }
            var grid=UiSkin.Image(Pack+"grid_ps");
            if(grid!=null){
                float gh=area.Height*.42f;
                UiSkin.DrawPart(g,Pack+"grid_ps",new RectangleF(area.Left-area.Width*.1f,area.Bottom-gh,area.Width*1.2f,gh),Inner(grid,3),.55f);
            }
            var circle=UiSkin.Image(Pack+"hologram_circle");
            if(circle!=null){float d=760*k;UiSkin.DrawPart(g,Pack+"hologram_circle",new RectangleF(ring.X-d/2,ring.Y-d/2,d,d),Inner(circle,3),.22f);}
            // shade: light at the top, deeper toward the bright magenta bottom
            using(var b=new LinearGradientBrush(area,Color.FromArgb(40,0,4,8),Color.FromArgb(120,0,4,10),90f))g.FillRectangle(b,area);
            // header band: darker glass, a green wash from the top and the lime rule
            float hb=area.Top+header;
            using(var b=new SolidBrush(Color.FromArgb(150,4,10,14)))g.FillRectangle(b,area.Left,area.Top,area.Width,hb-area.Top);
            UiSkin.Draw(g,"ver07/game_hud:hud_top_base_hex",new RectangleF(area.Left,area.Top,area.Width,(hb-area.Top)*2.2f),.12f);
            using(var b=new LinearGradientBrush(new RectangleF(area.Left,area.Top,area.Width,hb-area.Top+1),Color.FromArgb(70,120,170,40),Color.FromArgb(0,0,0,0),90f))
                g.FillRectangle(b,area.Left,area.Top,area.Width,hb-area.Top);
            float rule=Math.Max(2,3*k);
            using(var b=new SolidBrush(UiSkin.Lime))g.FillRectangle(b,area.Left,hb-rule,area.Width,rule);
            g.Restore(state);
        }
    }

    internal static class Chrome {
        internal const int HitTransparent=-1,HitCaption=2,HitTop=12,HitTopLeft=13,HitTopRight=14;
        internal const int WM_NCCALCSIZE=0x83,WM_NCHITTEST=0x84;
        [System.Runtime.InteropServices.DllImport("uxtheme.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd,string app,string id);
        // Dark scroll bars and drop-down chrome from the system's own dark themes (Windows 10 1809 and later).
        internal static void Dark(Control c,string theme){
            if(c.IsHandleCreated)SetWindowTheme(c.Handle,theme,null);
            c.HandleCreated+=delegate{SetWindowTheme(c.Handle,theme,null);};
        }
        internal static Point Screen(Message m){long v=m.LParam.ToInt64();return new Point(unchecked((short)v),unchecked((short)(v>>16)));}
    }

    // Lets header areas of child controls pass mouse hit tests through to the form, which treats them as its caption.
    internal sealed class CaptionPassThrough : NativeWindow {
        readonly Control control;readonly Func<Point,bool> inside;
        internal CaptionPassThrough(Control control,Func<Point,bool> inside){
            this.control=control;this.inside=inside;
            if(control.IsHandleCreated)AssignHandle(control.Handle);
            control.HandleCreated+=delegate{AssignHandle(control.Handle);};
            control.HandleDestroyed+=delegate{ReleaseHandle();};
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==Chrome.WM_NCHITTEST && inside(control.PointToClient(Chrome.Screen(m)))){m.Result=(IntPtr)Chrome.HitTransparent;return;}
            base.WndProc(ref m);
        }
    }

    // Minimise, maximise and close drawn in the page style, for windows whose system caption is hidden.
    internal sealed class WindowButtons : Control {
        readonly Form form;int hover=-1;
        // The page shown under the buttons. They are a child of the form, so without it they would show the form's own fill.
        internal Func<Control> PageBelow;
        internal WindowButtons(Form form){
            this.form=form;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);
            BackColor=Color.Transparent;AccessibleName=Text="窗口按钮";
        }
        protected override void OnPaintBackground(PaintEventArgs e){
            var page=PageBelow==null?null:PageBelow();
            if(page==null || !page.Visible){base.OnPaintBackground(e);return;}
            int dx=Left-page.Left,dy=Top-page.Top;var clip=e.ClipRectangle;
            var state=e.Graphics.Save();e.Graphics.TranslateTransform(-dx,-dy);
            InvokePaintBackground(page,new PaintEventArgs(e.Graphics,new Rectangle(clip.X+dx,clip.Y+dy,clip.Width,clip.Height)));
            e.Graphics.Restore(state);
        }
        int Index(Point p){return p.X<0 || p.X>=Width || p.Y<0 || p.Y>=Height?-1:Math.Min(2,p.X*3/Math.Max(1,Width));}
        protected override void OnMouseMove(MouseEventArgs e){int i=Index(e.Location);if(i!=hover){hover=i;Invalidate();}base.OnMouseMove(e);}
        protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseClick(MouseEventArgs e){
            base.OnMouseClick(e);
            if(e.Button==MouseButtons.Left)ActivateAt(e.Location);
        }
        internal void ActivateAt(Point location){
            switch(Index(location)){
                case 0:form.WindowState=FormWindowState.Minimized;break;
                case 1:form.WindowState=form.WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;break;
                case 2:form.Close();break;
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            float w=Width/3f,s=Height*.28f;
            for(int i=0;i<3;i++){
                var r=new RectangleF(i*w,0,w,Height);float cx=r.Left+w/2,cy=Height/2f;
                if(i==hover)using(var b=new SolidBrush(i==2?Color.FromArgb(200,196,43,28):Color.FromArgb(50,255,255,255)))g.FillRectangle(b,r);
                using(var p=new Pen(i==hover?Color.White:Color.FromArgb(210,220,226),Math.Max(1,Height/22f))){
                    if(i==0)g.DrawLine(p,cx-s,cy,cx+s,cy);
                    else if(i==1){if(form.WindowState==FormWindowState.Maximized){g.DrawRectangle(p,cx-s*.7f,cy-s*.4f,s*1.3f,s*1.3f);g.DrawLines(p,new[]{new PointF(cx-s*.4f,cy-s*.7f),new PointF(cx+s*.9f,cy-s*.7f),new PointF(cx+s*.9f,cy+s*.6f)});}
                        else g.DrawRectangle(p,cx-s*.8f,cy-s*.8f,s*1.6f,s*1.6f);}
                    else{g.DrawLine(p,cx-s,cy-s,cx+s,cy+s);g.DrawLine(p,cx-s,cy+s,cx+s,cy-s);}
                }
            }
        }
    }

    internal enum GameButtonLook {Lamp,Primary,Secondary,Danger}

    // A real Button (keyboard, accessibility and tests keep working) painted with the game's button frames.
    internal sealed class GameButton : Button {
        internal GameButtonLook Look;
        internal bool On;
        bool hover;
        internal GameButton(string text,GameButtonLook look=GameButtonLook.Lamp){
            Text=text;Look=look;Cursor=Cursors.Hand;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);
            BackColor=Color.Transparent;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        }
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaintBackground(PaintEventArgs e){} // OnPaint copies the page behind first
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            if(Parent!=null){var state=g.Save();g.TranslateTransform(-Left,-Top);InvokePaintBackground(Parent,new PaintEventArgs(g,Bounds));g.Restore(state);}
            var r=new RectangleF(0,0,Width,Height);float alpha=Enabled?1:.4f;
            bool lit=hover && Enabled;
            // Destructive actions (factory reset, uninstall, deleting replays) get a red frame of their own.
            if(Look==GameButtonLook.Danger){
                UiSkin.Slant(g,RectangleF.Inflate(r,-3,-4),Height*.3f,Color.FromArgb((int)((lit?150:110)*alpha),70,14,12),
                    Color.FromArgb((int)(255*alpha),UiSkin.Danger),1.4f,lit);
                UiSkin.Text(g,Text,UiSkin.Cjk,Height*.36f,Color.FromArgb((int)(255*alpha),255,214,208),Width/2f,Height/2f,1,false,FontStyle.Regular,Width*.8f);
                if(Focused && ShowFocusCues)using(var p=new Pen(Color.FromArgb(160,UiSkin.Danger)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,3,3,Width-7,Height-7);
                return;
            }
            string id=Look==GameButtonLook.Primary?"ver07/ms_sel:box_start2":Look==GameButtonLook.Secondary?"ver07/ms_sel:box_start1":
                On?"ver07/ms_sel:lamp_panel_sort":"ver07/ms_sel:lamp_panel_sort_off";
            if(!UiSkin.Draw(g,id,r,alpha,lit?.35f:0))
                UiSkin.Slant(g,RectangleF.Inflate(r,-2,-2),Height*.3f,
                    Look==GameButtonLook.Primary?(lit?Color.FromArgb(252,230,170):Color.FromArgb(240,214,140)):(lit?Color.FromArgb(28,58,68):Color.FromArgb(18,40,48)),
                    On || Look==GameButtonLook.Primary?UiSkin.Cyan:UiSkin.RowEdge,1.5f);
            var color=Look==GameButtonLook.Primary?UiSkin.Ink:On || Look==GameButtonLook.Secondary?Color.White:Color.FromArgb(205,220,225);
            if(!Enabled)color=Color.FromArgb(110,color);
            UiSkin.Text(g,Text,UiSkin.Cjk,Height*(Look==GameButtonLook.Lamp?.40f:.34f),color,Width/2f,Height/2f,1,false,
                Look==GameButtonLook.Primary || On?FontStyle.Bold:FontStyle.Regular,Width*.82f);
            if(Focused && ShowFocusCues)using(var p=new Pen(Color.FromArgb(160,UiSkin.Cyan)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,3,3,Width-7,Height-7);
        }
    }

    // Transparent text holder over a title the page paints itself, so screen readers and UI automation can read it.
    internal sealed class AccessibleCaption : Control {
        internal AccessibleCaption(){
            SetStyle(ControlStyles.SupportsTransparentBackColor|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            BackColor=Color.Transparent;TabStop=false;AccessibleRole=AccessibleRole.StaticText;
        }
        protected override void OnTextChanged(EventArgs e){AccessibleName=Text;base.OnTextChanged(e);}
        protected override void OnPaint(PaintEventArgs e){} // the parent's painting shows through
    }

    // Difficulty plate. Text stays the chart label (for example "EXH  13") for accessibility; the plate shows kind and level.
    internal sealed class LevelPlate : Button {
        internal string Kind="",Level="";
        internal bool Selected;
        bool hover;
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        internal LevelPlate(){
            Cursor=Cursors.Hand;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);
            BackColor=Color.Transparent;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        }
        protected override void OnPaintBackground(PaintEventArgs e){} // OnPaint copies the page behind first
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            if(Parent!=null){var state=g.Save();g.TranslateTransform(-Left,-Top);InvokePaintBackground(Parent,new PaintEventArgs(g,Bounds));g.Restore(state);}
            float size=Math.Min(Width,Height);var r=new RectangleF((Width-size)/2,(Height-size)/2,size,size);
            string kind=Kind.ToLowerInvariant();
            // hover brightens the plate's own texture, so the highlight keeps the triangle's outline
            if(!UiSkin.Draw(g,"ver07/psd_level:"+(Selected?"level_sel_":"level_panel_")+kind,r,Selected?1:hover?.8f:.55f,hover?.3f:0)){
                var pts=new[]{new PointF(r.Left,r.Top+size*.12f),new PointF(r.Right,r.Top+size*.12f),new PointF(r.Left+size/2,r.Bottom)};
                using(var b=new SolidBrush(Color.FromArgb(Selected?230:120,30,36,44)))g.FillPolygon(b,pts);
                using(var p=new Pen(Selected?UiSkin.Lime:UiSkin.RowEdge,2))g.DrawPolygon(p,pts);
                UiSkin.Text(g,Kind,UiSkin.Latin,size*.13f,Color.White,r.Left+size/2,r.Top+size*.12f,1);
            }
            // the dark inner triangle centres about 46 % down the plate
            UiSkin.Level(g,Level,r.Left+size/2,r.Top+size*.46f,size*.30f,Selected?1:hover?.85f:.6f);
        }
    }
}
