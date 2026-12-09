using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace VoltexScope {
    // Row list with pixel scrolling, used by the song select page and the list dialogs. The wheel and touchpads move a
    // target position and the view glides to it on every display refresh; dragging the scroll bar follows the pointer
    // directly. Rows are painted once into cached bitmaps, so scrolling only copies them over the page background that
    // shows through.
    internal class RowList<T> : Control where T:class {
        internal delegate void RowPainter(Graphics g,T item,Rectangle area,bool selected,bool hover);
        sealed class RowImage {public Bitmap Image;public int Width,Height;public bool Selected,Hover;}
        readonly List<T> items=new List<T>();
        readonly Dictionary<int,RowImage> rows=new Dictionary<int,RowImage>();
        readonly RowPainter paintRow;
        // What a screen reader announces for a row.
        readonly Func<T,string> describe;
        readonly Action frame;
        readonly Stopwatch clock=new Stopwatch();
        int selected=-1,hover=-1,rowHeight=110;
        float offset,target;
        bool gliding,dragging;float dragStart,dragOffset;
        Point pointer=new Point(-1,-1);
        internal event EventHandler SelectedIndexChanged,Activated;

        internal RowList(RowPainter paintRow,Func<T,string> describe,string name){
            this.paintRow=paintRow;this.describe=describe;frame=Step;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Selectable|
                ControlStyles.ResizeRedraw|ControlStyles.SupportsTransparentBackColor,true);
            BackColor=Color.Transparent;TabStop=true;AccessibleName=Text=name;AccessibleRole=AccessibleRole.List;
        }
        protected override void Dispose(bool disposing){
            if(disposing){DisplayClock.Remove(frame);ClearRows();}
            base.Dispose(disposing);
        }
        // Drops every cached row, for changes that affect all of them (the preferred difficulty, filters, sizes).
        internal void ClearRows(){
            foreach(var row in rows.Values)row.Image.Dispose();
            rows.Clear();Invalidate();
        }
        // Repaints the rows of one item, for example when a song's jacket has finished loading.
        internal void RefreshItem(T item){
            foreach(var index in rows.Keys.Where(i=>i<items.Count && items[i]==item).ToArray()){rows[index].Image.Dispose();rows.Remove(index);}
            Invalidate();
        }
        Bitmap Row(int index,int width){
            bool isSelected=index==selected,isHover=index==hover;
            RowImage row;
            if(rows.TryGetValue(index,out row)){
                if(row.Width==width && row.Height==rowHeight && row.Selected==isSelected && row.Hover==isHover)return row.Image;
                row.Image.Dispose();rows.Remove(index);
            }
            var bmp=new Bitmap(width,rowHeight,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(bmp))paintRow(g,items[index],new Rectangle(0,0,width,rowHeight),isSelected,isHover);
            rows[index]=new RowImage{Image=bmp,Width=width,Height=rowHeight,Selected=isSelected,Hover=isHover};
            if(rows.Count>96){
                // keep the rows around the view; the rest are rebuilt when they scroll back in
                int first=(int)(offset/rowHeight),last=first+Height/Math.Max(1,rowHeight)+1;
                foreach(var far in rows.Keys.Where(i=>i<first-24 || i>last+24).ToArray()){rows[far].Image.Dispose();rows.Remove(far);}
            }
            return bmp;
        }

        internal int Count {get{return items.Count;}}
        internal int SelectedIndex {
            get{return selected;}
            set{
                int next=items.Count==0?-1:Math.Max(0,Math.Min(items.Count-1,value));
                if(next==selected)return;
                selected=next;ScrollIntoView(selected,true);Invalidate();
                AccessibilityNotifyClients(AccessibleEvents.Selection,selected);
                if(SelectedIndexChanged!=null)SelectedIndexChanged(this,EventArgs.Empty);
            }
        }
        internal T SelectedItem {get{return selected>=0 && selected<items.Count?items[selected]:null;}}
        internal int RowHeight {get{return rowHeight;}set{value=Math.Max(24,value);if(value==rowHeight)return;
            float first=offset/rowHeight;rowHeight=value;offset=target=Clamp(first*rowHeight);ClearRows();}}

        // Replaces the rows without raising SelectedIndexChanged; keep stays selected when it is still listed.
        internal void SetItems(IList<T> list,T keep){
            items.Clear();items.AddRange(list);
            selected=items.Count==0?-1:Math.Max(0,items.IndexOf(keep));hover=-1;
            offset=target=0;ScrollIntoView(selected,false);ClearRows();
        }

        float Max {get{return Math.Max(0,items.Count*rowHeight-Height);}}
        float Clamp(float v){return Math.Max(0,Math.Min(Max,v));}
        void ScrollTo(float value,bool animate){
            target=Clamp(value);
            if(!animate || !Motion.Allowed){offset=target;StopGlide();Invalidate();return;}
            if(!gliding){gliding=true;clock.Restart();DisplayClock.Add(frame);}
        }
        void ScrollIntoView(int index,bool animate){
            if(index<0)return;
            float top=index*rowHeight,bottom=top+rowHeight,view=animate?target:offset;
            if(top<view)ScrollTo(top,animate);else if(bottom>view+Height)ScrollTo(bottom-Height,animate);
        }
        // Frame-rate independent glide toward the target (time constant about 70 ms).
        void Step(){
            double dt=Math.Min(.05,clock.Elapsed.TotalSeconds);clock.Restart();
            float move=(float)(1-Math.Exp(-dt/.07));
            offset+=(target-offset)*move;
            if(Math.Abs(target-offset)<.5f){offset=target;StopGlide();}
            UpdateHover();Invalidate();
        }
        void StopGlide(){if(gliding){gliding=false;DisplayClock.Remove(frame);}}
        int RowAt(int y){int i=(int)((y+offset)/rowHeight);return y<0 || i<0 || i>=items.Count?-1:i;}
        void UpdateHover(){
            int next=pointer.X<0 || pointer.X>=Width-ScrollWidth?-1:RowAt(pointer.Y);
            if(next!=hover){hover=next;Invalidate();}
        }

        // scroll bar geometry
        int ScrollWidth {get{return Math.Max(6,rowHeight/14);}}
        bool HasBar {get{return items.Count*rowHeight>Height;}}
        RectangleF Thumb {get{
            float trackH=Height,thumbH=Math.Max(rowHeight*.5f,trackH*Height/Math.Max(1f,items.Count*rowHeight));
            float y=Max<=0?0:(trackH-thumbH)*offset/Max;
            return new RectangleF(Width-ScrollWidth,y,ScrollWidth,thumbH);
        }}

        protected override void OnMouseWheel(MouseEventArgs e){
            base.OnMouseWheel(e);
            // a notch moves 1.2 rows; high-resolution touchpad deltas move proportionally less
            ScrollTo(target-e.Delta/120f*rowHeight*1.2f,true);
        }
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);Focus();
            if(e.Button!=MouseButtons.Left)return;
            if(HasBar && e.X>=Width-ScrollWidth*3){
                var thumb=Thumb;
                if(e.Y>=thumb.Top && e.Y<=thumb.Bottom){dragging=true;dragStart=e.Y;dragOffset=offset;Capture=true;}
                else ScrollTo(target+(e.Y<thumb.Top?-1:1)*(Height-rowHeight),true);
                return;
            }
            int row=RowAt(e.Y);if(row>=0)SelectedIndex=row;
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);pointer=e.Location;
            if(dragging){
                float travel=Height-Thumb.Height;
                if(travel>0){offset=target=Clamp(dragOffset+(e.Y-dragStart)*Max/travel);StopGlide();Invalidate();}
                return;
            }
            UpdateHover();
        }
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(dragging){dragging=false;Capture=false;}}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);pointer=new Point(-1,-1);UpdateHover();}
        protected override void OnMouseDoubleClick(MouseEventArgs e){
            base.OnMouseDoubleClick(e);
            if(e.Button==MouseButtons.Left && e.X<Width-ScrollWidth*3 && RowAt(e.Y)==selected && selected>=0 && Activated!=null)Activated(this,EventArgs.Empty);
        }
        protected override bool IsInputKey(Keys key){
            var k=key&Keys.KeyCode;
            return k==Keys.Up || k==Keys.Down || k==Keys.PageUp || k==Keys.PageDown || k==Keys.Home || k==Keys.End || k==Keys.Enter || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);
            int page=Math.Max(1,Height/rowHeight-1);
            switch(e.KeyCode){
                case Keys.Up:SelectedIndex=selected-1;break;
                case Keys.Down:SelectedIndex=selected+1;break;
                case Keys.PageUp:SelectedIndex=selected-page;break;
                case Keys.PageDown:SelectedIndex=selected+page;break;
                case Keys.Home:SelectedIndex=0;break;
                case Keys.End:SelectedIndex=items.Count-1;break;
                case Keys.Enter:if(selected>=0 && Activated!=null)Activated(this,EventArgs.Empty);break;
                default:return;
            }
            e.Handled=true;
        }
        protected override void OnResize(EventArgs e){base.OnResize(e);offset=target=Clamp(offset);ScrollIntoView(selected,false);}
        protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}
        protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}

        // The page behind shows through (transparent background); rows are copied pixel for pixel from their cache.
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            if(items.Count==0)return;
            int first=Math.Max(0,(int)(offset/rowHeight)),last=Math.Min(items.Count-1,(int)((offset+Height)/rowHeight));
            int width=Width-(HasBar?ScrollWidth+6:0);
            if(width<1 || rowHeight<1)return;
            g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.CompositingQuality=CompositingQuality.HighSpeed;
            for(int i=first;i<=last;i++){
                var area=new Rectangle(0,(int)Math.Round(i*rowHeight-offset),width,rowHeight);
                if(area.IntersectsWith(e.ClipRectangle))g.DrawImage(Row(i,width),area,0,0,width,rowHeight,GraphicsUnit.Pixel);
            }
            if(HasBar){
                using(var b=new SolidBrush(Color.FromArgb(40,200,220,230)))g.FillRectangle(b,Width-ScrollWidth,0,ScrollWidth,Height);
                using(var b=new SolidBrush(Color.FromArgb(dragging?230:170,UiSkin.Cyan)))g.FillRectangle(b,Thumb);
            }
        }

        // Screen readers see the rows on screen; the full list stays reachable with the arrow keys.
        protected override AccessibleObject CreateAccessibilityInstance(){return new ListAccessible(this);}
        sealed class ListAccessible : ControlAccessibleObject {
            readonly RowList<T> list;
            internal ListAccessible(RowList<T> list):base(list){this.list=list;}
            int First {get{return Math.Max(0,(int)(list.offset/list.rowHeight));}}
            int Shown {get{return list.items.Count==0?0:Math.Min(list.items.Count,(int)((list.offset+list.Height)/list.rowHeight)+1)-First;}}
            public override int GetChildCount(){return Shown;}
            public override AccessibleObject GetChild(int index){return index<0 || index>=Shown?null:new RowAccessible(this,list,First+index);}
            public override AccessibleObject GetSelected(){return list.selected<0?null:new RowAccessible(this,list,list.selected);}
        }
        sealed class RowAccessible : AccessibleObject {
            readonly AccessibleObject owner;readonly RowList<T> list;readonly int index;
            internal RowAccessible(AccessibleObject owner,RowList<T> list,int index){this.owner=owner;this.list=list;this.index=index;}
            public override string Name {get{return list.describe(list.items[index]);}}
            public override AccessibleRole Role {get{return AccessibleRole.ListItem;}}
            public override AccessibleObject Parent {get{return owner;}}
            public override AccessibleStates State {get{return AccessibleStates.Selectable|(index==list.selected?AccessibleStates.Selected|AccessibleStates.Focused:AccessibleStates.None);}}
            public override Rectangle Bounds {get{return list.RectangleToScreen(new Rectangle(0,(int)(index*list.rowHeight-list.offset),list.Width,list.rowHeight));}}
            public override string DefaultAction {get{return "打开";}}
            public override void DoDefaultAction(){list.SelectedIndex=index;if(list.Activated!=null)list.Activated(list,EventArgs.Empty);}
            public override void Select(AccessibleSelection flags){if((flags&AccessibleSelection.TakeSelection)!=0)list.SelectedIndex=index;}
        }
    }

    // The select page's song list: rows of songs, announced as title and artist.
    internal sealed class SongList : RowList<Song> {
        internal SongList(RowPainter paintRow):base(paintRow,s=>s.Title+(string.IsNullOrEmpty(s.Artist)?"":"，"+s.Artist),"曲目列表"){}
        internal Song SelectedSong {get{return SelectedItem;}}
        internal void RefreshSong(Song song){RefreshItem(song);}
        internal void SetSongs(IList<Song> songs,Song keep){SetItems(songs,keep);}
    }
}