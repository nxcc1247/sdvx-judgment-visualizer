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

    // Multi-line text painted in the page style, wrapped to the control's width. Design units.
    internal sealed class WrapLabel : SkinControl {
        internal Color Color=UiSkin.Muted;internal float TextSize=15;internal bool Bold;
        internal WrapLabel(string text){Text=text;AccessibleRole=AccessibleRole.StaticText;}
        protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);AccessibleName=Text;Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using(var f=new Font(UiSkin.Cjk,TextSize,Bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using(var b=new SolidBrush(Enabled?Color:Color.FromArgb(120,Color)))
                g.DrawString(Text,f,b,new RectangleF(0,0,Wd,Hd));
        }
    }

    // The studio's volume, 0–100 %. "VOLUME" and the value on top; below, the speaker mark, then a slanted track filled in lime
    // up to the value with a handle. The track starts clear of the speaker's sound waves. Dragging, clicking, the wheel and
    // the arrow keys set it. Design size about 236 x 48.
    internal sealed class VolumeSlider : SkinControl {
        int level=50;bool dragging;
        internal event EventHandler ValueChanged;
        internal VolumeSlider(){
            Text=AccessibleName="音量";AccessibleRole=AccessibleRole.Slider;Cursor=Cursors.Hand;TabStop=true;
            SetStyle(ControlStyles.Selectable,true);
        }
        internal int Value {
            get{return level;}
            set{
                int v=Math.Max(0,Math.Min(100,value));if(v==level)return;
                level=v;Invalidate();AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);
                if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);
            }
        }
        const float TrackLeft=42;
        RectangleF Track {get{return new RectangleF(TrackLeft,Hd-19,Math.Max(10,Wd-TrackLeft-10),10);}}
        void SetFrom(float x){var t=Track;Value=(int)Math.Round((x/K-t.Left)/t.Width*100);}
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            Focus();dragging=true;Capture=true;SetFrom(e.X);
        }
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(dragging)SetFrom(e.X);}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);dragging=false;Capture=false;}
        protected override void OnMouseWheel(MouseEventArgs e){
            base.OnMouseWheel(e);Value+=Math.Sign(e.Delta)*5;
            var h=e as HandledMouseEventArgs;if(h!=null)h.Handled=true;
        }
        protected override bool IsInputKey(Keys key){
            var k=key&Keys.KeyCode;return k==Keys.Left || k==Keys.Right || k==Keys.Up || k==Keys.Down || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);
            int step=e.KeyCode==Keys.Left || e.KeyCode==Keys.Down?-5:e.KeyCode==Keys.Right || e.KeyCode==Keys.Up?5:
                e.KeyCode==Keys.PageDown?-10:e.KeyCode==Keys.PageUp?10:0;
            if(step!=0){Value+=step;e.Handled=true;}
            else if(e.KeyCode==Keys.Home){Value=0;e.Handled=true;}
            else if(e.KeyCode==Keys.End){Value=100;e.Handled=true;}
        }
        protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}
        protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}
        protected override AccessibleObject CreateAccessibilityInstance(){return new SliderAccessible(this);}
        sealed class SliderAccessible : ControlAccessibleObject {
            readonly VolumeSlider owner;
            internal SliderAccessible(VolumeSlider owner):base(owner){this.owner=owner;}
            public override string Value {
                get{return owner.Value+"%";}
                set{int v;if(int.TryParse((value??"").TrimEnd('%',' '),out v))owner.Value=v;}
            }
        }
        // A speaker: the box and cone, then two sound waves reaching about 1.4 sizes to the right of x.
        static void Speaker(Graphics g,float x,float cy,float s,Color c){
            using(var b=new SolidBrush(c))g.FillPolygon(b,new[]{new PointF(x,cy-s*.28f),new PointF(x+s*.32f,cy-s*.28f),new PointF(x+s*.72f,cy-s*.62f),
                new PointF(x+s*.72f,cy+s*.62f),new PointF(x+s*.32f,cy+s*.28f),new PointF(x,cy+s*.28f)});
            using(var p=new Pen(c,s*.11f){StartCap=LineCap.Round,EndCap=LineCap.Round}){
                g.DrawArc(p,x+s*.5f,cy-s*.4f,s*.6f,s*.8f,-55,110);g.DrawArc(p,x+s*.5f,cy-s*.72f,s*.95f,s*1.44f,-50,100);
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);var t=Track;float a=Enabled?1:.45f;
            UiSkin.Text(g,"VOLUME",UiSkin.Latin,16,Color.FromArgb((int)(255*a),UiSkin.Lime),1,11,0,true);
            UiSkin.Text(g,level.ToString(System.Globalization.CultureInfo.InvariantCulture),UiSkin.Latin,20,Color.FromArgb((int)(255*a),Color.White),Wd-2,11,2,true);
            Speaker(g,2,t.Top+t.Height/2,20,Color.FromArgb((int)(230*a),220,230,236));
            UiSkin.Slant(g,t,4,Color.FromArgb(220,10,18,24),Color.FromArgb(90,110,120),1.2f);
            float at=t.Left+t.Width*level/100f;
            if(level>0)UiSkin.Slant(g,new RectangleF(t.Left,t.Top,at-t.Left,t.Height),4,Color.FromArgb((int)(240*a),UiSkin.Lime),UiSkin.Lime,1,true);
            UiSkin.Slant(g,new RectangleF(at-7,t.Top-7,14,t.Height+14),4,Color.White,UiSkin.Cyan,1.6f,Focused || dragging);
            if(Focused && ShowFocusCues)using(var p=new Pen(Color.FromArgb(170,UiSkin.Cyan)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,0,0,Wd-1,Hd-1);
        }
    }

    // Whole-number stepper in the LANE-SPEED stepper's style: caption, ◀ and ▶ areas either side of the value. The arrows,
    // the wheel and the arrow keys step it. Design size about 240 x 80.
    internal sealed class BarStepper : SkinControl {
        int level=1,minimum=1,maximum=1;
        internal event EventHandler ValueChanged;
        internal BarStepper(string caption){
            Text=AccessibleName=caption;AccessibleRole=AccessibleRole.SpinButton;Cursor=Cursors.Hand;TabStop=true;
            SetStyle(ControlStyles.Selectable,true);
        }
        internal int Minimum {get{return minimum;}set{minimum=value;if(maximum<minimum)maximum=minimum;Value=level;Invalidate();}}
        internal int Maximum {get{return maximum;}set{maximum=Math.Max(minimum,value);Value=level;Invalidate();}}
        internal int Value {
            get{return level;}
            set{
                int v=Math.Max(minimum,Math.Min(maximum,value));if(v==level)return;
                level=v;Invalidate();AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);
                if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);
            }
        }
        RectangleF Down {get{return new RectangleF(18,34,42,Hd-44);}}
        RectangleF Up {get{return new RectangleF(Wd-60,34,42,Hd-44);}}
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);if(e.Button!=MouseButtons.Left || !Enabled)return;
            Focus();var p=new PointF(e.X/K,e.Y/K);
            if(Down.Contains(p))Value--;else if(Up.Contains(p))Value++;
        }
        protected override void OnMouseWheel(MouseEventArgs e){
            base.OnMouseWheel(e);if(Enabled)Value+=Math.Sign(e.Delta);
            var h=e as HandledMouseEventArgs;if(h!=null)h.Handled=true;
        }
        protected override bool IsInputKey(Keys key){
            var k=key&Keys.KeyCode;return k==Keys.Left || k==Keys.Right || k==Keys.Up || k==Keys.Down || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);
            if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Down){Value--;e.Handled=true;}
            else if(e.KeyCode==Keys.Right || e.KeyCode==Keys.Up){Value++;e.Handled=true;}
            else if(e.KeyCode==Keys.Home){Value=minimum;e.Handled=true;}
            else if(e.KeyCode==Keys.End){Value=maximum;e.Handled=true;}
        }
        protected override void OnEnabledChanged(EventArgs e){Invalidate();base.OnEnabledChanged(e);}
        protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}
        protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}
        protected override AccessibleObject CreateAccessibilityInstance(){return new StepperAccessible(this);}
        sealed class StepperAccessible : ControlAccessibleObject {
            readonly BarStepper owner;
            internal StepperAccessible(BarStepper owner):base(owner){this.owner=owner;}
            public override string Value {
                get{return owner.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);}
                set{int v;if(int.TryParse(value,out v))owner.Value=v;}
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);float a=Enabled?1:.45f;
            // the panel and edge colours of the replay page's LANE-SPEED stepper
            UiSkin.Slant(g,new RectangleF(0,0,Wd-1,Hd-1),14,Color.FromArgb(214,10,16,21),Color.FromArgb(58,82,92),1.2f);
            UiSkin.Text(g,Text,UiSkin.Cjk,14,UiSkin.Muted,26,18,0,false,FontStyle.Regular,Math.Max(10,Wd-52));
            foreach(var r in new[]{Down,Up}){
                bool usable=Enabled && (r==Down?level>minimum:level<maximum);
                UiSkin.Slant(g,r,9,Color.FromArgb(220,20,34,40),Color.FromArgb(usable?150:60,UiSkin.Cyan),1.2f);
                float cx=r.X+r.Width/2,cy=r.Y+r.Height/2,d=r==Down?-1:1;
                using(var b=new SolidBrush(Color.FromArgb(usable?255:70,UiSkin.Cyan)))
                    g.FillPolygon(b,new[]{new PointF(cx-5*d,cy-8),new PointF(cx-5*d,cy+8),new PointF(cx+6*d,cy)});
            }
            UiSkin.Text(g,level.ToString(System.Globalization.CultureInfo.InvariantCulture),UiSkin.Latin,32,Color.FromArgb((int)(255*a),Color.White),
                Wd/2,(Down.Top+Down.Bottom)/2,1,true);
            if(Focused && ShowFocusCues)using(var p=new Pen(Color.FromArgb(170,UiSkin.Cyan)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,Down.Right+4,Down.Top,Up.Left-Down.Right-8,Down.Height);
        }
    }

    // Drop-down list with the search box's slanted cyan frame and a lime arrow. It stays a ComboBox (drop-down list), so
    // keyboard selection, accessibility and the window tests work as before. The system list never opens: a click, F4,
    // Alt+arrow or an expand request show this control's own list instead, so no system-styled frame flashes up.
    internal sealed class GameCombo : ComboBox {
        bool hover,open,clickClosed;
        internal static readonly Color Panel=Color.FromArgb(10,22,30);
        ToolStripDropDown popup;PopupList list;
        internal GameCombo(){
            DropDownStyle=ComboBoxStyle.DropDownList;DrawMode=DrawMode.OwnerDrawFixed;FlatStyle=FlatStyle.Flat;Cursor=Cursors.Hand;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            BackColor=Panel;ForeColor=Color.White;
        }
        protected override void WndProc(ref Message m){
            const int WM_KEYDOWN=0x100,WM_SYSKEYDOWN=0x104,WM_LBUTTONDOWN=0x201,WM_LBUTTONDBLCLK=0x203,CB_SHOWDROPDOWN=0x14F;
            if(m.Msg==WM_LBUTTONDOWN || m.Msg==WM_LBUTTONDBLCLK){
                // a click that just closed the list (it closes on clicks outside it, this box included) does not reopen it
                if(clickClosed)clickClosed=false;else if(Enabled){Focus();ShowList();}
                return;
            }
            if(m.Msg==CB_SHOWDROPDOWN){if(m.WParam!=IntPtr.Zero)ShowList();else CloseList();m.Result=(IntPtr)1;return;}
            // Only key messages carry a key code; other messages may carry a handle or pointer that does not fit an int.
            long key=m.Msg==WM_KEYDOWN || m.Msg==WM_SYSKEYDOWN?m.WParam.ToInt64():0;
            if((m.Msg==WM_KEYDOWN && key==0x73) || (m.Msg==WM_SYSKEYDOWN && (key==0x26 || key==0x28))){ShowList();return;} // F4, Alt+Up/Down
            base.WndProc(ref m);
        }
        void ShowList(){
            if(open || Items.Count==0)return;
            if(popup==null){
                list=new PopupList(this);
                var host=new ToolStripControlHost(list){Padding=Padding.Empty,Margin=Padding.Empty,AutoSize=false};
                popup=new ToolStripDropDown{Padding=Padding.Empty,Margin=Padding.Empty,AutoSize=false,DropShadowEnabled=false,Renderer=new PlainRenderer()};
                popup.Items.Add(host);
                popup.Closing+=(s,e)=>{if(e.CloseReason==ToolStripDropDownCloseReason.AppClicked && ClientRectangle.Contains(PointToClient(MousePosition)))clickClosed=true;};
                popup.Closed+=delegate{open=false;Invalidate();};
            }
            list.Open();
            var size=list.Size;popup.Items[0].Size=size;popup.Size=size;
            open=true;Invalidate();
            popup.Show(this,new Point(0,Height-1));list.Focus();
        }
        internal void CloseList(){if(popup!=null && popup.Visible)popup.Close();}
        protected override void Dispose(bool disposing){if(disposing && popup!=null){popup.Dispose();popup=null;}base.Dispose(disposing);}
        protected override void OnSelectedIndexChanged(EventArgs e){Invalidate();base.OnSelectedIndexChanged(e);}
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}
        protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}
        protected override void OnEnabledChanged(EventArgs e){Invalidate();base.OnEnabledChanged(e);}
        protected override void OnPaintBackground(PaintEventArgs e){} // OnPaint copies the page behind first
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            if(Parent!=null){var state=g.Save();g.TranslateTransform(-Left,-Top);InvokePaintBackground(Parent,new PaintEventArgs(g,Bounds));g.Restore(state);}
            else using(var b=new SolidBrush(Panel))g.FillRectangle(b,ClientRectangle);
            bool lit=open || hover || Focused;float h=Height;
            UiSkin.Slant(g,new RectangleF(1,1,Width-3,h-3),h*.32f,Color.FromArgb(235,Panel),Color.FromArgb(lit?255:190,UiSkin.Cyan),open?1.8f:1.3f,open);
            string text=SelectedIndex>=0?GetItemText(SelectedItem):"";
            float arrow=Width-h*.72f;
            UiSkin.Text(g,text,UiSkin.Cjk,h*.46f,Enabled?Color.White:UiSkin.Muted,arrow/2+h*.12f,h/2,1,false,FontStyle.Regular,Math.Max(1,arrow-h*.5f));
            float s=h*.13f,cy=h/2;
            using(var b=new SolidBrush(Enabled?UiSkin.Lime:UiSkin.Muted))g.FillPolygon(b,open?
                new[]{new PointF(arrow-s*1.3f,cy+s*.6f),new PointF(arrow+s*1.3f,cy+s*.6f),new PointF(arrow,cy-s*.8f)}:
                new[]{new PointF(arrow-s*1.3f,cy-s*.6f),new PointF(arrow+s*1.3f,cy-s*.6f),new PointF(arrow,cy+s*.8f)});
            if(Focused && ShowFocusCues)using(var p=new Pen(Color.FromArgb(160,UiSkin.Cyan)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,h*.4f,3,Width-h*.8f,h-7);
        }

        // The popup carries no border or background of its own; the list paints everything.
        sealed class PlainRenderer : ToolStripRenderer {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){using(var b=new SolidBrush(Panel))e.Graphics.FillRectangle(b,e.AffectedBounds);}
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){}
        }

        // The open list: dark rows as tall as the box's items, the chosen one framed in cyan, the one under the pointer or
        // the keyboard lit. Up to twelve rows show; the wheel and the arrow keys scroll the rest.
        sealed class PopupList : Control {
            const int MaxRows=12,Pad=4;
            readonly GameCombo owner;int hot=-1,top;
            internal PopupList(GameCombo owner){
                this.owner=owner;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Selectable,true);
                BackColor=Panel;
            }
            int RowHeight {get{return Math.Max(16,owner.ItemHeight);}}
            int Shown {get{return Math.Min(MaxRows,owner.Items.Count);}}
            internal void Open(){
                hot=owner.SelectedIndex;top=0;Reveal(hot);
                Size=new Size(owner.Width,Shown*RowHeight+2*Pad);
            }
            void Reveal(int index){
                if(index<0)return;
                if(index<top)top=index;else if(index>=top+Shown)top=index-Shown+1;
            }
            int RowAt(int y){int i=top+(y-Pad)/RowHeight;return y<Pad || i<0 || i>=owner.Items.Count || i>=top+Shown?-1:i;}
            void Choose(int index){if(index>=0){owner.SelectedIndex=index;owner.CloseList();}}
            protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);int i=RowAt(e.Y);if(i!=hot){hot=i;Invalidate();}}
            protected override void OnMouseClick(MouseEventArgs e){base.OnMouseClick(e);if(e.Button==MouseButtons.Left)Choose(RowAt(e.Y));}
            protected override void OnMouseWheel(MouseEventArgs e){
                base.OnMouseWheel(e);
                top=Math.Max(0,Math.Min(owner.Items.Count-Shown,top-Math.Sign(e.Delta)*3));Invalidate();
            }
            protected override bool IsInputKey(Keys key){
                var k=key&Keys.KeyCode;
                return k==Keys.Up || k==Keys.Down || k==Keys.PageUp || k==Keys.PageDown || k==Keys.Home || k==Keys.End || k==Keys.Enter || base.IsInputKey(key);
            }
            protected override void OnKeyDown(KeyEventArgs e){
                base.OnKeyDown(e);
                int last=owner.Items.Count-1,next=hot;
                switch(e.KeyCode){
                    case Keys.Up:next=Math.Max(0,hot-1);break;
                    case Keys.Down:next=Math.Min(last,hot+1);break;
                    case Keys.PageUp:next=Math.Max(0,hot-Shown);break;
                    case Keys.PageDown:next=Math.Min(last,hot+Shown);break;
                    case Keys.Home:next=0;break;
                    case Keys.End:next=last;break;
                    case Keys.Enter:Choose(hot);e.Handled=true;return;
                    case Keys.Escape:owner.CloseList();e.Handled=true;return;
                    default:return;
                }
                hot=next;Reveal(hot);Invalidate();e.Handled=true;
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.Clear(Color.FromArgb(8,16,22));
                int rh=RowHeight,selected=owner.SelectedIndex;
                for(int i=top;i<top+Shown;i++){
                    var r=new RectangleF(5,Pad+(i-top)*rh+2,Width-(owner.Items.Count>Shown?18:11),rh-4);
                    bool chosen=i==selected,lit=i==hot && !chosen;
                    if(chosen)UiSkin.Slant(g,r,r.Height*.3f,Color.FromArgb(14,48,60),UiSkin.Cyan,1.4f);
                    else if(lit)UiSkin.Slant(g,r,r.Height*.3f,Color.FromArgb(24,36,46),Color.FromArgb(120,UiSkin.Cyan),1);
                    UiSkin.Text(g,owner.GetItemText(owner.Items[i]),UiSkin.Cjk,rh*.5f,chosen || lit?Color.White:Color.FromArgb(205,218,224),
                        r.X+r.Width/2,r.Y+r.Height/2,1,false,chosen?FontStyle.Bold:FontStyle.Regular,Math.Max(1,r.Width-8));
                }
                if(owner.Items.Count>Shown){
                    float track=Height-2*Pad,thumb=Math.Max(rh,track*Shown/owner.Items.Count),y=Pad+(track-thumb)*top/Math.Max(1,owner.Items.Count-Shown);
                    using(var b=new SolidBrush(Color.FromArgb(40,200,220,230)))g.FillRectangle(b,Width-8,Pad,3,track);
                    using(var b=new SolidBrush(UiSkin.Cyan))g.FillRectangle(b,Width-8,y,3,thumb);
                }
                using(var p=new Pen(Color.FromArgb(200,UiSkin.Cyan)))g.DrawRectangle(p,0,0,Width-1,Height-1);
            }
        }
    }
}