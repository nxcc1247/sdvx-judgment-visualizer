using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace VoltexScope {
    internal static class LaneSpeedHud {
        // Only read the LANE-SPEED label and its digits from the foreground game.
        static readonly Rectangle Hud=Rectangle.FromLTRB(28,487,176,527);
        [StructLayout(LayoutKind.Sequential)] struct Bounds {public int Left,Top,Right,Bottom;}
        [DllImport("user32")] static extern bool GetClientRect(IntPtr window,out Bounds bounds);
        [DllImport("user32")] static extern bool ClientToScreen(IntPtr window,ref Point point);
        internal static Rectangle HudRegion(Rectangle client){
            double scale=Math.Min(client.Width/1080.0,client.Height/1920.0);
            if(scale<.5)return Rectangle.Empty;
            double x=client.Left+(client.Width-1080*scale)*.5,y=client.Top+(client.Height-1920*scale)*.5;
            return Rectangle.FromLTRB((int)Math.Round(x+Hud.Left*scale),(int)Math.Round(y+Hud.Top*scale),
                (int)Math.Round(x+Hud.Right*scale),(int)Math.Round(y+Hud.Bottom*scale));
        }
        static string ReadText(Bitmap image,OcrEngine engine,Rectangle box,int vertical,int threshold){
            box.Offset(-Hud.X,-Hud.Y);
            double x=image.Width/(double)Hud.Width,y=image.Height/(double)Hud.Height;
            var source=Rectangle.FromLTRB((int)Math.Round(box.Left*x),(int)Math.Round(box.Top*y),
                (int)Math.Round(box.Right*x),(int)Math.Round(box.Bottom*y));
            using(var crop=new Bitmap(box.Width*4+64,box.Height*vertical+36)){
                using(var g=Graphics.FromImage(crop)){
                    g.Clear(Color.Black);g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image,new Rectangle(32,18,box.Width*4,box.Height*vertical),source,GraphicsUnit.Pixel);
                }
                var pixels=new byte[crop.Width*crop.Height*4];
                var bits=crop.LockBits(new Rectangle(0,0,crop.Width,crop.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try{Marshal.Copy(bits.Scan0,pixels,0,pixels.Length);}finally{crop.UnlockBits(bits);}
                for(int i=0;i<pixels.Length;i+=4){
                    byte ink=(byte)(Math.Min(pixels[i],Math.Min(pixels[i+1],pixels[i+2]))>threshold?0:255);
                    pixels[i]=pixels[i+1]=pixels[i+2]=ink;pixels[i+3]=255;
                }
                using(var writer=new DataWriter()){
                    writer.WriteBytes(pixels);
                    using(var bitmap=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),BitmapPixelFormat.Bgra8,crop.Width,crop.Height)){
                        var op=engine.RecognizeAsync(bitmap);
                        try{
                            var wait=Stopwatch.StartNew();
                            while(op.Status==AsyncStatus.Started && wait.ElapsedMilliseconds<1800)Thread.Sleep(8);
                            if(op.Status!=AsyncStatus.Completed){op.Cancel();return "";}
                            return op.GetResults().Text;
                        }finally{op.Close();}
                    }
                }
            }
        }
        static double? Read(Bitmap image){
            var engine=OcrEngine.TryCreateFromLanguage(new Language("en-US"))??OcrEngine.TryCreateFromUserProfileLanguages();
            if(engine==null)return null;
            string label=Regex.Replace(ReadText(image,engine,new Rectangle(28,487,141,15),6,140).ToUpperInvariant(),"[^A-Z]","");
            // The cabinet's squared D is sometimes recognized as O.
            if(label!="LANESPEED" && label!="LANESPEEO")return null;
            foreach(int threshold in new[]{110,140}){
                string digits=Regex.Replace(ReadText(image,engine,new Rectangle(100,507,76,20),4,threshold),@"\s","").Replace('·','.').Replace('．','.');
                if(Regex.IsMatch(digits,@"^(?:[1-9]\.[0-9]{2}|10\.00)$"))return double.Parse(digits,CultureInfo.InvariantCulture);
            }
            return null;
        }
        internal static double? Sample(Process game){
            var window=GamePicture.Find(game.Id,"- Main Screen",true);
            Bounds bounds;var origin=Point.Empty;
            if(window==IntPtr.Zero || window!=GameWorkspace.GetForegroundWindow() || GamePicture.IsIconic(window)
                || !GetClientRect(window,out bounds) || !ClientToScreen(window,ref origin))return null;
            var region=HudRegion(new Rectangle(origin,new Size(bounds.Right-bounds.Left,bounds.Bottom-bounds.Top)));
            if(region.IsEmpty)return null;
            using(var picture=new Bitmap(region.Width,region.Height)){
                using(var g=Graphics.FromImage(picture))g.CopyFromScreen(region.Location,Point.Empty,region.Size);
                return window==GameWorkspace.GetForegroundWindow()?Read(picture):null;
            }
        }
    }
}
