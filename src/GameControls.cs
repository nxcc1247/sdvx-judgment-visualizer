using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace VoltexScope {
    // Game-styled controls shared by the pages and the dialogs. Each one paints in design units (the pages use
    // 1920x1080 landscape and 1080x1920 portrait, the dialogs 96-dpi pixels) scaled by K, the pixels per design unit
    // that the page layout or dialog hands down.
    internal abstract class SkinControl : Control {
        internal float K=1;
        protected SkinControl(){
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
                ControlStyles.SupportsTransparentBackColor|ControlStyles.ResizeRedraw,true);
            BackColor=Color.Transparent;TabStop=false;
        }
        internal void SetScale(float k){if(Math.Abs(k-K)>.0005f){K=k;OnScaleChanged();Invalidate(true);}}
        protected virtual void OnScaleChanged(){}
        protected float Wd {get{return Width/K;}}
        protected float Hd {get{return Height/K;}}
        protected Graphics Begin(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;g.ScaleTransform(K,K);return g;
        }
    }

    // Section heading: English label in the game's lime, Chinese label beside it, fading rule underneath. Design height 36.
    internal sealed class SectionTitle : SkinControl {
        readonly string en;
        internal SectionTitle(string en,string zh){this.en=en;Text=zh;AccessibleName=zh;AccessibleRole=AccessibleRole.StaticText;}
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);
            float w=UiSkin.Text(g,en,UiSkin.Latin,22,UiSkin.Lime,0,14,0,true);
            UiSkin.Text(g,Text,UiSkin.Cjk,17,UiSkin.Muted,w+14,15);
            using(var b=new LinearGradientBrush(new RectangleF(0,33,Math.Max(1,Wd),2),Color.FromArgb(170,UiSkin.Lime),Color.FromArgb(0,UiSkin.Lime),0f))
                g.FillRectangle(b,0,33,Wd,2);
        }
    }

    // A one-line label painted in the page style; the text shrinks to fit rather than running out of its box.
    internal sealed class FieldLabel : SkinControl {
        internal Color Color=UiSkin.Muted;internal float TextSize=18;
        internal FieldLabel(string text){Text=text;AccessibleRole=AccessibleRole.StaticText;}
        protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);UiSkin.Text(g,Text,UiSkin.Cjk,TextSize,Color,4,Hd/2,0,false,FontStyle.Regular,Math.Max(1,Wd-8));
        }
    }

    // Segmented choice. Each option is its own focusable child window named by its text, so assistive tools and
    // keyboard users reach it directly; arrow keys on any option move the selection like a drop-down list.
    internal sealed class ChoiceStrip : SkinControl {
        readonly ChoiceLamp[] lamps;readonly int columns;int selected;
        internal event EventHandler SelectedIndexChanged;
        internal ChoiceStrip(string name,string[] options,int columns=0){
            Text=AccessibleName=name;AccessibleRole=AccessibleRole.Grouping;
            this.columns=columns<=0?options.Length:columns;
            lamps=options.Select((o,i)=>new ChoiceLamp(this,i,o)).ToArray();
            Controls.AddRange(lamps);
        }
        internal int Count {get{return lamps.Length;}}
        internal string SelectedText {get{return lamps[selected].Text;}}
        internal int SelectedIndex {
            get{return selected;}
            set{
                if(value<0 || value>=lamps.Length || value==selected)return;
                int old=selected;selected=value;lamps[old].Invalidate();lamps[selected].Invalidate();
                lamps[selected].NotifyState();
                if(SelectedIndexChanged!=null)SelectedIndexChanged(this,EventArgs.Empty);
            }
        }
        internal void Step(int delta){SelectedIndex=Math.Max(0,Math.Min(lamps.Length-1,selected+delta));}
        protected override void OnScaleChanged(){PerformLayout();}
        protected override void OnLayout(LayoutEventArgs e){
            base.OnLayout(e);
            int rows=(lamps.Length+columns-1)/columns;float gap=6*K;
            float w=(Width-gap*(columns-1))/columns,h=(Height-gap*(rows-1))/rows;
            for(int i=0;i<lamps.Length;i++){
                int r=i/columns,c=i%columns;
                lamps[i].SetBounds((int)Math.Round(c*(w+gap)),(int)Math.Round(r*(h+gap)),(int)Math.Round(w),(int)Math.Round(h));
            }
        }
        internal sealed class ChoiceLamp : Control {
            readonly ChoiceStrip owner;readonly int index;bool hover;
            internal ChoiceLamp(ChoiceStrip owner,int index,string text){
                this.owner=owner;this.index=index;Text=text;AccessibleName=text;AccessibleRole=AccessibleRole.RadioButton;Cursor=Cursors.Hand;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
                    ControlStyles.SupportsTransparentBackColor|ControlStyles.Selectable|ControlStyles.ResizeRedraw,true);
                BackColor=Color.Transparent;TabStop=true;
            }
            bool On {get{return owner.selected==index;}}
            internal void NotifyState(){AccessibilityNotifyClients(AccessibleEvents.StateChange,-1);}
            protected override bool IsInputKey(Keys key){
                var k=key&Keys.KeyCode;return k==Keys.Up || k==Keys.Down || k==Keys.Left || k==Keys.Right || base.IsInputKey(key);
            }
            protected override void OnKeyDown(KeyEventArgs e){
                base.OnKeyDown(e);
                if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Left){owner.Step(-1);e.Handled=true;}
                else if(e.KeyCode==Keys.Down || e.KeyCode==Keys.Right){owner.Step(1);e.Handled=true;}
                else if(e.KeyCode==Keys.Space || e.KeyCode==Keys.Enter){owner.SelectedIndex=index;e.Handled=true;}
            }
            protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){owner.SelectedIndex=index;Focus();}}
            protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
            protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}
            protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}
            protected override AccessibleObject CreateAccessibilityInstance(){return new LampAccessible(this);}
            sealed class LampAccessible : ControlAccessibleObject {
                readonly ChoiceLamp lamp;
                internal LampAccessible(ChoiceLamp lamp):base(lamp){this.lamp=lamp;}
                public override AccessibleStates State {get{return base.State|(lamp.On?AccessibleStates.Checked:AccessibleStates.None);}}
                public override string DefaultAction {get{return "选择";}}
                public override void DoDefaultAction(){lamp.owner.SelectedIndex=lamp.index;}
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                var r=new RectangleF(0,0,Width,Height);
                bool lit=hover && !On;
                if(!UiSkin.Draw(g,On?"ver07/ms_sel:lamp_panel_sort":"ver07/ms_sel:lamp_panel_sort_off",r,1,lit?.35f:0))
                    UiSkin.Slant(g,RectangleF.Inflate(r,-2,-2),Height*.3f,On?Color.FromArgb(18,48,58):lit?Color.FromArgb(24,34,42):Color.FromArgb(14,20,26),On?UiSkin.Cyan:UiSkin.RowEdge,1.4f);
                UiSkin.Text(g,Text,UiSkin.Cjk,Height*.40f,On?Color.White:Color.FromArgb(200,214,220),Width/2f,Height/2f,1,false,
                    On?FontStyle.Bold:FontStyle.Regular,Width-Height*.9f);
                if(Focused && ShowFocusCues)using(var p=new Pen(Color.FromArgb(170,UiSkin.Cyan)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,Height*.35f,3,Width-Height*.7f,Height-7);
            }
        }
    }

    // On/off switch drawn like the game's lamp. It stays a CheckBox, so Checked, CheckedChanged and accessibility are unchanged.
    internal sealed class ToggleSwitch : CheckBox {
        internal ToggleSwitch(string text){
            Text=text;Cursor=Cursors.Hand;AutoSize=false;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor|ControlStyles.ResizeRedraw,true);
            BackColor=Color.Transparent;
        }
        protected override void OnCheckedChanged(EventArgs e){Invalidate();base.OnCheckedChanged(e);}
        protected override void OnPaintBackground(PaintEventArgs e){} // OnPaint copies the page behind first
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            if(Parent!=null){var state=g.Save();g.TranslateTransform(-Left,-Top);InvokePaintBackground(Parent,new PaintEventArgs(g,Bounds));g.Restore(state);}
            float h=Height,sw=h*2.7f,sx=Width-sw;
            UiSkin.Text(g,Text,UiSkin.Cjk,h*.56f,Color.White,2,h/2,0,false,FontStyle.Regular,Math.Max(1,sx-h*.4f));
            var track=new RectangleF(sx,1,sw-1,h-2);
            if(Checked){
                UiSkin.Slant(g,track,h*.3f,Color.FromArgb(235,UiSkin.Lime),UiSkin.Lime,1.2f);
                UiSkin.Slant(g,new RectangleF(sx+sw*.54f,h*.16f,sw*.37f,h*.68f),h*.2f,Color.FromArgb(240,18,28,10),Color.FromArgb(240,18,28,10),1);
                UiSkin.Text(g,"ON",UiSkin.Latin,h*.44f,Color.FromArgb(24,36,12),sx+sw*.3f,h/2,1);
            }else{
                UiSkin.Slant(g,track,h*.3f,Color.FromArgb(230,16,22,28),Color.FromArgb(90,110,118),1.2f);
                UiSkin.Slant(g,new RectangleF(sx+sw*.1f,h*.16f,sw*.37f,h*.68f),h*.2f,Color.FromArgb(255,92,108,116),Color.FromArgb(255,92,108,116),1);
                UiSkin.Text(g,"OFF",UiSkin.Latin,h*.44f,UiSkin.Muted,sx+sw*.72f,h/2,1);
            }
            if(Focused && ShowFocusCues)using(var p=new Pen(Color.FromArgb(170,UiSkin.Cyan)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,0,0,Width-1,Height-1);
        }
    }
}
