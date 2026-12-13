using System;
using System.Drawing;
using System.Windows.Forms;

namespace VoltexScope {
    // Hosts the play-screen renderer. The portrait 1080x1920 scene is scaled to fit and centred in the control.
    internal sealed class GameView : Control {
        readonly GameSkin skin;
        readonly bool offscreenLayout;
        GameScene scene;
        SceneTarget target;
        readonly Timer pendingStage=new Timer{Interval=32};
        internal GameScene Scene {get{return scene;}}
        IntPtr dc,rc;
        Frame current;
        internal Chart Chart;
        internal HudInfo Info=new HudInfo();
        internal bool Failed {get;private set;}
        internal void UseStraightTrack(){Failed=true;}
        readonly FramePacer pacer;
        internal GameView(GameSkin skin,bool offscreenLayout=false){
            pendingStage.Tick+=delegate{pendingStage.Stop();if(IsHandleCreated && Visible)Invalidate();};
            this.skin=skin;this.offscreenLayout=offscreenLayout;
            SetStyle(ControlStyles.Opaque|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            DoubleBuffered=false;BackColor=Color.Black;TabStop=false;
            pacer=new FramePacer(this);VisibleChanged+=delegate{Schedule();};
        }
        protected override void Dispose(bool disposing){if(disposing){pendingStage.Dispose();pacer.Dispose();}base.Dispose(disposing);}
        // A moving frame repaints once per display refresh through the pacer; a still frame repaints when it changes.
        void Schedule(){pacer.Update(!offscreenLayout && IsHandleCreated && Visible && current!=null && current.Moving);}
        protected override CreateParams CreateParams {
            get{var p=base.CreateParams;p.ClassStyle|=0x20;p.Style|=0x04000000;return p;} // CS_OWNDC keeps one device context for the GL surface
        }
        internal Frame Current {get{return current;}set{current=value;Schedule();if(!pacer.Animating && !(offscreenLayout && current!=null && current.Moving))Invalidate();}}
        internal void SuspendPlayback(){pacer.Update(false);}
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            if(offscreenLayout)return;
            dc=GL.GetDC(Handle);rc=GL.CreateContext(dc);
            if(rc==IntPtr.Zero){Failed=true;return;}
            scene=new GameScene(skin);target=new SceneTarget();Schedule();
        }
        protected override void OnHandleDestroyed(EventArgs e){
            if(rc!=IntPtr.Zero){
                GL.wglMakeCurrent(dc,rc);
                if(target!=null){target.Dispose();target=null;}
                if(scene!=null){scene.Dispose();scene=null;}
                GL.wglMakeCurrent(IntPtr.Zero,IntPtr.Zero);GL.wglDeleteContext(rc);rc=IntPtr.Zero;
            }
            if(dc!=IntPtr.Zero){GL.ReleaseDC(Handle,dc);dc=IntPtr.Zero;}
            base.OnHandleDestroyed(e);
        }
        protected override void OnPaintBackground(PaintEventArgs e){} // the GL frame covers every pixel
        protected override void OnPaint(PaintEventArgs e){
            try{
                if(rc==IntPtr.Zero || scene==null || ClientSize.Width<2 || ClientSize.Height<2){e.Graphics.Clear(Color.Black);return;}
                DrawScene();GL.SwapBuffers(dc);
            }finally{pacer.Painted();}
        }
        internal bool ReadScene(Size size,IntPtr pixels,Frame frame){
            if(Size!=size)Size=size;var handle=Handle;
            if(rc==IntPtr.Zero || scene==null)return false;
            current=frame;DrawScene(true);
            ReadPixels(0,0,size.Width,size.Height,0x80E1,0x1401,pixels);
            return true;
        }
        [System.Runtime.InteropServices.DllImport("opengl32.dll",EntryPoint="glReadPixels")]
        static extern void ReadPixels(int x,int y,int width,int height,int format,int type,IntPtr pixels);
        void DrawScene(bool topDown=false){
            GL.wglMakeCurrent(dc,rc);
            Size output=ClientSize;
            Size render=target.Begin(output);
            int cw=render.Width,ch=render.Height;
            GL.glViewport(0,0,cw,ch);GL.glClearColor(0,0,0,1);GL.glClear(GL.COLOR_BUFFER_BIT|0x400);
            if(current!=null){
                var stage=PlaybackLayout.Fit(render,GameScene.ScreenSize);
                GL.glViewport(stage.X,topDown?stage.Y:ch-stage.Bottom,stage.Width,stage.Height);
                GL.glMatrixMode(GL.PROJECTION);GL.glLoadIdentity();GL.glOrtho(0,GameScene.W,topDown?0:GameScene.H,topDown?GameScene.H:0,-1,1);
                GL.glMatrixMode(GL.MODELVIEW);GL.glLoadIdentity();
                GL.glHint(GL.PERSPECTIVE_CORRECTION_HINT,GL.NICEST);GL.glEnable(GL.BLEND);
                GL.glBlendFunc(GL.SRC_ALPHA,GL.ONE_MINUS_SRC_ALPHA);
                scene.Draw(current,Chart,Info,stage.Height/GameScene.H);
                if(!topDown && !current.Moving && scene.StagePending)pendingStage.Start();
            }
            target.Resolve(output);
        }
    }
}
