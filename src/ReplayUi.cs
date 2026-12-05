using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace VoltexScope {
    // Controls of the replay page. Each one paints in design units (1920x1080 landscape, 1080x1920 portrait)
    // scaled by K, the pixels per design unit that the page layout hands down.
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

    internal static class ReplayArt {
        internal static readonly Color Page=Color.FromArgb(10,15,19),Drawer=Color.FromArgb(8,13,17),Panel=Color.FromArgb(214,10,16,21),
            Edge=Color.FromArgb(58,82,92),Value=Color.FromArgb(220,228,232);
        internal static Color LaneColor(int lane){
            return lane>=4 && lane<=5?ReviewDigest.Orange:lane==6?ReviewDigest.Late:lane==7?ReviewDigest.Early:Color.FromArgb(235,240,244);
        }
        internal static void Tag(Graphics g,string text,float x,float cy,Color c){
            float w=TagWidth(g,text);
            UiSkin.Slant(g,new RectangleF(x,cy-14,w,28),8,Color.FromArgb(40,c),Color.FromArgb(170,c),1.2f);
            UiSkin.Text(g,text,UiSkin.Cjk,15,c,x+w/2,cy,1);
        }
        internal static float TagWidth(Graphics g,string text){
            using(var f=new Font(UiSkin.Cjk,15,GraphicsUnit.Pixel))return TextRenderer.MeasureText(text,f).Width*.92f+28;
        }
        // Small images from the game, scaled to a height, left edge at x and vertically centred on cy. Returns the width.
        internal static float Label(Graphics g,string id,float x,float cy,float height,Color fallback,string text){
            var img=UiSkin.Image(id);
            if(img==null)return UiSkin.Text(g,text,UiSkin.Latin,height*.8f,fallback,x,cy);
            float w=img.Width*height/img.Height;UiSkin.Draw(g,id,new RectangleF(x,cy-height/2,w,height));return w;
        }
        internal static float LabelWidth(string id,float height,float fallback){
            var img=UiSkin.Image(id);return img==null?fallback:img.Width*height/img.Height;
        }
        internal static Image LoadPicture(string file){
            if(string.IsNullOrEmpty(file) || !File.Exists(file))return null;
            try{using(var image=Image.FromFile(file))return new Bitmap(image);}
            catch(IOException){return null;}           // unreadable file: the placeholder is drawn instead
            catch(OutOfMemoryException){return null;}  // GDI+ reports an invalid image this way
            catch(ArgumentException){return null;}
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

    // Label and value pairs (status lines). Labels sit in a fixed column so values align.
    internal sealed class InfoRows : SkinControl {
        readonly string[] labels;readonly string[] values;
        internal const float RowHeight=28;
        internal InfoRows(params string[] labels){this.labels=labels;values=labels.Select(l=>"").ToArray();AccessibleRole=AccessibleRole.StaticText;}
        internal void Set(int row,string value){
            value=value??"";if(values[row]==value)return;values[row]=value;
            AccessibleName=Text=string.Join("；",labels.Select((l,i)=>l+"："+values[i]));Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);
            for(int i=0;i<labels.Length;i++){
                float cy=RowHeight*i+RowHeight/2;
                UiSkin.Text(g,labels[i],UiSkin.Cjk,17,UiSkin.Muted,4,cy,0,false,FontStyle.Regular,110);
                UiSkin.Text(g,values[i].Length>0?values[i]:"暂无",UiSkin.Cjk,17,values[i].Length>0?ReplayArt.Value:UiSkin.Muted,118,cy,0,false,FontStyle.Regular,Math.Max(1,Wd-122));
            }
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

    // Play and pause. The text stays 播放 / 暂停 for accessibility and tests; the face shows the matching symbol.
    internal sealed class PlayButton : Button {
        bool hover;
        internal PlayButton(){
            Cursor=Cursors.Hand;Text="播放";
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);
            BackColor=Color.Transparent;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        }
        protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);Invalidate();}
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaintBackground(PaintEventArgs e){} // OnPaint copies the page behind first
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            if(Parent!=null){var state=g.Save();g.TranslateTransform(-Left,-Top);InvokePaintBackground(Parent,new PaintEventArgs(g,Bounds));g.Restore(state);}
            var r=new RectangleF(4,4,Width-8,Height-8);float cut=r.Height*.24f;
            UiSkin.Slant(g,r,cut,hover?Color.FromArgb(235,24,44,14):Color.FromArgb(230,14,26,10),UiSkin.Lime,Math.Max(1.5f,Height/40f),true);
            float cx=Width/2f,cy=Height/2f,s=Height*.17f;
            using(var b=new SolidBrush(UiSkin.Lime)){
                if(Text=="暂停"){g.FillRectangle(b,cx-s*.85f,cy-s,s*.55f,s*2);g.FillRectangle(b,cx+s*.3f,cy-s,s*.55f,s*2);}
                else g.FillPolygon(b,new[]{new PointF(cx-s*.7f,cy-s),new PointF(cx+s*1.05f,cy),new PointF(cx-s*.7f,cy+s)});
            }
            if(Focused && ShowFocusCues)using(var p=new Pen(Color.FromArgb(170,UiSkin.Cyan)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,6,6,Width-13,Height-13);
        }
    }

    // Scroll speed stepper with the same members as the NumericUpDown it replaces. Arrows, the wheel and the
    // arrow keys step the value; clicking the number opens an edit box for an exact value.
    internal sealed class SpeedStepper : SkinControl {
        decimal value=3,minimum=.05m,maximum=20,increment=.05m;int decimals=2;
        internal event EventHandler ValueChanged;
        string bpm="",origin="";
        readonly TextBox editor=new TextBox{Visible=false,BorderStyle=BorderStyle.None,TextAlign=HorizontalAlignment.Center,
            BackColor=Color.FromArgb(18,30,36),ForeColor=Color.White,AccessibleName="输入游戏流速"};
        readonly Timer repeat=new Timer();int repeatStep;
        internal SpeedStepper(){
            AccessibleName=Text="游戏流速";AccessibleRole=AccessibleRole.SpinButton;TabStop=true;Cursor=Cursors.Hand;
            SetStyle(ControlStyles.Selectable,true);
            Controls.Add(editor);
            editor.KeyDown+=delegate(object s,KeyEventArgs e){
                if(e.KeyCode==Keys.Enter){Commit();e.SuppressKeyPress=true;}
                else if(e.KeyCode==Keys.Escape){editor.Visible=false;Focus();e.SuppressKeyPress=true;}
            };
            editor.Leave+=delegate{Commit();};
            repeat.Tick+=delegate{repeat.Interval=60;Step(repeatStep);};
        }
        protected override void Dispose(bool disposing){if(disposing)repeat.Dispose();base.Dispose(disposing);}
        internal decimal Value {
            get{return value;}
            set{decimal v=Math.Max(minimum,Math.Min(maximum,value));if(v==this.value)return;this.value=v;Invalidate();
                AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);}
        }
        internal decimal Minimum {get{return minimum;}set{minimum=value;if(maximum<minimum)maximum=minimum;Value=this.value;}}
        internal decimal Maximum {get{return maximum;}set{maximum=value;if(minimum>maximum)minimum=maximum;Value=this.value;}}
        internal decimal Increment {get{return increment;}set{increment=value;}}
        internal int DecimalPlaces {get{return decimals;}set{decimals=value;Invalidate();}}
        internal string Display {get{return value.ToString("F"+decimals,CultureInfo.InvariantCulture);}}
        internal void SetReadout(string tempo,string source){
            if(tempo==bpm && source==origin)return;
            bpm=tempo;origin=source;Invalidate();
        }
        void Step(int direction){Value=value+direction*increment;}
        // design-unit hit areas
        RectangleF Down {get{return new RectangleF(30,46,50,44);}}
        RectangleF Up {get{return new RectangleF(220,46,50,44);}}
        RectangleF Number {get{return new RectangleF(84,40,132,56);}}
        PointF Design(Point p){return new PointF(p.X/K,p.Y/K);}
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;
            Focus();var p=Design(e.Location);
            if(Down.Contains(p) || Up.Contains(p)){repeatStep=Down.Contains(p)?-1:1;Step(repeatStep);repeat.Interval=400;repeat.Start();}
            else if(Number.Contains(p))BeginEdit();
        }
        protected override void OnMouseUp(MouseEventArgs e){repeat.Stop();base.OnMouseUp(e);}
        protected override void OnMouseLeave(EventArgs e){repeat.Stop();base.OnMouseLeave(e);}
        protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);Step(e.Delta>0?1:-1);}
        protected override bool IsInputKey(Keys key){
            var k=key&Keys.KeyCode;return k==Keys.Up || k==Keys.Down || k==Keys.Left || k==Keys.Right || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);
            if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Right){Step(1);e.Handled=true;}
            else if(e.KeyCode==Keys.Down || e.KeyCode==Keys.Left){Step(-1);e.Handled=true;}
            else if(e.KeyCode==Keys.Enter || e.KeyCode==Keys.F2){BeginEdit();e.Handled=true;}
        }
        void BeginEdit(){
            var n=Number;editor.Font=new Font(UiSkin.Cjk,Math.Max(8,28*K),GraphicsUnit.Pixel);
            editor.SetBounds((int)(n.X*K),(int)((n.Y+n.Height/2)*K-editor.PreferredHeight/2f),(int)(n.Width*K),editor.PreferredHeight);
            editor.Text=Display;editor.Visible=true;editor.Focus();editor.SelectAll();
        }
        void Commit(){
            if(!editor.Visible)return;
            decimal v;
            if(decimal.TryParse(editor.Text.Trim(),NumberStyles.Number,CultureInfo.InvariantCulture,out v) ||
               decimal.TryParse(editor.Text.Trim(),NumberStyles.Number,CultureInfo.CurrentCulture,out v))Value=Math.Round(v,decimals);
            editor.Visible=false;
        }
        protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}
        protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}
        protected override AccessibleObject CreateAccessibilityInstance(){return new StepperAccessible(this);}
        sealed class StepperAccessible : ControlAccessibleObject {
            readonly SpeedStepper owner;
            internal StepperAccessible(SpeedStepper owner):base(owner){this.owner=owner;}
            public override string Value {get{return owner.Display;}set{decimal v;if(decimal.TryParse(value,NumberStyles.Number,CultureInfo.InvariantCulture,out v))owner.Value=v;}}
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);float w=Wd;
            UiSkin.Slant(g,new RectangleF(0,0,w-1,Hd-1),16,ReplayArt.Panel,ReplayArt.Edge,1.2f);
            UiSkin.Text(g,"LANE-SPEED",UiSkin.Latin,18,UiSkin.Lime,34,24,0,true,FontStyle.Regular,Math.Max(40,w*.5f-40));
            if(Enabled)foreach(var r in new[]{Down,Up}){
                UiSkin.Slant(g,r,10,Color.FromArgb(220,20,34,40),Color.FromArgb(150,UiSkin.Cyan),1.2f);
                float cx=r.X+r.Width/2,cy=r.Y+r.Height/2,d=r==Down?-1:1;
                using(var b=new SolidBrush(UiSkin.Cyan))g.FillPolygon(b,new[]{new PointF(cx-6*d,cy-9),new PointF(cx-6*d,cy+9),new PointF(cx+7*d,cy)});
            }
            if(!editor.Visible)UiSkin.Text(g,Display,UiSkin.Latin,40,Color.White,Number.X+Number.Width/2,Number.Y+Number.Height/2,1,true,FontStyle.Regular,Number.Width);
            float right=w-30,col=Math.Max(60,w-300);
            UiSkin.Text(g,origin,UiSkin.Cjk,20,UiSkin.Muted,right,34,2,false,FontStyle.Regular,right-col);
            UiSkin.Text(g,"BPM "+bpm,UiSkin.Latin,20,Color.White,right,70,2,false,FontStyle.Regular,right-col);
            if(Focused && ShowFocusCues && !editor.Visible)using(var p=new Pen(Color.FromArgb(170,UiSkin.Cyan)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,Number.X,Number.Y,Number.Width,Number.Height);
        }
    }

    // Song card and the whole-take judgement block of the left column.
    internal sealed class SummaryPanel : SkinControl {
        internal const float DesignHeight=500;
        HudInfo info=new HudInfo();string bpm="";string[] tags=new string[0];
        ReviewDigest digest=ReviewDigest.Empty;bool review;
        Image jacket;string jacketPath;
        internal SummaryPanel(){AccessibleName=Text="本局概览";AccessibleRole=AccessibleRole.Grouping;}
        protected override void Dispose(bool disposing){if(disposing && jacket!=null){jacket.Dispose();jacket=null;}base.Dispose(disposing);}
        internal void SetSong(HudInfo value,string tempo,string[] labels){
            info=value??new HudInfo();bpm=tempo??"";tags=labels??new string[0];
            if(info.Jacket!=jacketPath){
                if(jacket!=null)jacket.Dispose();
                jacketPath=info.Jacket;jacket=ReplayArt.LoadPicture(jacketPath);
            }
            Describe();Invalidate();
        }
        void Describe(){
            AccessibleDescription=string.Join("，",new[]{info.Title,info.Artist,(info.Kind+" "+info.Level).Trim(),digest.CountsText}.Where(s=>!string.IsNullOrEmpty(s)));
        }
        internal void SetDigest(ReviewDigest value,bool hasReview){digest=value;review=hasReview;Describe();Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);float w=Wd;
            if(!UiSkin.Draw(g,"ver07/ms_sel:box_jk",new RectangleF(0,0,150,150)))
                UiSkin.Slant(g,new RectangleF(0,0,150,150),0,Color.FromArgb(18,26,34),UiSkin.Cyan,1.5f);
            UiSkin.Jacket(g,jacket,new RectangleF(6,6,138,138));
            float tx=172,tw=Math.Max(40,w-tx);
            UiSkin.Text(g,info.Title,UiSkin.Title,30,Color.White,tx,22,0,true,FontStyle.Regular,tw);
            UiSkin.Text(g,info.Artist,UiSkin.Subtitle,20,UiSkin.Muted,tx+2,58,0,false,FontStyle.Regular,tw);
            float bx=tx;
            if(info.Kind.Length>0){
                string id="ver07/psd_level:level_small_"+info.Kind.ToLowerInvariant();float pw=150,ph=pw*52/202;
                if(UiSkin.Draw(g,id,new RectangleF(tx,82,pw,ph)))
                    UiSkin.Text(g,info.Level,UiSkin.Digits,ph*.36f,Color.White,tx+(164f-14)/178*pw,82+25f*ph/52,2);
                else{UiSkin.Slant(g,new RectangleF(tx,82,pw,ph),8,Color.FromArgb(40,ReviewDigest.Red),ReviewDigest.Red,1.2f);
                    UiSkin.Text(g,info.Kind+"  "+info.Level,UiSkin.Latin,18,Color.White,tx+pw/2,82+ph/2,1);}
                bx+=pw+22;
            }
            if(bpm.Length>0){float lw=UiSkin.Text(g,"BPM",UiSkin.Latin,17,UiSkin.Muted,bx,101);UiSkin.Text(g,bpm,UiSkin.Latin,28,Color.White,bx+lw+10,101,0,false,FontStyle.Regular,Math.Max(30,w-bx-lw-10));}
            float x=tx;
            for(int i=0;i<tags.Length;i++){
                float tagw=ReplayArt.TagWidth(g,tags[i]);if(x+tagw>w)break;
                ReplayArt.Tag(g,tags[i],x,136,i==0?UiSkin.Cyan:UiSkin.Lime);x+=tagw+10;
            }
            // judgement block
            float y=184;
            float ew=UiSkin.Text(g,"JUDGMENT",UiSkin.Latin,22,UiSkin.Lime,0,y+14,0,true);
            UiSkin.Text(g,"本局判定",UiSkin.Cjk,17,UiSkin.Muted,ew+14,y+15);
            using(var b=new LinearGradientBrush(new RectangleF(0,y+33,Math.Max(1,w),2),Color.FromArgb(170,UiSkin.Lime),Color.FromArgb(0,UiSkin.Lime),0f))g.FillRectangle(b,0,y+33,w,2);
            y+=50;
            if(!review || !digest.Judged){
                UiSkin.Text(g,!review?"谱面预览没有判定数据。":"此记录没有可统计的判定。",UiSkin.Cjk,18,UiSkin.Muted,4,y+24,0,false,FontStyle.Regular,w-8);
                return;
            }
            if(digest.Strict){
                var state=g.Save();Row(g,y,w*.54f,"S-CRITICAL",ReviewDigest.Gold,digest.SCritical);
                g.TranslateTransform(w*.56f,0);Row(g,y,w*.44f,"CRITICAL",Color.PaleGoldenrod,digest.Critical);g.Restore(state);
            }else Row(g,y,w,"CRITICAL",ReviewDigest.Gold,digest.Critical);
            y+=58;
            Row(g,y,w,"NEAR",ReviewDigest.NearBlue,digest.Near);y+=58;
            Row(g,y,w,"ERROR",ReviewDigest.Red,digest.Error);y+=64;
            float lh=22,cy=y+18,eW=ReplayArt.LabelWidth("ver07/game_hud:font_early",lh,64),lW=ReplayArt.LabelWidth("ver07/game_hud:font_late",lh,52);
            ReplayArt.Label(g,"ver07/game_hud:font_early",6,cy,lh,ReviewDigest.Early,"EARLY");
            UiSkin.Text(g,digest.EarlyCount.ToString(CultureInfo.InvariantCulture),UiSkin.Latin,26,Color.White,6+eW+10,cy);
            ReplayArt.Label(g,"ver07/game_hud:font_late",w-6-lW,cy,lh,ReviewDigest.Late,"LATE");
            UiSkin.Text(g,digest.LateCount.ToString(CultureInfo.InvariantCulture),UiSkin.Latin,26,Color.White,w-6-lW-10,cy,2);
            float barX=6+eW+64,barW=Math.Max(10,w-eW-lW-140);int total=digest.EarlyCount+digest.LateCount;
            if(total==0)using(var b=new SolidBrush(Color.FromArgb(60,200,210,215)))g.FillRectangle(b,barX,cy-5,barW,10);
            else{
                float split=barW*digest.EarlyCount/total;
                if(digest.EarlyCount>0)using(var b=new SolidBrush(Color.FromArgb(230,ReviewDigest.Early)))g.FillRectangle(b,barX,cy-5,Math.Max(0,split-2),10);
                if(digest.LateCount>0)using(var b=new SolidBrush(Color.FromArgb(230,ReviewDigest.Late)))g.FillRectangle(b,barX+split+2,cy-5,Math.Max(0,barW-split-2),10);
            }
            y+=44;
            UiSkin.Text(g,"平均偏差",UiSkin.Cjk,18,UiSkin.Muted,6,y+14);
            if(digest.MeanOffset.HasValue){
                double m=digest.MeanOffset.Value;
                float vw=UiSkin.Text(g,(m<0?"−":m>0?"+":"")+Math.Abs(m).ToString("0.0",CultureInfo.InvariantCulture)+" ms",UiSkin.Latin,24,Color.White,w-6,y+14,2);
                if(Math.Abs(m)>=1)UiSkin.Text(g,m<0?"偏早":"偏晚",UiSkin.Cjk,16,m<0?ReviewDigest.Early:ReviewDigest.Late,w-6-vw-14,y+14,2);
            }else UiSkin.Text(g,"无",UiSkin.Cjk,18,ReplayArt.Value,w-6,y+14,2);
        }
        static void Row(Graphics g,float y,float w,string label,Color c,int value){
            UiSkin.Slant(g,new RectangleF(0,y,w-1,50),14,ReplayArt.Panel,ReplayArt.Edge,1.2f);
            UiSkin.Slant(g,new RectangleF(12,y+10,14,30),5,c,c,1);
            UiSkin.Text(g,label,UiSkin.Latin,23,c,40,y+25,0,true);
            UiSkin.Text(g,value.ToString(CultureInfo.InvariantCulture),UiSkin.Latin,28,Color.White,w-30,y+25,2);
        }
    }

    // Portrait: the judgement counts in one strip under the play screen. The problem drawer button sits at its right end.
    internal sealed class SummaryStrip : SkinControl {
        ReviewDigest digest=ReviewDigest.Empty;bool review;
        internal const float ButtonRoom=250;
        internal SummaryStrip(){AccessibleName=Text="本局判定";AccessibleRole=AccessibleRole.StaticText;}
        internal void SetDigest(ReviewDigest value,bool hasReview){digest=value;review=hasReview;AccessibleDescription=digest.CountsText;Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);float w=Wd,h=Hd;
            UiSkin.Slant(g,new RectangleF(0,0,w-1,h-1),18,ReplayArt.Panel,ReplayArt.Edge,1.2f);
            if(!review || !digest.Judged){
                UiSkin.Text(g,!review?"谱面预览没有判定数据。":"此记录没有可统计的判定。",UiSkin.Cjk,18,UiSkin.Muted,36,h/2,0,false,FontStyle.Regular,w-ButtonRoom-60);return;
            }
            float cw=(w-ButtonRoom)/(digest.Strict?5:4),x=28;
            var cells=new List<object[]>{new object[]{digest.Strict?"S-CRITICAL":"CRITICAL",ReviewDigest.Gold,digest.Strict?digest.SCritical:digest.Critical}};
            if(digest.Strict)cells.Add(new object[]{"CRITICAL",Color.PaleGoldenrod,digest.Critical});
            cells.Add(new object[]{"NEAR",ReviewDigest.NearBlue,digest.Near});cells.Add(new object[]{"ERROR",ReviewDigest.Red,digest.Error});
            foreach(var c in cells){
                UiSkin.Text(g,(string)c[0],UiSkin.Latin,20,(Color)c[1],x,h/2,0,true,FontStyle.Regular,cw*.55f);
                UiSkin.Text(g,((int)c[2]).ToString(CultureInfo.InvariantCulture),UiSkin.Latin,28,Color.White,x+cw-34,h/2,2,false,FontStyle.Regular,cw*.4f);
                using(var p=new Pen(Color.FromArgb(90,120,130),1.2f))g.DrawLine(p,x+cw-4,14,x+cw-20,h-14);
                x+=cw;
            }
            float lh=17;
            float ew=ReplayArt.Label(g,"ver07/game_hud:font_early",x,h/2-14,lh,ReviewDigest.Early,"EARLY");
            UiSkin.Text(g,digest.EarlyCount.ToString(CultureInfo.InvariantCulture),UiSkin.Latin,20,Color.White,x+ew+8,h/2-14);
            float lw=ReplayArt.Label(g,"ver07/game_hud:font_late",x,h/2+16,lh,ReviewDigest.Late,"LATE");
            UiSkin.Text(g,digest.LateCount.ToString(CultureInfo.InvariantCulture),UiSkin.Latin,20,Color.White,x+lw+8,h/2+16);
        }
    }

    // Problem list with filter chips. Clicking a row jumps the replay there; the row at the play position is highlighted.
    internal sealed class ProblemList : SkinControl {
        static readonly string[] ChipNames={"异常","NEAR","ERROR","全部"};
        static readonly ReviewGroup[] Groups={ReviewGroup.Problem,ReviewGroup.Near,ReviewGroup.Error,ReviewGroup.Action};
        const float ChipHeight=34,RowsTop=48,RowHeight=50,RowGap=6;
        readonly Action<double> jump;
        ReviewDigest digest=ReviewDigest.Empty;bool review;
        int chip,first,current=-1,focusRow=-1,hover=-1;long holdScrollUntil;
        internal ProblemList(Action<double> jump){
            this.jump=jump;AccessibleName=Text="问题操作列表";AccessibleRole=AccessibleRole.List;TabStop=true;Cursor=Cursors.Hand;
            SetStyle(ControlStyles.Selectable,true);
        }
        List<ReviewRow> Rows {get{return digest.Rows(Groups[chip]);}}
        internal int ProblemCount {get{return digest.Problems.Count;}}
        internal void SetDigest(ReviewDigest value,bool hasReview){
            digest=value;review=hasReview;first=0;current=-1;focusRow=-1;
            if(chip!=3 && Rows.Count==0 && digest.Problems.Count==0 && hasReview)chip=digest.Errors.Count>0?2:digest.Nears.Count>0?1:0;
            Invalidate();
        }
        int VisibleRows {get{return Math.Max(1,(int)((Hd-RowsTop+RowGap)/(RowHeight+RowGap)));}}
        internal void SetTime(double t){
            var rows=Rows;int lo=0,hi=rows.Count;
            while(lo<hi){int m=(lo+hi)/2;if(rows[m].Time<=t+.02)lo=m+1;else hi=m;}
            int index=lo-1;
            if(index>=0 && t-rows[index].Time>3)index=-1; // only rows close to the play position are marked
            if(index==current)return;
            current=index;
            if(current>=0 && PageClock.Milliseconds()>holdScrollUntil && (current<first || current>=first+VisibleRows))first=Math.Max(0,Math.Min(current-1,rows.Count-VisibleRows));
            Invalidate();
        }
        RectangleF ChipRect(int i){float cw=(Wd-3*8)/4;return new RectangleF(i*(cw+8),0,cw,ChipHeight);}
        int RowAt(PointF p){
            if(p.Y<RowsTop)return -1;
            int i=first+(int)((p.Y-RowsTop)/(RowHeight+RowGap));
            return i<Rows.Count && (p.Y-RowsTop)%(RowHeight+RowGap)<RowHeight?i:-1;
        }
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;
            Focus();var p=new PointF(e.X/K,e.Y/K);
            for(int i=0;i<4;i++)if(ChipRect(i).Contains(p)){if(chip!=i){chip=i;first=0;current=-1;focusRow=-1;Invalidate();}return;}
            int row=RowAt(p);if(row>=0){focusRow=row;jump(Rows[row].Time);Invalidate();}
        }
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);int row=RowAt(new PointF(e.X/K,e.Y/K));if(row!=hover){hover=row;Invalidate();}}
        protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseWheel(MouseEventArgs e){
            base.OnMouseWheel(e);Scroll(e.Delta>0?-3:3);
            holdScrollUntil=PageClock.Milliseconds()+4000; // reading the list: stop following the play position for a while
        }
        void Scroll(int delta){int next=Math.Max(0,Math.Min(Math.Max(0,Rows.Count-VisibleRows),first+delta));if(next!=first){first=next;Invalidate();}}
        protected override bool IsInputKey(Keys key){
            var k=key&Keys.KeyCode;return k==Keys.Up || k==Keys.Down || k==Keys.Left || k==Keys.Right || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);var rows=Rows;
            if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right){chip=(chip+(e.KeyCode==Keys.Left?3:1))%4;first=0;current=-1;focusRow=-1;Invalidate();e.Handled=true;return;}
            if(rows.Count==0)return;
            if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down){
                focusRow=Math.Max(0,Math.Min(rows.Count-1,(focusRow<0?Math.Max(0,current):focusRow)+(e.KeyCode==Keys.Up?-1:1)));
                if(focusRow<first)first=focusRow;else if(focusRow>=first+VisibleRows)first=focusRow-VisibleRows+1;
                Invalidate();e.Handled=true;
            }else if(e.KeyCode==Keys.Enter && focusRow>=0){jump(rows[focusRow].Time);e.Handled=true;}
        }
        protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}
        protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);float w=Wd;
            int[] counts={digest.Problems.Count,digest.Nears.Count,digest.Errors.Count,digest.Actions.Count};
            for(int i=0;i<4;i++){
                var r=ChipRect(i);bool on=i==chip;
                UiSkin.Slant(g,r,9,on?Color.FromArgb(220,14,44,54):Color.FromArgb(200,12,18,24),on?UiSkin.Cyan:Color.FromArgb(70,92,100),on?1.8f:1.1f);
                UiSkin.Text(g,ChipNames[i]+"  "+counts[i].ToString(CultureInfo.InvariantCulture),UiSkin.Cjk,16,on?Color.White:Color.FromArgb(196,208,214),
                    r.X+r.Width/2,r.Y+r.Height/2,1,false,on?FontStyle.Bold:FontStyle.Regular,r.Width-20);
            }
            var rows=Rows;string empty=null;
            if(!review)empty="谱面预览没有判定数据。";
            else if(!digest.HasKeys && (chip==0 || chip==3))empty="此记录仅含谱面判定，没有实际按键数据。";
            else if(rows.Count==0)empty=chip==0?"没有异常操作。":chip==1?"没有 NEAR 判定。":chip==2?"没有 ERROR 判定。":"没有按键记录。";
            if(empty!=null){UiSkin.Text(g,empty,UiSkin.Cjk,18,UiSkin.Muted,6,RowsTop+26,0,false,FontStyle.Regular,w-12);return;}
            first=Math.Max(0,Math.Min(first,Math.Max(0,rows.Count-VisibleRows)));
            int shown=Math.Min(VisibleRows,rows.Count-first);
            for(int i=0;i<shown;i++){
                int index=first+i;var row=rows[index];float y=RowsTop+i*(RowHeight+RowGap);
                bool cur=index==current,focus=Focused && index==focusRow;
                var r=new RectangleF(0,y,w-(rows.Count>VisibleRows?14:1),RowHeight);
                UiSkin.Slant(g,r,12,cur?Color.FromArgb(235,16,40,50):index==hover?Color.FromArgb(210,16,26,32):Color.FromArgb(190,12,18,24),
                    cur || focus?UiSkin.Cyan:Color.FromArgb(46,64,72),cur?2f:1f,cur);
                UiSkin.Text(g,Chart.Clock(row.Time),UiSkin.Latin,19,cur?Color.White:Color.FromArgb(210,220,226),24,y+RowHeight/2);
                var lc=ReplayArt.LaneColor(row.Lane);
                UiSkin.Slant(g,new RectangleF(136,y+RowHeight/2-13,74,26),7,Color.FromArgb(50,lc),Color.FromArgb(180,lc),1.1f);
                UiSkin.Text(g,row.Lane>=0 && row.Lane<Chart.Lanes.Length?Chart.Lanes[row.Lane]:"",UiSkin.Latin,15,lc,173,y+RowHeight/2,1,false,FontStyle.Regular,66);
                float kw=UiSkin.Text(g,row.Kind,UiSkin.Cjk,18,row.KindColor,228,y+RowHeight/2,0,false,FontStyle.Bold,Math.Max(30,r.Width-260));
                float nx=228+kw+12;
                if(row.Note.Length>0 && r.Width-nx-24>20)UiSkin.Text(g,row.Note,UiSkin.Cjk,16,row.NoteColor,nx,y+RowHeight/2,0,false,FontStyle.Regular,r.Width-nx-24);
            }
            if(rows.Count>VisibleRows){
                float trackH=Hd-RowsTop,thumb=Math.Max(24,trackH*VisibleRows/rows.Count),top=RowsTop+(trackH-thumb)*first/Math.Max(1,rows.Count-VisibleRows);
                using(var b=new SolidBrush(Color.FromArgb(50,200,220,230)))g.FillRectangle(b,w-6,RowsTop,4,trackH);
                using(var b=new SolidBrush(Color.FromArgb(200,UiSkin.Cyan)))g.FillRectangle(b,w-6,top,4,thumb);
            }
        }
    }

    // Play position and take length beside the play button.
    internal sealed class TimeReadout : SkinControl {
        string time="",total="";
        internal TimeReadout(){AccessibleRole=AccessibleRole.StaticText;}
        internal void Set(string now,string length){
            if(now==time && length==total)return;
            time=now;total=length;AccessibleName=Text=now+" / "+length;Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=Begin(e);float w=Wd,h=Hd;
            UiSkin.Text(g,time,UiSkin.Latin,36,Color.White,0,h*.38f,0,false,FontStyle.Regular,w);
            UiSkin.Text(g,"/ "+total,UiSkin.Latin,20,UiSkin.Muted,2,h*.8f,0,false,FontStyle.Regular,w);
        }
    }

    // Progress bar merged with the whole-take deviation chart. It is still a TrackBar (position, keyboard and
    // automation stay native); painting and pointer seeking are replaced. Early hits rise above the centre line in
    // pink, late hits drop below in blue; red marks are ERROR, orange marks problem key actions.
    internal sealed class TimelineBar : TrackBar {
        internal float K=1;
        ReviewDigest digest=ReviewDigest.Empty;bool review;double start,end;
        Bitmap plot;
        const int WM_LBUTTONDOWN=0x201,WM_LBUTTONUP=0x202,WM_LBUTTONDBLCLK=0x203,WM_MOUSEMOVE=0x200;
        bool dragging;
        internal event Action<bool> ScrubbingChanged;
        internal TimelineBar(){
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            AutoSize=false;Maximum=10000;TickStyle=TickStyle.None;SmallChange=50;LargeChange=500;Cursor=Cursors.Hand;AccessibleName="回放进度";
        }
        protected override void Dispose(bool disposing){if(disposing)ClearPlot();base.Dispose(disposing);}
        void ClearPlot(){if(plot!=null){plot.Dispose();plot=null;}}
        internal void SetTake(ReviewDigest value,bool hasReview,double first,double last){
            if(value==digest && hasReview==review && first==start && last==end)return;
            digest=value;review=hasReview;start=first;end=last;ClearPlot();Invalidate();
        }
        internal void SetScale(float k){if(Math.Abs(k-K)>.0005f){K=k;ClearPlot();Invalidate();}}
        protected override void OnResize(EventArgs e){ClearPlot();base.OnResize(e);Invalidate();}
        protected override void OnValueChanged(EventArgs e){Invalidate();base.OnValueChanged(e);}
        float PlotTop {get{return 16*K;}}
        int Pad {get{return Math.Min((Width-1)/2,(int)Math.Round(6*K));}}
        int PlotSpan {get{return Width-1-2*Pad;}}
        int Column(double fraction){return Pad+(int)Math.Round(fraction*PlotSpan);}
        int X(double time){return Column(end>start?(time-start)/(end-start):0);}
        void SeekTo(int x){
            double fraction=(x-Pad)/(double)Math.Max(1,PlotSpan);
            Value=(int)Math.Round(Math.Max(0,Math.Min(1,fraction))*Maximum);
        }
        protected override void WndProc(ref Message m){
            switch(m.Msg){
                case WM_LBUTTONDOWN:case WM_LBUTTONDBLCLK:
                    if(CanFocus)Focus();
                    if(!dragging){Capture=true;dragging=Capture;if(dragging && ScrubbingChanged!=null)ScrubbingChanged(true);}
                    SeekTo(unchecked((short)m.LParam.ToInt64()));return;
                case WM_MOUSEMOVE:
                    if(Capture){SeekTo(unchecked((short)m.LParam.ToInt64()));return;}break;
                case WM_LBUTTONUP:
                    if(Capture){SeekTo(unchecked((short)m.LParam.ToInt64()));Capture=false;return;}break;
            }
            base.WndProc(ref m);
        }
        protected override void OnMouseCaptureChanged(EventArgs e){
            base.OnMouseCaptureChanged(e);
            if(dragging && !Capture){dragging=false;if(ScrubbingChanged!=null)ScrubbingChanged(false);}
        }
        protected override void OnPaintBackground(PaintEventArgs e){} // the plot covers the control
        protected override void OnPaint(PaintEventArgs e){
            if(Width<4 || Height<4)return;
            var g=e.Graphics;
            if(plot==null)plot=Plot();
            g.DrawImageUnscaled(plot,0,0);
            int px=Column(Value/(double)Maximum);
            float top=PlotTop;
            using(var b=new SolidBrush(Color.FromArgb(24,UiSkin.Lime)))g.FillRectangle(b,Pad,top,Math.Max(0,px-Pad),Height-top-1);
            g.SmoothingMode=SmoothingMode.None;
            int headY=Math.Max(1,(int)Math.Round(3*K)),cap=Math.Max(2,(int)Math.Round(3*K));
            using(var needle=new Pen(UiSkin.Lime,Math.Max(1,(int)Math.Round(K)))){
                g.DrawLine(needle,px-cap,headY,px+cap,headY);
                g.DrawLine(needle,px,headY,px,Height-2);
            }
            if(Focused && ShowFocusCues)using(var p=new Pen(Color.FromArgb(170,UiSkin.Cyan)){DashStyle=DashStyle.Dot})g.DrawRectangle(p,1,top,Width-3,Height-top-2);
        }
        void DrawEventPins(Graphics g,List<double> times,Color color,int edge,int tip){
            using(var pen=new Pen(color,Math.Max(1,(int)Math.Round(K)))){
                int cap=Math.Max(1,(int)Math.Round(2*K));
                foreach(double t in times){
                    if(t<start || t>end)continue;
                    int x=X(t);
                    g.DrawLine(pen,x,edge,x,tip);
                    g.DrawLine(pen,x-cap,edge,x+cap,edge);
                }
            }
        }
        Bitmap Plot(){
            var bmp=new Bitmap(Width,Height);
            using(var g=Graphics.FromImage(bmp)){
                g.Clear(ReplayArt.Page);g.SmoothingMode=SmoothingMode.AntiAlias;
                float top=PlotTop,bottom=Height-1,mid=(top+bottom)/2,half=(bottom-top)/2-4*K;
                using(var b=new SolidBrush(Color.FromArgb(230,8,12,16)))g.FillRectangle(b,0,top,Width-1,bottom-top);
                using(var p=new Pen(Color.FromArgb(70,90,100),1))g.DrawRectangle(p,0,top,Width-1,bottom-top);
                using(var p=new Pen(Color.FromArgb(90,200,220,230),1))g.DrawLine(p,Pad,mid,Pad+PlotSpan,mid);
                if(review){
                    foreach(var o in digest.Offsets){
                        if(o.Key<start || o.Key>end)continue;
                        double ms=o.Value;bool near=Math.Abs(ms)>1000.0/24;
                        float len=(float)Math.Min(half,Math.Abs(ms)/100*half),x=X(o.Key);
                        using(var p=new Pen(Color.FromArgb(near?235:110,ms<0?ReviewDigest.Early:ReviewDigest.Late),near?Math.Max(1.5f,2*K):1))
                            g.DrawLine(p,x,mid,x,ms<0?mid-Math.Max(1,len):mid+Math.Max(1,len));
                    }
                    float lh=Math.Max(8,14*K);
                    var early=UiSkin.Image("ver07/game_hud:font_early");var late=UiSkin.Image("ver07/game_hud:font_late");
                    if(early!=null)UiSkin.Draw(g,"ver07/game_hud:font_early",new RectangleF(Pad+4*K,top+3*K,early.Width*lh/early.Height,lh),.9f);
                    if(late!=null)UiSkin.Draw(g,"ver07/game_hud:font_late",new RectangleF(Pad+4*K,bottom-3*K-lh,late.Width*lh/late.Height,lh),.9f);
                    g.SmoothingMode=SmoothingMode.None;
                    int upper=(int)Math.Ceiling(top)+1,lower=Height-2;
                    int length=Math.Max(0,Math.Min((lower-upper)/2-1,(int)Math.Round(9*K)));
                    DrawEventPins(g,digest.ErrorTimes,ReviewDigest.Red,upper,upper+length);
                    DrawEventPins(g,digest.ProblemTimes,ReviewDigest.Orange,lower,lower-length);
                }
            }
            return bmp;
        }
    }

    // A column of the page (landscape) or a drawer over the play screen (portrait). Edge: 0 none, -1 glow on the left, 1 on the right.
    internal sealed class ColumnPanel : Panel {
        int edge;
        internal ColumnPanel(string name){
            AccessibleName=name;BackColor=ReplayArt.Page;
            SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
        }
        internal void SetDrawer(int side){
            edge=side;BackColor=side==0?ReplayArt.Page:ReplayArt.Drawer;Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);if(edge==0)return;
            float x=edge<0?1:Width-2;
            for(int w=10;w>=2;w-=4)using(var p=new Pen(Color.FromArgb(30,UiSkin.Lime),w))e.Graphics.DrawLine(p,x,0,x,Height);
            using(var p=new Pen(UiSkin.Lime,2.5f))e.Graphics.DrawLine(p,x,0,x,Height);
        }
    }

    // The replay page itself: dark fill, header band and title, painted once into a cached layer that the controls on it
    // copy from. Children are placed by the studio's layout, which calls Relayout after changing K, Portrait or the header sizes.
    internal sealed class ReplayPage : Panel {
        internal float K=1;internal bool Portrait;internal float HeaderDesign=92,TitleDesign=46;
        readonly PageLayer layer=new PageLayer();
        internal int HeaderBottom {get{return (int)Math.Round(HeaderDesign*K);}}
        internal ReplayPage(){
            BackColor=ReplayArt.Page;AccessibleName="回放页";
            SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw|ControlStyles.UserPaint,true);
        }
        internal void Relayout(){layer.Dirty();Invalidate();}
        protected override void Dispose(bool disposing){if(disposing)layer.Dispose();base.Dispose(disposing);}
        protected override void OnPaintBackground(PaintEventArgs e){layer.Paint(e,ClientSize,PaintPage);}
        protected override void OnPaint(PaintEventArgs e){} // drawn into the layer
        void PaintPage(Graphics g){
            g.Clear(BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            int bottom=HeaderBottom;
            UiSkin.Draw(g,"ver07/game_hud:hud_top_base_hex",new RectangleF(0,0,Width,Math.Max(bottom*2.2f,Width*.14f)),.16f);
            using(var b=new LinearGradientBrush(new Rectangle(0,0,Math.Max(1,Width),bottom+1),Color.FromArgb(70,120,170,40),Color.FromArgb(0,0,0,0),90f))g.FillRectangle(b,0,0,Width,bottom);
            using(var b=new SolidBrush(UiSkin.Lime))g.FillRectangle(b,0,bottom-Math.Max(2,3*K),Width,Math.Max(2,3*K));
            var state=g.Save();g.ScaleTransform(K,K);
            float tw=UiSkin.Text(g,"REPLAY",UiSkin.Latin,40,UiSkin.Lime,Portrait?40:56,TitleDesign,0,true);
            if(!Portrait)UiSkin.Text(g,"判定回放",UiSkin.Cjk,22,UiSkin.Muted,56+tw+22,TitleDesign+2);
            g.Restore(state);
        }
    }

    internal static class PageClock {
        // Millisecond tick that does not wrap within the lifetime of the process.
        internal static long Milliseconds(){return System.Diagnostics.Stopwatch.GetTimestamp()*1000/System.Diagnostics.Stopwatch.Frequency;}
    }
}
