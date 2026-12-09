using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoltexScope {
    internal sealed class ShutterCard {public string Title="",Artist="",Kind="",Level="";}

    // Page change in the style of the game's shutter. The caller switches pages at once; this layered window shows a
    // snapshot of the old page while two doors close over it, then opens the doors on the live new page.
    // The window ignores the mouse and never takes focus, so the new page is usable while the doors open.
    internal sealed class ShutterTransition : Form {
        // timing (ms): doors close 0–320 (accelerating), hold to 560, open 560–940 (decelerating)
        const double CloseEnd=320,HoldEnd=560,OpenEnd=940;
        // While the studio starts, the doors stay shut at this point of the hold (emblem landed, nameplate shown).
        const double CoverHold=540;
        static ShutterTransition current;
        readonly Bitmap snapshot;readonly ShutterCard card;
        readonly Stopwatch clock=Stopwatch.StartNew(),spinClock=Stopwatch.StartNew();
        readonly Action frame;
        bool covering,revealRequested;double phaseOffset;
        readonly int w,h;readonly float k;
        IntPtr memDc,dib,oldBitmap;Bitmap surface;Graphics g;
        Bitmap leftDoor,rightDoor,plate,glow,face;Graphics glowGraphics;int leftX,rightX;float seamTop,seamBottom,travel;

        internal static bool Allowed {get{return SystemInformation.UIEffectsEnabled;}}

        // Takes a picture of the owner's client area as it is on screen now; null when it cannot be captured.
        internal static Bitmap Snapshot(Form owner){
            if(!owner.Visible || owner.WindowState==FormWindowState.Minimized || owner.ClientSize.Width<200 || owner.ClientSize.Height<200)return null;
            var r=owner.RectangleToScreen(owner.ClientRectangle);
            var bmp=new Bitmap(r.Width,r.Height,PixelFormat.Format32bppPArgb);
            try{using(var gr=Graphics.FromImage(bmp))gr.CopyFromScreen(r.Location,Point.Empty,r.Size);return bmp;}
            catch(System.ComponentModel.Win32Exception){bmp.Dispose();return null;} // the desktop is locked or switching: no animation
        }

        // Covers the owner with the snapshot, runs the page change underneath, then starts the doors. The clock starts
        // after the change, so a slow load does not eat the closing animation.
        internal static void Play(Form owner,Bitmap snapshot,ShutterCard card,Action change){
            if(current!=null)current.Finish();
            if(snapshot==null){change();return;}
            var t=new ShutterTransition(owner,snapshot,card);
            current=t;t.Render(0);t.Show(owner);
            // An owner kept above other windows (the game view, or any always-on-top setting) would otherwise cover the shutter.
            if((GetWindowLong(owner.Handle,-20)&0x8)!=0)SetWindowPos(t.Handle,(IntPtr)(-1),0,0,0,0,0x13); // WS_EX_TOPMOST → HWND_TOPMOST, no move, size or activation
            try{change();}
            catch{t.Finish();throw;}
            // The new page's first paint (layout, cached layers, the play screen's textures) happens now, under the
            // snapshot, so it does not stall the doors once they start moving.
            RedrawWindow(owner.Handle,IntPtr.Zero,IntPtr.Zero,0x100|0x80); // RDW_UPDATENOW | RDW_ALLCHILDREN
            t.Prepare();
            t.clock.Restart();DisplayClock.Add(t.frame);
        }

        // The start-up screen: the shutter already shut over the owner before it first appears. The doors meet with their
        // flash, the emblem lands and the nameplate reads 正在载入; then they wait, the bezel still turning, until Reveal
        // opens them on the first page (never before the emblem has landed). Null when animation effects are off.
        internal static ShutterTransition Cover(Form owner){
            if(!Allowed || owner.WindowState==FormWindowState.Minimized)return null;
            if(current!=null)current.Finish();
            var t=new ShutterTransition(owner,null,new ShutterCard{Title="SDVX 判定工作台",Artist="正在载入"}){covering=true};
            current=t;t.Prepare();t.Render(CloseEnd);t.Show(owner);
            if((GetWindowLong(owner.Handle,-20)&0x8)!=0)SetWindowPos(t.Handle,(IntPtr)(-1),0,0,0,0,0x13);
            // the cover follows the window if it moves while loading; a new size would need new doors, so it just leaves
            EventHandler follow=null;
            follow=delegate{
                if(t.IsDisposed){owner.LocationChanged-=follow;owner.SizeChanged-=follow;return;}
                var r=owner.RectangleToScreen(owner.ClientRectangle);
                if(r.Width!=t.w || r.Height!=t.h || owner.WindowState==FormWindowState.Minimized){t.Finish();return;}
                t.Location=r.Location;
            };
            owner.LocationChanged+=follow;owner.SizeChanged+=follow;
            t.FormClosed+=delegate{owner.LocationChanged-=follow;owner.SizeChanged-=follow;};
            t.clock.Restart();DisplayClock.Add(t.frame);
            return t;
        }
        // Opens a start-up cover on the page now under it.
        internal void Reveal(){revealRequested=true;}

        ShutterTransition(Form owner,Bitmap snapshot,ShutterCard card){
            this.snapshot=snapshot;this.card=card;
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            Bounds=owner.RectangleToScreen(owner.ClientRectangle);w=Math.Max(1,Width);h=Math.Max(1,Height);
            k=Math.Min(w,h)/1080f;
            seamTop=w/2f+.074f*h;seamBottom=w/2f-.074f*h;travel=w/2f+.074f*h+40*k;
            CreateSurface();
            leftDoor=Door(true,out leftX);rightDoor=Door(false,out rightX);
            frame=delegate{
                if(covering){
                    double held=Math.Min(CoverHold,CloseEnd+clock.Elapsed.TotalMilliseconds);
                    if(revealRequested && held>=CoverHold){covering=false;phaseOffset=HoldEnd;clock.Restart();}
                    else{Render(held);return;}
                }
                double ms=phaseOffset+clock.Elapsed.TotalMilliseconds;
                if(ms>=OpenEnd)Finish();else Render(ms);
            };
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get{var p=base.CreateParams;p.ExStyle|=0x80000|0x20|0x8000000|0x80;return p;} // layered, transparent to the mouse, no activation, tool window
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;} // WM_NCHITTEST: HTTRANSPARENT
            base.WndProc(ref m);
        }
        void Finish(){
            DisplayClock.Remove(frame);if(current==this)current=null;
            if(!IsDisposed)Close();
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                DisplayClock.Remove(frame);if(snapshot!=null)snapshot.Dispose();
                if(leftDoor!=null)leftDoor.Dispose();if(rightDoor!=null)rightDoor.Dispose();if(plate!=null)plate.Dispose();
                if(glowGraphics!=null)glowGraphics.Dispose();if(glow!=null)glow.Dispose();if(face!=null)face.Dispose();
                if(g!=null)g.Dispose();if(surface!=null)surface.Dispose();
            }
            if(memDc!=IntPtr.Zero){SelectObject(memDc,oldBitmap);DeleteDC(memDc);memDc=IntPtr.Zero;}
            if(dib!=IntPtr.Zero){DeleteObject(dib);dib=IntPtr.Zero;}
            base.Dispose(disposing);
        }

        // Loads the textures and builds the cached pictures before the clock starts, so the frames that first need them do not stall.
        void Prepare(){
            UiSkin.Image(Parts[0].Id);UiSkin.Image("ver07/shutter:logo_parts_02");
            if(UiSkin.Image(Parts[1].Id)!=null)face=EmblemFace();
            if(card!=null)plate=Nameplate();
        }
        static double Clamp(double v){return v<0?0:v>1?1:v;}
        static double OutCubic(double t){t=1-t;return 1-t*t*t;}
        static double OutBack(double t){const double c=1.6;t-=1;return 1+(c+1)*t*t*t+c*t*t;}
        static double ClosedAmount(double ms){
            if(ms<CloseEnd){double t=Clamp(ms/CloseEnd);return t*t;}
            if(ms<HoldEnd)return 1;
            return 1-OutCubic(Clamp((ms-HoldEnd)/(OpenEnd-HoldEnd)));
        }

        // The drawing surface is a DIB the window is updated from directly, so a frame costs no extra copy.
        void CreateSurface(){
            var info=new BitmapInfoHeader{Size=40,Width=w,Height=-h,Planes=1,BitCount=32};
            memDc=CreateCompatibleDC(IntPtr.Zero);IntPtr bits;
            dib=CreateDIBSection(memDc,ref info,0,out bits,IntPtr.Zero,0);
            if(dib==IntPtr.Zero)throw new InvalidOperationException("无法创建转场画面。");
            oldBitmap=SelectObject(memDc,dib);
            surface=new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,bits);
            g=Graphics.FromImage(surface);g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.Bilinear;g.PixelOffsetMode=PixelOffsetMode.HighQuality; // moving parts: plain bilinear keeps frames short
        }

        // A door in its closed position: slanted slab, fine triangular lattice, guide rails and the glowing seam. The bitmap
        // covers only the door's own span (x is where it starts), so each frame blends about half as many pixels.
        Bitmap Door(bool left,out int x){
            int glow=(int)Math.Ceiling(20*k)+2;
            x=left?0:Math.Max(0,(int)Math.Floor(Math.Min(seamTop,seamBottom))-glow);
            int right=left?Math.Min(w,(int)Math.Ceiling(Math.Max(seamTop,seamBottom))+glow):w;
            var bmp=new Bitmap(Math.Max(1,right-x),h,PixelFormat.Format32bppPArgb);
            using(var d=Graphics.FromImage(bmp)){
                d.TranslateTransform(-x,0);
                d.SmoothingMode=SmoothingMode.AntiAlias;
                var pts=left?new[]{new PointF(-2,0),new PointF(seamTop,0),new PointF(seamBottom,h),new PointF(-2,h)}
                            :new[]{new PointF(seamTop,0),new PointF(w+2,0),new PointF(w+2,h),new PointF(seamBottom,h)};
                using(var path=new GraphicsPath()){
                    path.AddPolygon(pts);
                    using(var b=new LinearGradientBrush(new RectangleF(0,0,w,h),Color.FromArgb(22,32,24),Color.FromArgb(5,8,7),90f))d.FillPath(b,path);
                    d.SetClip(path);
                    float step=56*k,run=h*.57735f,dx=step/.866f;
                    using(var lattice=new Pen(Color.FromArgb(20,170,220,140),1)){
                        for(float y=0;y<=h;y+=step)d.DrawLine(lattice,0,y,w,y);
                        for(float c=-run;c<w+run;c+=dx){d.DrawLine(lattice,c,0,c+run,h);d.DrawLine(lattice,c,0,c-run,h);}
                    }
                    using(var scan=new Pen(Color.FromArgb(10,255,255,255),1))for(int y=0;y<h;y+=4)d.DrawLine(scan,0,y,w,y);
                    foreach(float y in new[]{h*.18f,h*.82f})using(var rail=new Pen(Color.FromArgb(60,UiSkin.Lime),Math.Max(1,2*k)))d.DrawLine(rail,0,y,w,y);
                    d.ResetClip();
                }
                foreach(var wa in new[]{new[]{34f,14f},new[]{18f,34f},new[]{8f,90f}})
                    using(var pen=new Pen(Color.FromArgb((int)wa[1],UiSkin.Lime),wa[0]*k))d.DrawLine(pen,seamTop,0,seamBottom,h);
                using(var core=new Pen(Color.FromArgb(255,236,255,200),Math.Max(1.5f,2.5f*k)))d.DrawLine(core,seamTop,0,seamBottom,h);
            }
            return bmp;
        }

        void Render(double ms){
            // before the doors meet the opaque snapshot replaces the whole surface; afterwards the open gap must be clear
            if(ms<CloseEnd){g.CompositingMode=CompositingMode.SourceCopy;Blit(snapshot,0);g.CompositingMode=CompositingMode.SourceOver;}
            else g.Clear(Color.Transparent);
            float p=(float)ClosedAmount(ms),o=(1-p)*travel;
            if(p>0){Blit(leftDoor,leftX-(int)Math.Round(o));Blit(rightDoor,rightX+(int)Math.Round(o));}
            Flash(ms);Emblem(ms);Nameplate(ms);
            Present();
        }
        // Pixel-for-pixel copy at x (the bitmaps' resolution may differ from the surface's, so no unscaled drawing).
        internal void DrawInto(Graphics output,Point origin){output.DrawImageUnscaled(surface,origin);}
        void Blit(Bitmap image,int x){g.DrawImage(image,new Rectangle(x,0,image.Width,image.Height),0,0,image.Width,image.Height,GraphicsUnit.Pixel);}
        // Wash, bloom and light streak at the moment the doors meet. The wash and the bloom are smooth gradients, so they
        // are drawn at a quarter of the window's resolution and copied up without filtering (GDI+ filtering of a picture
        // this large, or a full-size gradient, costs several frames); the thin streak stays at full resolution.
        void Flash(double ms){
            if(ms<CloseEnd-10 || ms>CloseEnd+150)return;
            float t=(float)Clamp((ms-(CloseEnd-10))/160),a=1-t;
            const int quarter=4;
            if(glow==null){
                glow=new Bitmap(Math.Max(1,(w+quarter-1)/quarter),Math.Max(1,(h+quarter-1)/quarter),PixelFormat.Format32bppPArgb);
                glowGraphics=Graphics.FromImage(glow);glowGraphics.SmoothingMode=SmoothingMode.AntiAlias;
            }
            var q=glowGraphics;
            q.CompositingMode=CompositingMode.SourceCopy;
            using(var b=new SolidBrush(Color.FromArgb((int)(34*a),230,255,200)))q.FillRectangle(b,0,0,glow.Width,glow.Height);
            q.CompositingMode=CompositingMode.SourceOver;
            float cx=glow.Width/2f,cy=glow.Height/2f,kq=k/quarter;
            using(var bloom=new GraphicsPath()){
                float rx=(520+380*t)*kq,ry=(300+140*t)*kq;bloom.AddEllipse(cx-rx,cy-ry,rx*2,ry*2);
                using(var pb=new PathGradientBrush(bloom){CenterColor=Color.FromArgb((int)(150*a),220,255,170),SurroundColors=new[]{Color.FromArgb(0,220,255,170)}})q.FillPath(pb,bloom);
            }
            var mode=g.InterpolationMode;var offset=g.PixelOffsetMode;
            g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(glow,new Rectangle(0,0,glow.Width*quarter,glow.Height*quarter),0,0,glow.Width,glow.Height,GraphicsUnit.Pixel);
            g.InterpolationMode=mode;g.PixelOffsetMode=offset;
            var streak=UiSkin.Image("ver07/shutter:logo_parts_02");
            if(streak!=null){float sw=w*(.9f+.9f*t),sh=sw*streak.Height/streak.Width*.6f;UiSkin.Draw(g,"ver07/shutter:logo_parts_02",new RectangleF((w-sw)/2,(h-sh)/2,sw,sh),a);}
        }

        // Emblem parts are placed by their own measured centres (fitted from the texture outlines), not their image centres:
        // the silver arc is a half-ring cut whose circle centre sits at (194.2, 194.4) of its 332 px canvas.
        struct Part {
            public string Id;public float Px,Py,NativeR,Radius;
            public Part(string id,float px,float py,float nativeR,float radius){Id=id;Px=px;Py=py;NativeR=nativeR;Radius=radius;}
        }
        static readonly Part[] Parts={
            new Part("ver07/shutter:logo_parts_10",194.2f,194.4f,193.1f,1.18f),  // silver half bezel, rotates
            new Part("ver07/shutter:logo_parts_09",153.3f,152.8f,151.7f,.955f),  // dark disc
            new Part("ver07/shutter:logo_parts_08",148.3f,147.5f,139.7f,.85f),   // green grid disc
            new Part("ver07/shutter:logo_parts_07",108.2f,108.5f,99.7f,.915f),   // silver ring
            new Part("ver07/shutter:logo_parts_11",161.2f,160.5f,155.5f,1.12f),  // lime ring
            new Part("ver07/shutter:logo_parts_04",188f,113.7f,(321f-10f)*2/3,.66f) // ∇ by its centroid; circumradius is 2/3 of its height
        };
        // The emblem's scale at the start of its bounce.
        const float EmblemMax=1.35f;
        void Emblem(double ms){
            if(ms<300)return;
            double a,s;
            if(ms<HoldEnd){double t=Clamp((ms-300)/180);s=EmblemMax-.35*OutBack(t);a=Clamp((ms-300)/90);}
            else{double t=Clamp((ms-HoldEnd)/150);s=1+.28*OutCubic(t);a=1-t;}
            if(a<=0)return;
            // the bezel turns on its own clock, so it keeps turning while a start-up cover holds
            float cx=w/2f,cy=h*.4f,R=(float)(170*k*s),alpha=(float)a,spin=(float)(spinClock.Elapsed.TotalMilliseconds*.22);
            if(UiSkin.Image(Parts[1].Id)==null){
                // without the game's textures: a lime ring and a ∇ in the same proportions
                using(var pen=new Pen(Color.FromArgb((int)(230*alpha),UiSkin.Lime),6*k))g.DrawEllipse(pen,cx-R,cy-R,2*R,2*R);
                float r=R*.66f;
                using(var pen=new Pen(Color.FromArgb((int)(255*alpha),UiSkin.Lime),10*k))
                    g.DrawPolygon(pen,new[]{new PointF(cx-r*.866f,cy-r*.5f),new PointF(cx+r*.866f,cy-r*.5f),new PointF(cx,cy+r)});
                return;
            }
            // the turning bezel goes underneath, then the fixed parts as one picture
            var bezel=Parts[0];var bezelImage=UiSkin.Image(bezel.Id);
            if(bezelImage!=null){
                float scale=R*bezel.Radius/bezel.NativeR;
                var state=g.Save();g.TranslateTransform(cx,cy);g.RotateTransform(spin);
                UiSkin.Draw(g,bezel.Id,new RectangleF(-bezel.Px*scale,-bezel.Py*scale,bezelImage.Width*scale,bezelImage.Height*scale),alpha);
                g.Restore(state);
            }
            if(face==null)face=EmblemFace();
            float size=face.Width*(float)s;var dest=new RectangleF(cx-size/2,cy-size/2,size,size);
            // at rest (scale 1, fully shown) the picture is copied pixel for pixel, which is far cheaper than resampling it
            if(alpha>=1 && Math.Abs(s-1)<.002)g.DrawImage(face,new Rectangle((int)Math.Round(cx-face.Width/2f),(int)Math.Round(cy-face.Height/2f),face.Width,face.Height),0,0,face.Width,face.Height,GraphicsUnit.Pixel);
            else if(alpha>=1)g.DrawImage(face,dest);
            else using(var ia=new ImageAttributes()){
                ia.SetColorMatrix(new ColorMatrix{Matrix33=alpha});
                g.DrawImage(face,new[]{dest.Location,new PointF(dest.Right,dest.Top),new PointF(dest.Left,dest.Bottom)},new RectangleF(0,0,face.Width,face.Height),GraphicsUnit.Pixel,ia);
            }
        }
        // Every part except the bezel, composed once around its common centre at the resting scale.
        Bitmap EmblemFace(){
            float R=170*k,half=1;
            for(int i=1;i<Parts.Length;i++){
                var part=Parts[i];var img=UiSkin.Image(part.Id);if(img==null)continue;
                float scale=R*part.Radius/part.NativeR;
                half=Math.Max(half,Math.Max(Math.Max(part.Px,img.Width-part.Px),Math.Max(part.Py,img.Height-part.Py))*scale);
            }
            int side=(int)Math.Ceiling(half*2)+2;
            var bmp=new Bitmap(side,side,PixelFormat.Format32bppPArgb);
            using(var e=Graphics.FromImage(bmp)){
                e.InterpolationMode=InterpolationMode.HighQualityBicubic;e.PixelOffsetMode=PixelOffsetMode.HighQuality;e.TranslateTransform(side/2f,side/2f);
                for(int i=1;i<Parts.Length;i++){
                    var part=Parts[i];var img=UiSkin.Image(part.Id);if(img==null)continue;
                    float scale=R*part.Radius/part.NativeR;
                    UiSkin.Draw(e,part.Id,new RectangleF(-part.Px*scale,-part.Py*scale,img.Width*scale,img.Height*scale),i==2?.9f:1);
                }
            }
            return bmp;
        }
        void Nameplate(double ms){
            if(card==null || ms<380)return;
            double a,lift;
            if(ms<HoldEnd){double t=Clamp((ms-380)/140);a=t;lift=(1-OutCubic(t))*28;}
            else{double t=Clamp((ms-HoldEnd)/110);a=1-t;lift=0;}
            if(a<=0)return;
            if(plate==null)plate=Nameplate();
            float y=(float)(h*.4f+238*k+lift*k);
            using(var ia=new ImageAttributes()){
                ia.SetColorMatrix(new ColorMatrix{Matrix33=(float)a});
                g.DrawImage(plate,new Rectangle((w-plate.Width)/2,(int)Math.Round(y),plate.Width,plate.Height),0,0,plate.Width,plate.Height,GraphicsUnit.Pixel,ia);
            }
        }
        // The nameplate and the line under it, drawn once at full opacity; frames only fade and lift the bitmap.
        Bitmap Nameplate(){
            float pw=660*k,ph=107*k;
            var bmp=new Bitmap((int)Math.Ceiling(pw)+2,(int)Math.Ceiling(ph+62*k),PixelFormat.Format32bppPArgb);
            using(var p=Graphics.FromImage(bmp)){
                p.SmoothingMode=SmoothingMode.AntiAlias;p.InterpolationMode=InterpolationMode.HighQualityBilinear;p.PixelOffsetMode=PixelOffsetMode.HighQuality;
                float cx=bmp.Width/2f;var box=new RectangleF(cx-pw/2,0,pw,ph);
                if(!UiSkin.Draw(p,"ver07/play_now:7_nameplate",box))
                    UiSkin.Slant(p,box,ph*.3f,Color.FromArgb(220,12,18,24),Color.FromArgb(220,UiSkin.Lime),1.5f);
                UiSkin.Text(p,card.Title,UiSkin.Title,34*k,Color.White,cx,ph/2,1,false,FontStyle.Regular,pw*.85f);
                float py=ph+31*k,left=cx;
                if(card.Kind.Length>0){
                    float lw=150*k,lh=lw*52/202;left=cx-lw-12*k;
                    string id="ver07/psd_level:level_small_"+card.Kind.ToLowerInvariant();
                    if(UiSkin.Draw(p,id,new RectangleF(left,py-lh/2,lw,lh)))
                        UiSkin.Text(p,card.Level,UiSkin.Digits,lh*.36f,Color.White,left+(164f-14)/178*lw,py-lh/2+25f*lh/52,2);
                    else UiSkin.Text(p,card.Kind+"  "+card.Level,UiSkin.Latin,18*k,Color.White,left+lw/2,py,1);
                    left=cx+12*k;
                }
                UiSkin.Text(p,card.Artist,UiSkin.Subtitle,24*k,UiSkin.Muted,card.Kind.Length>0?left:cx,py,card.Kind.Length>0?0:1,false,FontStyle.Regular,pw*.45f);
            }
            return bmp;
        }
        void Present(){
            var screen=new NativePoint{X=Left,Y=Top};var size=new NativeSize{Cx=w,Cy=h};var source=new NativePoint();
            var blend=new BlendFunction{Op=0,Flags=0,Alpha=255,Format=1};
            g.Flush(FlushIntention.Sync);
            UpdateLayeredWindow(Handle,IntPtr.Zero,ref screen,ref size,memDc,ref source,0,ref blend,2);
        }

        [StructLayout(LayoutKind.Sequential)] struct NativePoint {public int X,Y;}
        [StructLayout(LayoutKind.Sequential)] struct NativeSize {public int Cx,Cy;}
        [StructLayout(LayoutKind.Sequential,Pack=1)] struct BlendFunction {public byte Op,Flags,Alpha,Format;}
        [StructLayout(LayoutKind.Sequential)] struct BitmapInfoHeader {
            public int Size,Width,Height;public short Planes,BitCount;public int Compression,SizeImage,XPelsPerMeter,YPelsPerMeter,ClrUsed,ClrImportant;
        }
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr hwnd,IntPtr rect,IntPtr region,uint flags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr screenDc,ref NativePoint position,ref NativeSize size,
            IntPtr sourceDc,ref NativePoint source,int key,ref BlendFunction blend,int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfoHeader info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    }
}
