using System;
using System.Drawing;
using System.Windows.Forms;

namespace VoltexScope {
    // Hosts the play-screen renderer. The portrait 1080x1920 scene is scaled to fit and centred in the control.
    internal sealed class GameView : Control {
        readonly GameSkin skin;
        readonly bool offscreenLayout;
        GameScene scene;
        IntPtr dc,rc;
        Frame current;
        internal Chart Chart;
        internal HudInfo Info=new HudInfo();
        internal bool Failed {get;private set;}
        internal void UseStraightTrack(){Failed=true;}
        readonly FramePacer pacer;
        internal GameView(GameSkin skin,bool offscreenLayout=false){
            this.skin=skin;this.offscreenLayout=offscreenLayout;
            SetStyle(ControlStyles.Opaque|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            DoubleBuffered=false;BackColor=Color.Black;TabStop=false;
            pacer=new FramePacer(this);VisibleChanged+=delegate{Schedule();};
        }
        protected override void Dispose(bool disposing){if(disposing)pacer.Dispose();base.Dispose(disposing);}
        // A moving frame repaints once per display refresh through the pacer; a still frame repaints when it changes.
        void Schedule(){pacer.Update(!offscreenLayout && IsHandleCreated && Visible && current!=null && current.Moving);}
        protected override CreateParams CreateParams {
            get{var p=base.CreateParams;p.ClassStyle|=0x20;return p;} // CS_OWNDC keeps one device context for the GL surface
        }
        internal Frame Current {get{return current;}set{current=value;Schedule();if(!pacer.Animating)Invalidate();}}
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            if(offscreenLayout)return;
            dc=GL.GetDC(Handle);rc=GL.CreateContext(dc);
            if(rc==IntPtr.Zero){Failed=true;return;}
            scene=new GameScene(skin);Schedule();
        }
        protected override void OnHandleDestroyed(EventArgs e){
            if(rc!=IntPtr.Zero){
                GL.wglMakeCurrent(dc,rc);
                if(scene!=null){scene.Dispose();scene=null;}
                GL.wglMakeCurrent(IntPtr.Zero,IntPtr.Zero);GL.wglDeleteContext(rc);rc=IntPtr.Zero;
            }
            if(dc!=IntPtr.Zero){GL.ReleaseDC(Handle,dc);dc=IntPtr.Zero;}
            base.OnHandleDestroyed(e);
        }
        protected override void OnPaintBackground(PaintEventArgs e){} // the GL frame covers every pixel
        protected override void OnPaint(PaintEventArgs e){
            if(rc==IntPtr.Zero || scene==null || ClientSize.Width<2 || ClientSize.Height<2){e.Graphics.Clear(Color.Black);return;}
            DrawScene();GL.SwapBuffers(dc);pacer.Painted();
        }
        internal bool ReadScene(Bitmap pixels,Frame frame){
            Size=pixels.Size;var handle=Handle;
            if(rc==IntPtr.Zero || scene==null)return false;
            current=frame;DrawScene();
            var data=pixels.LockBits(new Rectangle(Point.Empty,pixels.Size),System.Drawing.Imaging.ImageLockMode.WriteOnly,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try{ReadPixels(0,0,pixels.Width,pixels.Height,0x80E1,0x1401,data.Scan0);}finally{pixels.UnlockBits(data);}
            return true;
        }
        [System.Runtime.InteropServices.DllImport("opengl32.dll",EntryPoint="glReadPixels")]
        static extern void ReadPixels(int x,int y,int width,int height,int format,int type,IntPtr pixels);
        void DrawScene(){
            GL.wglMakeCurrent(dc,rc);
            int cw=ClientSize.Width,ch=ClientSize.Height;
            GL.glViewport(0,0,cw,ch);GL.glClearColor(0,0,0,1);GL.glClear(GL.COLOR_BUFFER_BIT);
            if(current!=null){
                var stage=PlaybackLayout.Fit(ClientSize,GameScene.ScreenSize);
                GL.glViewport(stage.X,ch-stage.Bottom,stage.Width,stage.Height);
                GL.glMatrixMode(GL.PROJECTION);GL.glLoadIdentity();GL.glOrtho(0,GameScene.W,GameScene.H,0,-1,1);
                GL.glMatrixMode(GL.MODELVIEW);GL.glLoadIdentity();
                GL.glHint(GL.PERSPECTIVE_CORRECTION_HINT,GL.NICEST);GL.glEnable(GL.BLEND);
                GL.glBlendFunc(GL.SRC_ALPHA,GL.ONE_MINUS_SRC_ALPHA);
                scene.Draw(current,Chart,Info,stage.Height/GameScene.H);
            }

        }
    }
}
