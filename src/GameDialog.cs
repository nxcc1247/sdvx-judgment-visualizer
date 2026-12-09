using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace VoltexScope {
    internal enum DialogTone {Normal,Caution,Error}

    // A dialog in the game's style: borderless, the ∇ backdrop, an English and a Chinese title in the header band (which
    // drags the window), a close mark, and an optional footer band for the buttons. Content is laid out in 96-dpi design
    // units scaled by K. The backdrop is rendered once into a layer, and transparent children copy their part of it.
    internal class GameDialog : Form {
        internal readonly float K;
        internal const float HeaderHeight=50,FooterHeight=72;
        readonly string english;
        readonly DialogTone tone;
        readonly PageLayer layer=new PageLayer();
        readonly CloseMark close=new CloseMark();
        bool footer;
        internal GameDialog(string english,string title,float width,float height,DialogTone tone=DialogTone.Normal){
            this.english=english;this.tone=tone;
            Text=title;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
            MinimizeBox=MaximizeBox=false;AutoScaleMode=AutoScaleMode.None;KeyPreview=true;
            BackColor=Backdrop.Top;ForeColor=Color.White;
            SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
            K=Math.Max(1,DeviceDpi/96f);
            Font=new Font(UiSkin.Cjk,15*K,GraphicsUnit.Pixel);
            ClientSize=new Size((int)Math.Round(width*K),(int)Math.Round(height*K));
            Controls.Add(close);Place(close,width-48,7,40,36);
            close.Click+=delegate{if(CancelButton!=null)CancelButton.PerformClick();else Close();};
        }
        internal Color Accent {get{return tone==DialogTone.Caution?UiSkin.Caution:tone==DialogTone.Error?UiSkin.Danger:UiSkin.Lime;}}
        protected float DesignWidth {get{return ClientSize.Width/K;}}
        protected float DesignHeight {get{return ClientSize.Height/K;}}
        // Positions a control in design units; skin controls also take the scale.
        protected void Place(Control c,float x,float y,float w,float h){
            c.SetBounds((int)Math.Round(x*K),(int)Math.Round(y*K),(int)Math.Round(w*K),(int)Math.Round(h*K));
            var skin=c as SkinControl;if(skin!=null)skin.SetScale(K);
        }
        // The bottom band behind the dialog's buttons.
        protected bool Footer {get{return footer;}set{footer=value;Repaint();}}
        protected float FooterTop {get{return DesignHeight-FooterHeight;}}
        // Painting behind the controls, in design units; call Repaint when what it shows changes.
        protected virtual void PaintContent(Graphics g){}
        protected void Repaint(){layer.Dirty();Invalidate(true);}
        protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ClassStyle|=0x20000;return p;}} // CS_DROPSHADOW
        protected override void OnPaintBackground(PaintEventArgs e){layer.Paint(e,ClientSize,Render);}
        void Render(Graphics g){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            Backdrop.Paint(g,new Rectangle(Point.Empty,ClientSize),.7f*K,HeaderHeight*K,new PointF(ClientSize.Width*.78f,ClientSize.Height*.7f));
            var state=g.Save();g.ScaleTransform(K,K);
            float w=DesignWidth,h=DesignHeight;
            float tw=UiSkin.Text(g,english,UiSkin.Latin,22,Accent,20,25,0,true);
            UiSkin.Text(g,Text,UiSkin.Cjk,16,Color.FromArgb(225,232,236),20+tw+12,26,0,false,FontStyle.Regular,Math.Max(10,w-tw-110));
            if(tone!=DialogTone.Normal){
                // an accent bar down the left edge of the body, ending above the footer
                float bar=Math.Max(20,Math.Min(100,h-HeaderHeight-(footer?FooterHeight:0)-14));
                using(var b=new SolidBrush(Color.FromArgb(200,Accent)))
                    g.FillPolygon(b,new[]{new PointF(1,HeaderHeight),new PointF(8,HeaderHeight),new PointF(8,HeaderHeight+bar),new PointF(1,HeaderHeight+bar+7)});
            }
            if(footer){
                using(var b=new SolidBrush(Color.FromArgb(150,4,8,12)))g.FillRectangle(b,1,h-FooterHeight,w-2,FooterHeight-1);
                using(var p=new Pen(Color.FromArgb(90,UiSkin.Cyan),1))g.DrawLine(p,1,h-FooterHeight,w-2,h-FooterHeight);
            }
            PaintContent(g);
            g.Restore(state);
            using(var p=new Pen(Color.FromArgb(150,UiSkin.Cyan),1))g.DrawRectangle(p,0,0,ClientSize.Width-1,ClientSize.Height-1);
        }
        protected override void WndProc(ref Message m){
            base.WndProc(ref m);
            // the header band works as the caption, so the dialog can be dragged by it
            if(m.Msg==Chrome.WM_NCHITTEST && m.Result==(IntPtr)1 && PointToClient(Chrome.Screen(m)).Y<HeaderHeight*K)m.Result=(IntPtr)Chrome.HitCaption;
        }
        protected override bool ProcessDialogKey(Keys keyData){
            if(keyData==Keys.Escape && CancelButton==null){Close();return true;}
            return base.ProcessDialogKey(keyData);
        }
        protected override void Dispose(bool disposing){if(disposing){layer.Dispose();Font.Dispose();}base.Dispose(disposing);}

        // The close mark in the header. A real button named 关闭, so keyboard and screen readers reach it.
        sealed class CloseMark : Button {
            bool hover;
            internal CloseMark(){
                Text=AccessibleName="关闭";Cursor=Cursors.Hand;TabStop=false;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);
                BackColor=Color.Transparent;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
            }
            protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
            protected override void OnPaintBackground(PaintEventArgs e){} // OnPaint copies the dialog behind first
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                if(Parent!=null){var state=g.Save();g.TranslateTransform(-Left,-Top);InvokePaintBackground(Parent,new PaintEventArgs(g,Bounds));g.Restore(state);}
                if(hover)using(var b=new SolidBrush(Color.FromArgb(200,196,43,28)))g.FillRectangle(b,ClientRectangle);
                float s=Height*.17f,cx=Width/2f,cy=Height/2f;
                using(var p=new Pen(hover?Color.White:Color.FromArgb(210,220,226),Math.Max(1,Height/22f))){
                    g.DrawLine(p,cx-s,cy-s,cx+s,cy+s);g.DrawLine(p,cx-s,cy+s,cx+s,cy-s);
                }
            }
        }
    }

    // Messages and confirmations in the dialog style, in place of MessageBox. Ask returns OK for the confirming button and
    // Cancel otherwise. A destructive confirmation keeps 取消 as the default button.
    internal static class GameMessage {
        internal static void Show(IWin32Window owner,string title,string text,DialogTone tone=DialogTone.Error){
            Ask(owner,title,text,tone,"确定",null,false,null);
        }
        internal static DialogResult Ask(IWin32Window owner,string title,string text,DialogTone tone,string confirm,string cancel,
                bool destructive,Control extra){
            using(var box=new MessageDialog(title,text,tone,confirm,cancel,destructive,extra)){
                Motion.FadeIn(box);
                try{return owner==null?box.ShowDialog():box.ShowDialog(owner);}
                finally{if(extra!=null && extra.Parent==box)box.Controls.Remove(extra);}
            }
        }
        sealed class MessageDialog : GameDialog {
            const float BoxWidth=480,Side=28,TextSize=16;
            readonly string message;readonly float textHeight;
            internal MessageDialog(string title,string text,DialogTone tone,string confirm,string cancel,bool destructive,Control extra)
                :base(tone==DialogTone.Caution?"CAUTION":tone==DialogTone.Error?"ERROR":"NOTICE",title,BoxWidth,BoxHeight(text,extra),tone){
                message=text;textHeight=Measure(text);AccessibleDescription=text;
                float y=HeaderHeight+22+textHeight+14;
                if(extra!=null){Controls.Add(extra);Place(extra,Side,y,BoxWidth-2*Side,28);}
                Footer=true;
                var ok=new GameButton(confirm,destructive?GameButtonLook.Danger:GameButtonLook.Primary){DialogResult=DialogResult.OK};
                Controls.Add(ok);Place(ok,BoxWidth-Side-150,FooterTop+12,150,48);
                if(cancel!=null){
                    var no=new GameButton(cancel){DialogResult=DialogResult.Cancel};
                    Controls.Add(no);Place(no,BoxWidth-Side-150-12-120,FooterTop+14,120,44);
                    CancelButton=no;AcceptButton=destructive?no:ok;
                    Shown+=delegate{(destructive?no:ok).Focus();};
                }else{CancelButton=ok;AcceptButton=ok;Shown+=delegate{ok.Focus();};}
            }
            // Measured the way PaintContent draws it, in 96-dpi pixels.
            static float Measure(string text){
                using(var bmp=new Bitmap(1,1))using(var g=Graphics.FromImage(bmp))using(var f=new Font(UiSkin.Cjk,TextSize,GraphicsUnit.Pixel)){
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    return (float)Math.Ceiling(g.MeasureString(text,f,(int)(BoxWidth-2*Side)).Height);
                }
            }
            static float BoxHeight(string text,Control extra){return HeaderHeight+22+Measure(text)+14+(extra!=null?42:0)+FooterHeight;}
            protected override void PaintContent(Graphics g){
                using(var f=new Font(UiSkin.Cjk,TextSize,GraphicsUnit.Pixel))using(var b=new SolidBrush(Color.White))
                    g.DrawString(message,f,b,new RectangleF(Side,HeaderHeight+22,BoxWidth-2*Side,textHeight+4));
            }
        }
    }
}
